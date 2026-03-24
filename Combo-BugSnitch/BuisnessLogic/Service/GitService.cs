using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Combo_BugSnitch.BuisnessLogic.Model;
using Microsoft.Extensions.Logging;

namespace Combo_BugSnitch.BuisnessLogic.Service;

public class GitService : IGitService
{
    private readonly Config _config;
    private readonly ILogger<GitService> _logger;

    public GitService(Config config, ILogger<GitService> logger)
    {
        _config = config;
        _logger = logger;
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
    

    /// <summary>Stages all modified tracked files and commits. Returns false if there was nothing to commit.</summary>
    public bool Commit(string repoPath, string commitMessage)
    {
        try
        {
            Run(repoPath, "add -u");
            var staged = RunWithOutput(repoPath, "diff --cached --name-only");
            if (string.IsNullOrWhiteSpace(staged))
            {
                _logger.LogInformation("Nothing to commit — skipping git commit.");
                return false;
            }
            Run(repoPath, ["commit", "-m", commitMessage]);
            return true;
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Git commit failed in {RepoPath}", repoPath);
            throw;
        }
    }

    public void Checkout(string repoPath, string branch = "main")
    {
        try
        {
            Run(repoPath, $"checkout {branch}");
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Git checkout failed in {RepoPath}", repoPath);
            throw;
        }
    }

    public async Task<string?> Push(string repoPath, string commitMessage, string branch, ErrorEvent errorEvent)
    {
        var pullRequestUrl = "";
        try
        {
            var description = errorEvent.Description + $" Fixes: {errorEvent.Fixes}";

            if (_config.KubernetesWatcher.Git.Push)
            {
                Run(repoPath, $"push -u origin HEAD:{branch}");
                pullRequestUrl = await CreatePullRequestAsync(
                    branch,
                    branch,
                    description);
            }
            Run(repoPath, $"checkout main");
            return pullRequestUrl;
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Git push failed in {RepoPath}", repoPath);
            throw;
        }
    }

    public async Task<string?> CreatePullRequestAsync(string branch, string title, string description)
    {
        var ado = _config.AzureDevOps;
        var url =
            $"https://dev.azure.com/{ado.Organization}/{ado.Project}/_apis/git/repositories/{ado.RepositoryName}/pullrequests?api-version=7.1";

        var body = JsonSerializer.Serialize(new
        {
            title,
            description,
            sourceRefName = $"refs/heads/{branch}",
            targetRefName = $"refs/heads/{ado.TargetBranch}"
        });

        using var client = new HttpClient();
        var token = Convert.ToBase64String(Encoding.ASCII.GetBytes($":{ado.Pat}"));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", token);

        var response = await client.PostAsync(url, new StringContent(body, Encoding.UTF8, "application/json"));
        var responseBody = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogError("Failed to create PR for branch {Branch}: {Body}", branch, responseBody);
            return null;
        }

        using var doc = JsonDocument.Parse(responseBody);
        var prId = doc.RootElement.GetProperty("pullRequestId").GetInt32();
        return $"https://dev.azure.com/{ado.Organization}/{ado.Project}/_git/{ado.RepositoryName}/pullrequest/{prId}";
    }

    private void Run(string workingDir, string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        using var process = Process.Start(psi)
                            ?? throw new InvalidOperationException("Failed to start git process.");

        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();

        if (process.ExitCode != 0)
            throw new InvalidOperationException(
                $"git {string.Join(" ", args)} failed (exit {process.ExitCode}): {stderr.Trim()}");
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

        if (process.ExitCode != 0)
            throw new InvalidOperationException(
                $"git {arguments} failed (exit {process.ExitCode}): {stderr.Trim()}");
    }

    private string RunWithOutput(string workingDir, string arguments)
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

        if (process.ExitCode != 0)
            throw new InvalidOperationException(
                $"git {arguments} failed (exit {process.ExitCode}): {stderr.Trim()}");

        return stdout;
    }
}

public interface IGitService
{
    string CreateBranch(string repoPath, string branchPrefix);
    bool Commit(string repoPath, string commitMessage);
    public Task<string?> Push(string repoPath, string commitMessage, string branch, ErrorEvent errorEvent);
    Task<string?> CreatePullRequestAsync(string branch, string title, string description);
    void Checkout(string repoPath, string branch = "main");
}