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
        try
        {
            Run(repoPath, "add -u");
            Run(repoPath, ["commit", "-m", commitMessage]);
            if (_config.KubernetesWatcher.Git.Push)
            {
                Run(repoPath, $"push -u origin {branch}");
            }
            Run(repoPath, "checkout main");
        }
        catch (Exception e)
        {
            Console.WriteLine(e);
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
            Console.WriteLine($"Failed to create PR: {responseBody}");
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
    void CommitAndPush(string repoPath, string commitMessage, string branch);
    Task<string?> CreatePullRequestAsync(string branch, string title, string description);
}