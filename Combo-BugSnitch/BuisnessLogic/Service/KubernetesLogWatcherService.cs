using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace Combo_BugSnitch.BuisnessLogic.Service;

public class KubernetesLogWatcherService
{
    private static readonly Regex KubectlPrefixPattern = new(@"^\[.+?\] ", RegexOptions.Compiled);
    public async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var ns = "default";
        var selector = "app=combo-api";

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

        var buffer = new ExceptionBuffer();

        StringBuilder currentBlock = null;

        while (!ct.IsCancellationRequested)
        {
            var line = await process.StandardOutput.ReadLineAsync(ct);
            if (line is null) break;

            var logLine = KubectlPrefixPattern.Replace(line, string.Empty);
            if (logLine.StartsWith("fail:"))
                Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"{DateTime.Now} {logLine}");
            Console.ResetColor();

            if (logLine.StartsWith("fail:"))
            {
                if (currentBlock != null)
                {
                    await HandleExceptionBlockAsync(currentBlock.ToString());
                }
                currentBlock = new StringBuilder();
            }
            if (currentBlock != null)
            {
                currentBlock.AppendLine(logLine);
            }
        }
        Console.ForegroundColor = ConsoleColor.Gray;

        if (currentBlock != null)
        {
            await HandleExceptionBlockAsync(currentBlock.ToString());
        }

        var remaining = buffer.Flush();
        if (remaining is not null)
            await HandleExceptionBlockAsync(remaining);

        await process.WaitForExitAsync(ct);
    }

    private async Task HandleExceptionBlockAsync(string errorLog)
    {
        Console.WriteLine("Exception detected in pod logs — triggering BugReport analysis");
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
