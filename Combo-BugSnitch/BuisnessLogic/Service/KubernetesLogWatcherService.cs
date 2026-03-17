using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Combo_BugSnitch.BuisnessLogic.Features;
using Combo_BugSnitch.BuisnessLogic.Global;
using Combo_BugSnitch.BuisnessLogic.Model;
using Combo_BugSnitch.BuisnessLogic.Repo;

namespace Combo_BugSnitch.BuisnessLogic.Service;

public class KubernetesLogWatcherService(IErrorEventRepo errorEventRepo, SlackService slackService, Config config, IClaudeCodeFixService claudeCodeFixService, GitHandler gitHandler, IGitService gitService)
{
    private readonly Config _config = config;
    private readonly IClaudeCodeFixService _claudeCodeFixService = claudeCodeFixService;
    private readonly GitHandler gitHandler = gitHandler;
    private readonly IGitService gitService = gitService;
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
            // Console.Beep(1000, 1000); //TODO REMOVE
            
            var result = new BugAnalysisResult();
            var extractedLog = StackTraceParser.ExtractFiles(errorLog);
            var repoPath = LocalBase.GetRepoPath(Global.System.ComboServer);
            var fileContents = await ReaderWriter.FileContents(extractedLog, repoPath, result);
            ClaudeAnalysis analysis = null;
            try
            {
                analysis = await _claudeCodeFixService.AnalyzeAsync(errorLog, fileContents);
                result.Summary = analysis.Summary;
                result.Fixes = analysis.Fixes;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Claude analysis failed: {ex.Message}");
                result.Errors.Add($"Claude analysis failed: {ex.Message}");
            }
            
            if (!string.IsNullOrEmpty(repoPath))
            {
                gitHandler.CreateNewGitBranch(repoPath, result);

                if (result.GitBranch != null && result.Fixes.Count > 0)
                {
                    await ReaderWriter.ApplyPatches(result, repoPath);

                    if (result.Errors.Count > 0)
                        result.Errors.ForEach(e => Console.WriteLine($"[patch] {e}"));

                    Console.WriteLine($"[patch] Applied {result.AppliedFiles.Count}/{result.Fixes.Count} fixes: {string.Join(", ", result.AppliedFiles)}");

                    var commitMessage = string.IsNullOrWhiteSpace(result.Summary)
                        ? $"bugfix: auto-fix {DateTime.UtcNow:yyyyMMdd-HHmmss}"
                        : result.Summary;
                    gitService.Commit(repoPath, commitMessage);
                }
                else
                {
                    Console.WriteLine($"[patch] Skipped — GitBranch={result.GitBranch}, Fixes={result.Fixes.Count}");
                }

                gitService.Checkout(repoPath);
            }
            
            ErrorEvent ev = new ErrorEvent
            {
                ErrorHash = null,
                CreatedAt = DateTime.Now,
                LogSnippet = errorLog,
                JiraIssueKey = null,
                PullRequestId = result.GitBranch,
                Status = ErrorEventStatus.Open,
                SystemId = Global.System.ComboServer,
                CriticalLevel = analysis.Level,
                Summary = result.Summary,
                Fixes = result.Fixes.Count
            };
        
            // var bugTitle = BugHandler.CreateBugTitle(errorLog);
            // var exceptionMessage = BugHandler.ExtractExceptionMessage(errorLog);
            // var topFrame = BugHandler.ExtractTopSourceFrame(errorLog);
            var timestamp = ev.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss");
            var message = $"""
                           
                           🔴 *Exception Detected in pod logs* 🔴
                           *────────────────────────────────*
                           *System:* {ev.SystemId}    *Time:* {timestamp}
                           *Level:* {analysis.Level ?? "Unknown"}
                           *────────────────────────────────*
                           *Message:* {result.Summary}
                           *PullRequestId:* {result.GitBranch}
                           *────────────────────────────────*

                           """;

            await errorEventRepo.AddAsync(ev);
            await slackService.SendMessageAsync(message, ev.Id);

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
