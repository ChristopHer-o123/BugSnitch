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
    public async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var ns = "default";
        var selector = config.KubernetesWatcher.PodLabelSelector; //"app=combo-api";
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await StreamLogsAsync(ns, selector, stoppingToken);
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

    private async Task StreamLogsAsync(string ns, string selector, CancellationToken ct)
    {
        var args = BuildKubectlArgs(ns, selector);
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

        StringBuilder currentBlock = null;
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
                    await HandleExceptionBlockAsync(currentBlock.ToString());

                currentBlock = new StringBuilder();
                inFailBlock = true;
            }
            else if (isNewLogEntry)
            {
                if (inFailBlock && currentBlock != null)
                {
                    await HandleExceptionBlockAsync(currentBlock.ToString());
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
        Console.ResetColor();

        if (currentBlock != null)
        {
            await HandleExceptionBlockAsync(currentBlock.ToString());
        }

        await process.WaitForExitAsync(ct);
    }

    private async Task HandleExceptionBlockAsync(string errorLog)
    {
        var alreadyHandled = await errorEventRepo.ErrorSlipAlreadyExits(errorLog);
        if (!alreadyHandled)
        {
            // Console.Beep(1000, 2000); // frekvens 1000 Hz, 500 ms //TODO REMOVE
            ErrorEvent ev = new ErrorEvent
            {
                ErrorHash = null,
                CreatedAt = DateTime.Now,
                LogSnippet = errorLog,
                JiraIssueKey = null,
                PullRequestId = null,
                Status = ErrorEventStatus.Open,
                SystemId = Global.System.ComboServer
            };
        
            var bugTitle = BugHandler.CreateBugTitle(errorLog);
            var exceptionMessage = BugHandler.ExtractExceptionMessage(errorLog);
            var topFrame = BugHandler.ExtractTopSourceFrame(errorLog);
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
            await slackService.SendMessageAsync(message, ev.Id);

            Console.WriteLine();
            Console.WriteLine("----- Exception detected in pod logs — sent message to slack -----");
            Console.WriteLine();
        }
    }

    // private static string? ExtractExceptionMessage(string log)
    // {
    //     var match = Regex.Match(log, @"(?:System\.)?\w+Exception:\s*(.+)");
    //     return match.Success ? match.Groups[1].Value.Trim() : null;
    // }
    //
    // private static string? ExtractTopSourceFrame(string log)
    // {
    //     var match = Regex.Match(log, @"in\s+(/src/[\w/\\.:\-]+\.cs):line\s+(\d+)");
    //     return match.Success ? $"{match.Groups[1].Value}:line {match.Groups[2].Value}" : null;
    // }

    private string BuildKubectlArgs(string ns, string selector)
    {
        var maxRequests = 10;
        var args = $"logs -f -n {ns} --all-containers --prefix --max-log-requests={maxRequests}";

        if (!string.IsNullOrWhiteSpace(selector))
            args += $" -l {selector}";

        return args;
    }
    
    // public static string CreateBugTitle(string log)
    // {
    //     var exceptionMatch = Regex.Match(log, @"System\.(\w+Exception)");
    //     var methodMatch = Regex.Match(log, @"at\s+([\w\.]+)\(");
    //
    //     var exception = exceptionMatch.Success ? exceptionMatch.Groups[1].Value : "Exception";
    //     var method = methodMatch.Success ? methodMatch.Groups[1].Value : "UnknownMethod";
    //
    //     return $"{exception} in {method}";
    // }
}
