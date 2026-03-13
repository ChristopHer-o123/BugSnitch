using System.Diagnostics;
using Combo_BugSnitch.BuisnessLogic.Model;
using Microsoft.Extensions.Logging;

namespace Combo_BugSnitch.BuisnessLogic.Service;

public class GitService : IGitService
{
    private readonly Config _config;

    public GitService(Config config)
    {
        _config = config;
    }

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
        return branchName;
    }

    /// <summary>Stages all modified tracked files, commits, and pushes the current branch.</summary>
    public void CommitAndPush(string repoPath, string commitMessage, string branch)
    {
        if (_config.KubernetesWatcher.Git.Commit && _config.KubernetesWatcher.Git.Push)
        {
            Run(repoPath, "add -u");
            Run(repoPath, $"commit -m \"{commitMessage}\"");
            Run(repoPath, $"push -u origin {branch}");
            Run(repoPath, "checkout main");
        }
        else if (_config.KubernetesWatcher.Git.Commit)
        {
            Run(repoPath, "add -u");
            Run(repoPath, $"commit -m \"{commitMessage}\"");
            Run(repoPath, "checkout main");
        }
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