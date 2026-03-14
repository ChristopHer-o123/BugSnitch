using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Combo_BugSnitch.BuisnessLogic.Features;
using Combo_BugSnitch.BuisnessLogic.Global;
using Combo_BugSnitch.BuisnessLogic.Model;
using Combo_BugSnitch.BuisnessLogic.Repo;

namespace Combo_BugSnitch.BuisnessLogic.Service;

public class KubernetesLogWatcherService(IErrorEventRepo errorEventRepo, SlackService slackService, Config config)
{
    private readonly Config _config = config;
    private static readonly Regex KubectlPrefixPattern = new(@"^\[.+?\] ", RegexOptions.Compiled);

    public async Task ExecuteAsync(CancellationToken stoppingToken, WatcherProfile profile)
    {
        var ns = "default";
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await StreamLogsAsync(ns, profile, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"kubectl stream ended unexpectedly — restarting in 15s: {ex.Message}");
                await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
            }
        }
    }

    private async Task StreamLogsAsync(string ns, WatcherProfile profile, CancellationToken ct)
    {
        var args = BuildKubectlArgs(ns, profile.Selector);
        var psi = new ProcessStartInfo("kubectl", args)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start kubectl process.");

        Console.WriteLine($"kubectl started (PID {process.Id}) — args: {args}");

        await using var _ = ct.Register(() =>
        {
            if (!process.HasExited)
            {
                Console.WriteLine($"Killing kubectl process {process.Id}");
                process.Kill();
            }
        });

        StringBuilder? currentBlock = null;

        if (profile.LogFormat == LogFormat.DotNet)
        {
            var inFailBlock = false;

            while (!ct.IsCancellationRequested)
            {
                var line = await process.StandardOutput.ReadLineAsync(ct);
                if (line is null) break;

                var logLine = KubectlPrefixPattern.Replace(line, string.Empty);

                var isNewLogEntry = logLine.StartsWith("fail:") || logLine.StartsWith("info:") ||
                                    logLine.StartsWith("warn:") || logLine.StartsWith("dbug:") ||
                                    logLine.StartsWith("crit:");

                if (logLine.StartsWith("fail:"))
                {
                    if (currentBlock != null)
                        await HandleExceptionBlockAsync(currentBlock.ToString(), profile);

                    currentBlock = new StringBuilder();
                    inFailBlock = true;
                }
                else if (isNewLogEntry)
                {
                    if (inFailBlock && currentBlock != null)
                    {
                        await HandleExceptionBlockAsync(currentBlock.ToString(), profile);
                        currentBlock = null;
                        Console.ResetColor();
                    }
                    inFailBlock = false;
                }

                if (inFailBlock)
                    Console.ForegroundColor = ConsoleColor.Red;

                Console.WriteLine($"{DateTime.Now} {logLine}");

                if (currentBlock != null)
                    currentBlock.AppendLine(logLine);
            }
        }
        else // JavaScript
        {
            var inErrorBlock = false;

            while (!ct.IsCancellationRequested)
            {
                var line = await process.StandardOutput.ReadLineAsync(ct);
                if (line is null) break;

                var logLine = KubectlPrefixPattern.Replace(line, string.Empty);

                if (!inErrorBlock)
                {
                    if (logLine.Contains("TypeError"))
                    {
                        currentBlock = new StringBuilder();
                        inErrorBlock = true;
                        Console.ForegroundColor = ConsoleColor.Red;
                    }
                }
                else
                {
                    // Stack frames start with whitespace; a blank or non-indented line ends the block
                    var isContinuation = logLine.Length > 0 &&
                                        (logLine[0] == ' ' || logLine[0] == '\t');

                    if (!isContinuation)
                    {
                        await HandleExceptionBlockAsync(currentBlock!.ToString(), profile);
                        currentBlock = null;
                        inErrorBlock = false;
                        Console.ResetColor();

                        // Current line might itself be a new TypeError
                        if (logLine.Contains("TypeError"))
                        {
                            currentBlock = new StringBuilder();
                            inErrorBlock = true;
                            Console.ForegroundColor = ConsoleColor.Red;
                        }
                    }
                }

                Console.WriteLine($"{DateTime.Now} {logLine}");

                if (inErrorBlock && currentBlock != null)
                    currentBlock.AppendLine(logLine);
            }
        }

        Console.ResetColor();

        if (currentBlock != null)
            await HandleExceptionBlockAsync(currentBlock.ToString(), profile);

        await process.WaitForExitAsync(ct);
    }

    private async Task HandleExceptionBlockAsync(string errorLog, WatcherProfile profile)
    {
        var alreadyHandled = await errorEventRepo.ErrorSlipAlreadyExits(errorLog);
        if (!alreadyHandled)
        {
            ErrorEvent ev = new ErrorEvent
            {
                ErrorHash = null,
                CreatedAt = DateTime.Now,
                LogSnippet = errorLog,
                JiraIssueKey = null,
                PullRequestId = null,
                Status = ErrorEventStatus.Open,
                SystemId = profile.SystemId
            };

            string bugTitle;
            string? exceptionMessage;
            string? topFrame;

            if (profile.LogFormat == LogFormat.JavaScript)
            {
                bugTitle = BugHandler.CreateJsErrorTitle(errorLog);
                exceptionMessage = BugHandler.ExtractTypeErrorMessage(errorLog);
                topFrame = null;
            }
            else
            {
                bugTitle = BugHandler.CreateBugTitle(errorLog);
                exceptionMessage = BugHandler.ExtractExceptionMessage(errorLog);
                topFrame = BugHandler.ExtractTopSourceFrame(errorLog);
            }

            var timestamp = ev.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss");

            var message = $"""
                           🔴 *Exception Detected in pod logs* 🔴
                           *────────────────────────────────*
                           *System:* {ev.SystemId}    *Time:* {timestamp}
                           *────────────────────────────────*
                           *Title:* {bugTitle}
                           {(exceptionMessage != null ? $"*Message:* _{exceptionMessage}_" : "")}
                           {(topFrame != null ? $"*Location:* `{topFrame}`" : "")}

                           *────────────────────────────────*

                           """;

            await errorEventRepo.AddAsync(ev);
            // await slackService.SendMessageAsync(message, ev.Id);

            Console.WriteLine();
            Console.WriteLine("----- Exception detected in pod logs — sent message to slack -----");
            Console.WriteLine();
        }
    }

    private string BuildKubectlArgs(string ns, string selector)
    {
        var maxRequests = 10;
        var args = $"logs -f -n {ns} --all-containers --prefix --max-log-requests={maxRequests}";

        if (!string.IsNullOrWhiteSpace(selector))
            args += $" -l {selector}";

        return args;
    }
}
