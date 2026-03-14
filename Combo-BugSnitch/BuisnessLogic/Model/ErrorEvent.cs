using Combo_BugSnitch.BuisnessLogic.Global;

namespace Combo_BugSnitch.BuisnessLogic.Model;

public class ErrorEvent
{
    public int Id { get; set; }
    public string ErrorHash { get; set; }
    public DateTime CreatedAt { get; set; }
    public string LogSnippet { get; set; }
    public string? JiraIssueKey { get; set; }
    public int? PullRequestId { get; set; }
    public ErrorEventStatus Status { get; set; }
    public Global.System SystemId { get; set; }
    public string? ErrorType { get; set; }
}

