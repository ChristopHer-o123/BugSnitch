using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Combo_BugSnitch.BuisnessLogic.Features;
using Combo_BugSnitch.BuisnessLogic.Global;
using Combo_BugSnitch.BuisnessLogic.Model;
using Combo_BugSnitch.BuisnessLogic.Repo;

namespace Combo_BugSnitch.BuisnessLogic.Service;

public class KubernetesLogWatcherService(
    IErrorEventRepo errorEventRepo,
    ISlackService slackService,
    Config config,
    IClaudeCodeFixService claudeCodeFixService,
    GitHandler gitHandler,
    IGitService gitService,
    ConsoleDisplayService consoleDisplay)
{
    private static readonly Regex KubectlPrefixPattern = new(@"^\[.+?\] ", RegexOptions.Compiled);

    // Patterns that mark the START of a new error block per language
    private static readonly string[] CSharpErrorTriggers  = ["fail:", "crit:"];
    private static readonly string[] TypeScriptErrorTriggers = ["Error:", "TypeError:", "ReferenceError:", "Uncaught", "UnhandledPromiseRejectionWarning"];

    // Patterns that signal a new (non-error) log entry — used to flush a pending error block
    private static readonly string[] LogEntryPrefixes = ["fail:", "info:", "warn:", "dbug:", "crit:"];

    public async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var pods = config.KubernetesWatcher.Pods;
        if (pods.Count == 0)
        {
            LogInternal("No pods configured in KubernetesWatcher.Pods — nothing to watch.");
            return;
        }

        // Start the display render loop
        var displayTask = consoleDisplay.StartAsync(stoppingToken);

        // Launch one watcher per pod (pod column index = list index + 1; 0 = Internal)
        var podTasks = pods.Select((pod, i) => WatchPodAsync(pod, i + 1, stoppingToken));

        await Task.WhenAll(podTasks.Append(displayTask));
    }

    private async Task WatchPodAsync(PodConfig pod, int columnIndex, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await StreamLogsAsync(pod, columnIndex, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                LogInternal($"[{pod.Name}] kubectl stream ended — restarting in 15s: {ex.Message}");
                await Task.Delay(TimeSpan.FromSeconds(15), ct);
            }
        }
    }

    private async Task StreamLogsAsync(PodConfig pod, int columnIndex, CancellationToken ct)
    {
        var ns = config.KubernetesWatcher.Namespace;
        var args = BuildKubectlArgs(ns, pod.LabelSelector);
        var psi = new ProcessStartInfo("kubectl", args)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start kubectl process.");

        LogInternal($"[{pod.Name}] kubectl started (PID {process.Id})");

        await using var _ = ct.Register(() =>
        {
            if (!process.HasExited)
                process.Kill();
        });

        StringBuilder? currentBlock = null;
        var inErrorBlock = false;
        var errorTriggers = GetErrorTriggers(pod.Language);

        while (!ct.IsCancellationRequested)
        {
            var line = await process.StandardOutput.ReadLineAsync(ct);
            if (line is null) break;

            var logLine = KubectlPrefixPattern.Replace(line, string.Empty);

            var isErrorStart = errorTriggers.Any(p => logLine.StartsWith(p));
            var isBlockEnd   = IsEndOfBlock(logLine, pod.Language, inErrorBlock);

            if (isErrorStart)
            {
                if (currentBlock != null)
                    await HandleExceptionBlockAsync(currentBlock.ToString(), pod);

                currentBlock = new StringBuilder();
                inErrorBlock = true;
            }
            else if (isBlockEnd)
            {
                if (currentBlock != null)
                {
                    await HandleExceptionBlockAsync(currentBlock.ToString(), pod);
                    currentBlock = null;
                }
                inErrorBlock = false;
            }

            if (currentBlock != null)
                currentBlock.AppendLine(logLine);

            var timestamp = DateTime.Now.ToString("HH:mm:ss");
            consoleDisplay.AddLine(columnIndex, $"{timestamp} {logLine}", isError: inErrorBlock);
        }

        if (currentBlock != null)
            await HandleExceptionBlockAsync(currentBlock.ToString(), pod);

        await process.WaitForExitAsync(ct);
    }

    public async Task HandleExceptionBlockAsync(string errorLog, PodConfig pod)
    {
        var alreadyHandled = await errorEventRepo.ErrorSlipAlreadyExits(errorLog);
        if (alreadyHandled)
        {
            await errorEventRepo.IncrementOccurrenceAsync(errorLog);
            LogInternal($"[{pod.Name}] Error already exists — incremented occurrence count: {errorLog.Trim()}");
            return;
        }

        var result = new BugAnalysisResult();
        var extractedLog = pod.Language.Equals("typescript", StringComparison.OrdinalIgnoreCase)
            ? StackTraceParser.ExtractFilesJavaScript(errorLog)
            : StackTraceParser.ExtractFiles(errorLog);
        var repoPath = pod.RepoPath;
        var fileContents = await ReaderWriter.FileContents(extractedLog, repoPath, result);

        if (fileContents.Count == 0)
        {
            LogInternal($"[{pod.Name}] No user source files in stack trace — saving as NotSolveable");
            var unsolvable = new ErrorEvent
            {
                ErrorHash     = null,
                CreatedAt     = DateTime.Now,
                LogSnippet    = errorLog,
                JiraIssueKey  = null,
                PullRequestId = null,
                Status        = ErrorEventStatus.Open,
                SystemId      = pod.SystemId,
                CriticalLevel = null,
                Header        = null,
                Summary       = null,
                Description   = null,
                Fixes           = 0,
                NotSolveable    = true,
                OccurrenceCount = 1
            };
            await errorEventRepo.AddAsync(unsolvable);
            LogInternal($"[{pod.Name}] Save to DB (NotSolveable): {unsolvable.Id}");
            return;
        }
        
        ClaudeAnalysis? analysis = null;
        try
        {
            analysis = await claudeCodeFixService.AnalyzeAsync(errorLog, fileContents);
            result.Header      = analysis.Header;
            result.Summary     = analysis.Summary;
            result.Description = analysis.Description;
            result.Fixes       = analysis.Fixes;
            LogInternal($"[{pod.Name}] Claude analyze for {result.Header}");
        }
        catch (Exception ex)
        {
            LogInternal($"[{pod.Name}] Claude analysis failed: {ex.Message}");
            result.Errors.Add($"Claude analysis failed: {ex.Message}");
            return;
        }

        if (!string.IsNullOrEmpty(repoPath))
        {
            gitHandler.CreateNewGitBranch(repoPath, result);
            LogInternal($"[{pod.Name}] Create new branch: {result.GitBranch}");

            if (result.GitBranch != null && result.Fixes.Count > 0)
            {
                await ReaderWriter.ApplyPatches(result, repoPath);

                if (result.Errors.Count > 0)
                    result.Errors.ForEach(e => LogInternal($"[{pod.Name}][patch] {e}"));

                LogInternal($"[{pod.Name}][patch] Applied {result.AppliedFiles.Count}/{result.Fixes.Count} fixes: {string.Join(", ", result.AppliedFiles)}");

                var commitMessage = string.IsNullOrWhiteSpace(result.Summary)
                    ? $"bugfix: auto-fix {DateTime.UtcNow:yyyyMMdd-HHmmss}"
                    : result.Summary;
                gitService.Commit(repoPath, commitMessage);
            }
            else
            {
                LogInternal($"[{pod.Name}][patch] Skipped — GitBranch={result.GitBranch}, Fixes={result.Fixes.Count}");
            }

            gitService.Checkout(repoPath);
            LogInternal($"[{pod.Name}] Git checkout main");
        }
        else
        {
            return;
        }

        var ev = new ErrorEvent
        {
            ErrorHash     = null,
            CreatedAt     = DateTime.Now,
            LogSnippet    = errorLog,
            JiraIssueKey  = null,
            PullRequestId = result.GitBranch,
            Status        = ErrorEventStatus.Open,
            SystemId      = pod.SystemId, 
            CriticalLevel = analysis?.Level,
            Header        = result.Header,
            Summary       = result.Summary,
            Description     = result.Description,
            Fixes           = result.Fixes.Count,
            OccurrenceCount = 1
        };

        var timestamp = ev.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss");
        var message = $"""

                       🔴 *Exception Detected in pod logs* 🔴
                       *────────────────────────────────*
                       *Pod:* {pod.Name}    *Time:* {timestamp}
                       *Level:* {GetLevelEmoji(analysis.Level)} {analysis.Level}
                       *────────────────────────────────*
                       *Message:* {result.Summary}
                       *PullRequestId:* {result.GitBranch}
                       *────────────────────────────────*

                       """;

        await errorEventRepo.AddAsync(ev);
        LogInternal($"[{pod.Name}] Save to DB: {ev.PullRequestId}");
        await slackService.SendMessageAsync(message, ev.Id);
        LogInternal($"[{pod.Name}] Exception detected — sent message to Slack");
    }

    private void LogInternal(string message)
        => consoleDisplay.AddLine(0, $"{DateTime.Now:HH:mm:ss} {message}");

    private static bool IsEndOfBlock(string logLine, string language, bool inErrorBlock)
    {
        if (!inErrorBlock) return false;

        // C#: structured log prefixes delimit entries
        if (!language.Equals("typescript", StringComparison.OrdinalIgnoreCase))
            return LogEntryPrefixes.Any(p => logLine.StartsWith(p));

        // TypeScript/Node.js: stack frames are indented ("    at ...").
        // A non-empty, non-indented line that is not itself a new error trigger = end of stack trace.
        if (string.IsNullOrWhiteSpace(logLine)) return false;
        var isIndented = logLine[0] == ' ' || logLine[0] == '\t';
        var isNewError = TypeScriptErrorTriggers.Any(p => logLine.StartsWith(p));
        return !isIndented && !isNewError;
    }

    private static string[] GetErrorTriggers(string language) =>
        language.Equals("typescript", StringComparison.OrdinalIgnoreCase)
            ? TypeScriptErrorTriggers
            : CSharpErrorTriggers;

    private string BuildKubectlArgs(string ns, string selector)
    {
        var maxRequests = config.KubernetesWatcher.MaxLogRequests;
        var args = $"logs -f -n {ns} --all-containers --prefix --max-log-requests={maxRequests}";
        if (!string.IsNullOrWhiteSpace(selector))
            args += $" -l {selector}";
        return args;
    }
    
    private static string GetLevelEmoji(string level) => level?.ToLower() switch
    {
        "critical" => "🔴",
        "high"     => "🟠",
        "medium"   => "🟡",
        "low"      => "🟢",
        _          => "⚪"
    };
}
