namespace Combo_BugSnitch.BuisnessLogic.Model;

public class WeeklySummary
{
    public DateTime From { get; set; }
    public DateTime To { get; set; }
    public int TotalCaught { get; set; }
    public int TotalOccurrences { get; set; }
    public List<JiraCreatedRow> JiraCreated { get; set; } = new();
    public List<NotSolveableRow> NotSolveable { get; set; } = new();
    public int IgnoredCount { get; set; }
    public int StillOpenCount { get; set; }
    public Dictionary<int, int> BySystem { get; set; } = new();
    public Dictionary<string, int> ByCriticalLevel { get; set; } = new();
    public List<RecurringRow> TopRecurring { get; set; } = new();
}

public record JiraCreatedRow(string JiraIssueKey, string? Header);
public record NotSolveableRow(int OccurrenceCount, string? Header, string LogSnippet, int SystemId);
public record RecurringRow(int OccurrenceCount, string? Header, string LogSnippet, string? JiraIssueKey, int SystemId);
