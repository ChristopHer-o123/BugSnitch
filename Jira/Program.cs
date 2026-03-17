using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

var jira = new JiraService(
    baseUrl:            args.ElementAtOrDefault(0) ?? Environment.GetEnvironmentVariable("JIRA_BASE_URL") ?? throw new Exception("JIRA_BASE_URL required"),
    email:              Environment.GetEnvironmentVariable("JIRA_EMAIL")     ?? throw new Exception("JIRA_EMAIL required"),
    apiToken:           Environment.GetEnvironmentVariable("JIRA_API_TOKEN") ?? throw new Exception("JIRA_API_TOKEN required"),
    projectKey:         Environment.GetEnvironmentVariable("JIRA_PROJECT")   ?? throw new Exception("JIRA_PROJECT required"),
    boardId:            int.Parse(Environment.GetEnvironmentVariable("JIRA_BOARD_ID") ?? throw new Exception("JIRA_BOARD_ID required")),
    checkMyPrTransition: Environment.GetEnvironmentVariable("JIRA_CHECK_MY_PR_TRANSITION") ?? "Check my PR"
);

// --- Demo / smoke-test ---
var key = await jira.CreateIssueAsync("Test bug from BugSnitch", "This is an auto-created test issue.");
Console.WriteLine($"Created: {key}");

if (key != null)
{

    await jira.AddToCurrentSprintAsync(key);
    Console.WriteLine($"Added {key} to current sprint");

    await jira.MoveToCheckMyPrAsync(key);
    Console.WriteLine($"Moved {key} to 'Check my PR'");
    
    // await jira.DeleteIssueAsync(key);
    // Console.WriteLine($"Deleted {key}");
}

// ---------------------------------------------------------------------------

public class JiraService
{
    private readonly HttpClient _http;
    private readonly string _projectKey;
    private readonly string _checkMyPrTransition;
    private readonly int _boardId;

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public JiraService(string baseUrl, string email, string apiToken, string projectKey, int boardId, string checkMyPrTransition)
    {
        _projectKey          = projectKey;
        _boardId             = boardId;
        _checkMyPrTransition = checkMyPrTransition;

        var token = Convert.ToBase64String(Encoding.ASCII.GetBytes($"{email}:{apiToken}"));
        _http = new HttpClient
        {
            BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/")
        };
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", token);
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    /// <summary>Creates a Bug issue and returns its key (e.g. "CB-42"), or null on failure.</summary>
    public async Task<string?> CreateIssueAsync(string summary, string description)
    {
        var body = JsonSerializer.Serialize(new
        {
            fields = new
            {
                project     = new { key = _projectKey },
                summary,
                description = new
                {
                    type    = "doc",
                    version = 1,
                    content = new[]
                    {
                        new
                        {
                            type    = "paragraph",
                            content = new[] { new { type = "text", text = description } }
                        }
                    }
                },
                issuetype = new { name = "Bug" }
            }
        }, JsonOpts);

        var response = await _http.PostAsync("rest/api/3/issue",
            new StringContent(body, Encoding.UTF8, "application/json"));

        var json = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
        {
            Console.WriteLine($"[Jira] CreateIssue failed ({response.StatusCode}): {json}");
            return null;
        }

        return JsonNode.Parse(json)?["key"]?.GetValue<string>();
    }

    /// <summary>Transitions the issue to the configured "Check my PR" column.</summary>
    public async Task MoveToCheckMyPrAsync(string issueKey)
    {
        var transitionId = await ResolveTransitionIdAsync(issueKey, _checkMyPrTransition);
        if (transitionId is null)
        {
            Console.WriteLine($"[Jira] Transition '{_checkMyPrTransition}' not found for {issueKey}");
            return;
        }

        var body = JsonSerializer.Serialize(new { transition = new { id = transitionId } }, JsonOpts);
        var response = await _http.PostAsync($"rest/api/3/issue/{issueKey}/transitions",
            new StringContent(body, Encoding.UTF8, "application/json"));

        if (!response.IsSuccessStatusCode)
            Console.WriteLine($"[Jira] MoveToCheckMyPr failed ({response.StatusCode}): {await response.Content.ReadAsStringAsync()}");
    }

    /// <summary>Permanently deletes the issue.</summary>
    public async Task DeleteIssueAsync(string issueKey)
    {
        var response = await _http.DeleteAsync($"rest/api/3/issue/{issueKey}");
        if (!response.IsSuccessStatusCode)
            Console.WriteLine($"[Jira] DeleteIssue failed ({response.StatusCode}): {await response.Content.ReadAsStringAsync()}");
    }

    /// <summary>Finds the active sprint for the configured board and adds the issue to it.</summary>
    public async Task AddToCurrentSprintAsync(string issueKey)
    {
        var sprintId = await ResolveActiveSprintIdAsync();
        if (sprintId is null)
        {
            Console.WriteLine($"[Jira] No active sprint found for board {_boardId}");
            return;
        }

        var body = JsonSerializer.Serialize(new { issues = new[] { issueKey } }, JsonOpts);
        var response = await _http.PostAsync($"rest/agile/1.0/sprint/{sprintId}/issue",
            new StringContent(body, Encoding.UTF8, "application/json"));

        if (!response.IsSuccessStatusCode)
            Console.WriteLine($"[Jira] AddToCurrentSprint failed ({response.StatusCode}): {await response.Content.ReadAsStringAsync()}");
    }

    private async Task<int?> ResolveActiveSprintIdAsync()
    {
        var response = await _http.GetAsync($"rest/agile/1.0/board/{_boardId}/sprint?state=active");
        if (!response.IsSuccessStatusCode) return null;

        var values = JsonNode.Parse(await response.Content.ReadAsStringAsync())?["values"]?.AsArray();
        if (values is null || values.Count == 0) return null;

        return values[0]?["id"]?.GetValue<int>();
    }

    private async Task<string?> ResolveTransitionIdAsync(string issueKey, string transitionName)
    {
        var response = await _http.GetAsync($"rest/api/3/issue/{issueKey}/transitions");
        if (!response.IsSuccessStatusCode) return null;

        var transitions = JsonNode.Parse(await response.Content.ReadAsStringAsync())?["transitions"]?.AsArray();
        if (transitions is null) return null;

        foreach (var t in transitions)
        {
            if (string.Equals(t?["name"]?.GetValue<string>(), transitionName, StringComparison.OrdinalIgnoreCase))
                return t?["id"]?.GetValue<string>();
        }

        return null;
    }
}
