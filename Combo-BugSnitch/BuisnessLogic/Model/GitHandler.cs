using Combo_BugSnitch.BuisnessLogic.Service;

namespace Combo_BugSnitch.BuisnessLogic.Model;

public class GitHandler
{
    private readonly IGitService _gitService;

    public GitHandler(IGitService gitService)
    {
        _gitService = gitService;
    }

    public BugAnalysisResult CreateNewGitBranch(string repoPath, BugAnalysisResult result)
    {
        var branchPrefix = "bugfix/ai-";

        if (!string.IsNullOrEmpty(repoPath))
        {
            try
            {
                result.GitBranch = _gitService.CreateBranch(repoPath, branchPrefix);
            }
            catch (Exception ex)
            {
                result.Errors.Add($"Git branch creation failed: {ex.Message}");
                return result;
            }
        }
        return result;
    }

    public void Commit(string repoPath, BugAnalysisResult result)
    {
        if (result.AppliedFiles.Count > 0 && result.GitBranch is not null)
        {
            try
            {
                var commitMessage = $"fix: AI-suggested patches for {result.AppliedFiles.Count} file(s)\n\n{result.Summary}";
                _gitService.CommitAndPush(repoPath, commitMessage, result.GitBranch);
            }
            catch (Exception ex)
            {
                result.Errors.Add($"Git commit/push failed: {ex.Message}");
            }
        }
    }
}
