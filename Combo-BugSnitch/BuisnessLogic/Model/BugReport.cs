namespace Combo_BugSnitch.BuisnessLogic.Model;

public class BugAnalysisRequest
{
    public string ErrorLog { get; set; } = string.Empty;
    public bool ApplyFixes { get; set; } = false;
    public Git? Git { get; set; }
    public int AppId { get; set; }
}

public class Git
{
    public bool Commit { get; set; } = false;
    public bool Push { get; set; } = false;
    public string? BranchName { get; set; }
}

public class CodePatch
{
    public string OldCode { get; set; } = string.Empty;
    public string NewCode { get; set; } = string.Empty;
}

public class FileFix
{
    public string FilePath { get; set; } = string.Empty;
    public string Explanation { get; set; } = string.Empty;
    public List<CodePatch> Patches { get; set; } = new();
}

public class ClaudeAnalysis
{
    public string Header      { get; set; } = string.Empty;
    public string Summary     { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Level       { get; set; } = "Low";
    public List<FileFix> Fixes { get; set; } = new();
}

public class BugAnalysisResult
{
    public string Header      { get; set; } = string.Empty;
    public string Summary     { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public List<string> AffectedFiles { get; set; } = new();
    public List<FileFix> Fixes { get; set; } = new();
    public List<string> AppliedFiles { get; set; } = new();
    public string? GitBranch { get; set; }
    public string? PullRequestUrl { get; set; }
    public List<string> Errors { get; set; } = new();
}
