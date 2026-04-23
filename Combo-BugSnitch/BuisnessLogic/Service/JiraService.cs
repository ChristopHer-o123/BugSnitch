using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;

public class JiraService : IJiraService
{
    private readonly HttpClient _http;
    private readonly Config _config;
    private readonly ILogger<JiraService> _logger;

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public JiraService(Config config, ILogger<JiraService> logger)
    {
       _config = config;
       _logger = logger;

        var token = Convert.ToBase64String(Encoding.ASCII.GetBytes($"{_config.Jira.Email}:{_config.Jira.ApiToken}"));
        _http = new HttpClient
        {
            BaseAddress = new Uri(_config.Jira.BaseUrl.TrimEnd('/') + "/")
        };
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", token);
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    /// <summary>Creates a Bug issue and returns its key (e.g. "CB-42"), or null on failure.</summary>
    public async Task<string?> CreateIssueAsync(string summary, string description, string? fixVersion = null)
    {
        var fields = new Dictionary<string, object>
        {
            ["project"]     = new { key = _config.Jira.ProjectKey },
            ["summary"]     = summary,
            ["description"] = new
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
            ["issuetype"] = new { name = "Bug" }
        };
        
        if (!string.IsNullOrWhiteSpace(_config.Jira.ReporterAccountId))
        {
            fields["assignee"] = new { accountId = _config.Jira.ReporterAccountId };
        }

        var body = JsonSerializer.Serialize(new { fields }, JsonOpts);

        var response = await _http.PostAsync("rest/api/3/issue",
            new StringContent(body, Encoding.UTF8, "application/json"));

        var json = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogError("[Jira] CreateIssue failed ({StatusCode}): {Body}", response.StatusCode, json);
            return null;
        }

        var issueKey = JsonNode.Parse(json)?["key"]?.GetValue<string>();

        if (issueKey is not null && !string.IsNullOrWhiteSpace(fixVersion))
            await SetFixVersionAsync(issueKey, fixVersion);

        return issueKey;
    }

    private async Task SetFixVersionAsync(string issueKey, string fixVersion)
    {
        var payload = new
        {
            fields = new Dictionary<string, object>
            {
                ["fixVersions"] = new[] { new { name = fixVersion } }
            }
        };

        var body = JsonSerializer.Serialize(payload, JsonOpts);
        var response = await _http.PutAsync($"rest/api/3/issue/{issueKey}",
            new StringContent(body, Encoding.UTF8, "application/json"));

        if (!response.IsSuccessStatusCode)
            _logger.LogError("[Jira] SetFixVersion failed for {IssueKey} ({StatusCode}): {Body}",
                issueKey, response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    /// <summary>Transitions the issue to the configured "Check my PR" column.</summary>
    public async Task MoveToCheckMyPrAsync(string issueKey)
    {
        var transitionId = await ResolveTransitionIdAsync(issueKey, _config.Jira.CheckMyPrTransition);
        if (transitionId is null)
        {
            _logger.LogWarning("[Jira] Transition '{Transition}' not found for {IssueKey}", _config.Jira.CheckMyPrTransition, issueKey);
            return;
        }

        var body = JsonSerializer.Serialize(new { transition = new { id = transitionId } }, JsonOpts);
        var response = await _http.PostAsync($"rest/api/3/issue/{issueKey}/transitions",
            new StringContent(body, Encoding.UTF8, "application/json"));

        if (!response.IsSuccessStatusCode)
            _logger.LogError("[Jira] MoveToCheckMyPr failed ({StatusCode}): {Body}", response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    /// <summary>Permanently deletes the issue.</summary>
    public async Task DeleteIssueAsync(string issueKey)
    {
        var response = await _http.DeleteAsync($"rest/api/3/issue/{issueKey}");
        if (!response.IsSuccessStatusCode)
            _logger.LogError("[Jira] DeleteIssue failed ({StatusCode}): {Body}", response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    /// <summary>Finds the active sprint for the configured board and adds the issue to it.</summary>
    public async Task<int?> AddToCurrentSprintAsync(string issueKey)
    {
        var sprintId = await ResolveActiveSprintIdAsync();
        if (sprintId is null)
        {
            _logger.LogWarning("[Jira] No active sprint found for board {BoardId}", _config.Jira.BoardId);
            return null;
        }

        var body = JsonSerializer.Serialize(new { issues = new[] { issueKey } }, JsonOpts);
        var response = await _http.PostAsync($"rest/agile/1.0/sprint/{sprintId}/issue",
            new StringContent(body, Encoding.UTF8, "application/json"));

        if (!response.IsSuccessStatusCode)
            _logger.LogError("[Jira] AddToCurrentSprint failed ({StatusCode}): {Body}", response.StatusCode, await response.Content.ReadAsStringAsync());
        return sprintId;
    }

    private async Task<int?> ResolveActiveSprintIdAsync()
    {
        var response = await _http.GetAsync($"rest/agile/1.0/board/{_config.Jira.BoardId}/sprint?state=active");
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogError("[Jira] ResolveActiveSprint failed ({StatusCode}): {Body}", response.StatusCode, await response.Content.ReadAsStringAsync());
            return null;
        }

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

public interface IJiraService
{
    Task<string?> CreateIssueAsync(string summary, string description, string? fixVersion = null);
    Task MoveToCheckMyPrAsync(string issueKey);
    Task DeleteIssueAsync(string issueKey);
    Task<int?> AddToCurrentSprintAsync(string issueKey);
}