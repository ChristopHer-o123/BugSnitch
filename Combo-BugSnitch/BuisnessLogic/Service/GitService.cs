using System.Diagnostics;
using Combo_BugSnitch.BuisnessLogic.Model;
using Microsoft.Extensions.Logging;

namespace Combo_BugSnitch.BuisnessLogic.Service;

public class GitService : IGitService
{

    public string CreateBranch(string repoPath, string branchPrefix)
    {
        var branchName = $"{branchPrefix}{DateTime.UtcNow:yyyyMMdd-HHmmss}";
        if (branchPrefix.StartsWith("bugfix/CB"))
        {
            branchName = branchPrefix;
        }
        Run(repoPath, "checkout main");
        Run(repoPath, "pull");
        Run(repoPath, $"checkout -b {branchName}");
        // _logger.LogInformation("Created git branch {Branch} in {Repo}", branchName, repoPath);
        return branchName;
    }

    /// <summary>Stages all modified tracked files, commits, and pushes the current branch.</summary>
    public void CommitAndPush(string repoPath, string commitMessage, string branch)
    {
        Run(repoPath, "add -u");
        Run(repoPath, $"commit -m \"{commitMessage}\"");
        // Run(repoPath, $"push -u origin {branch}");
        // Run(repoPath, "checkout main");
        // _logger.LogInformation("Committed (!and pushed branch) {Branch}", branch);
        // _logger.LogInformation($"Commit-message was: {commitMessage}");
    }

    private void Run(string workingDir, string arguments)
    {
        var psi = new ProcessStartInfo("git", arguments)
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(psi)
                            ?? throw new InvalidOperationException("Failed to start git process.");

        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();

        // if (!string.IsNullOrWhiteSpace(stdout))
        //     _logger.LogDebug("git {Args} stdout: {Out}", arguments, stdout);

        if (process.ExitCode != 0)
            throw new InvalidOperationException(
                $"git {arguments} failed (exit {process.ExitCode}): {stderr.Trim()}");
    }
}

public interface IGitService
{
    string CreateBranch(string repoPath, string branchPrefix);
    void CommitAndPush(string repoPath, string commitMessage, string branch);
}