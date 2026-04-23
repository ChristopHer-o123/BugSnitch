using System.Text;
using Combo_BugSnitch.BuisnessLogic.Model;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;

namespace Combo_BugSnitch.BuisnessLogic.Service;

public class SlackService : ISlackService
{
    private readonly Config _config;
    private readonly ILogger<SlackService> _logger;
    private static readonly HttpClient HttpClient = new();

    public SlackService(Config config, ILogger<SlackService> logger)
    {
        _config = config;
        _logger = logger;
    }

    public async Task SendMessageAsync(string message, int errorEventId, bool log = false)
    {
        var payload = new
        {
            channel = _config.Slack.Channel,
            blocks = new object[]
            {
                new
                {
                    type = "section",
                    text = new { type = "mrkdwn", text = $"{message}" }
                },
                new
                {
                    type = "actions",
                    elements = new[]
                    {
                        new
                        {
                            type = "button",
                            text = new { type = "plain_text", text = "🤖 Handle" },
                            value = errorEventId.ToString(),
                            action_id = "handle_error_event",
                            style = "primary"
                        },
                        new
                        {
                            type = "button",
                            text = new { type = "plain_text", text = "🚫 Ignore" },
                            value = errorEventId.ToString(),
                            action_id = "ignore_error_event",
                            style = "danger"
                        }
                    }
                }
            }
        };

        var content = new StringContent(JsonConvert.SerializeObject(payload), Encoding.UTF8, "application/json");
        var response = await HttpClient.PostAsync(_config.Slack.WebhookUrl, content);
        if (!response.IsSuccessStatusCode)
            _logger.LogError("Failed to send message to Slack. Status code: {StatusCode}", response.StatusCode);
        else
            _logger.LogInformation("Message sent to Slack successfully");
    }

    public async Task ReplaceMessageAsync(string responseUrl, string text)
    {
        var payload = new
        {
            replace_original = true,
            blocks = new object[]
            {
                new
                {
                    type = "section",
                    text = new { type = "mrkdwn", text = text }
                }
            }
        };

        var content = new StringContent(JsonConvert.SerializeObject(payload), Encoding.UTF8, "application/json");
        var response = await HttpClient.PostAsync(responseUrl, content);
        if (!response.IsSuccessStatusCode)
            _logger.LogError("Failed to replace Slack message. Status code: {StatusCode}", response.StatusCode);
    }

    public async Task SendWeeklySummaryAsync(WeeklySummary s)
    {
        var text = BuildWeeklySummaryText(s);

        var payload = new
        {
            channel = _config.Slack.Channel,
            blocks = new object[]
            {
                new { type = "section", text = new { type = "mrkdwn", text } }
            }
        };

        var content = new StringContent(JsonConvert.SerializeObject(payload), Encoding.UTF8, "application/json");
        var response = await HttpClient.PostAsync(_config.Slack.WebhookUrl, content);
        if (!response.IsSuccessStatusCode)
            _logger.LogError("Failed to send weekly summary to Slack. Status code: {StatusCode}", response.StatusCode);
        else
            _logger.LogInformation("Weekly summary sent to Slack");
    }

    private string BuildWeeklySummaryText(WeeklySummary s)
    {
        const string divider = "*────────────────────────────────*";
        const int ListLimit = 10;

        var browse = string.IsNullOrWhiteSpace(_config.Summary.JiraBrowseBaseUrl)
            ? $"{_config.Jira.BaseUrl.TrimEnd('/')}/browse"
            : _config.Summary.JiraBrowseBaseUrl.TrimEnd('/');

        var systemName = _config.KubernetesWatcher.Pods
            .ToDictionary(p => p.SystemId, p => p.Name);

        string SystemLabel(int id) => systemName.TryGetValue(id, out var n) ? n : $"system {id}";

        var sb = new StringBuilder();
        sb.AppendLine();
        sb.AppendLine("📊 *BugSnitch Week Summary* 📊");
        sb.AppendLine(divider);
        sb.AppendLine($"*Period:* {s.From:yyyy-MM-dd} → {s.To:yyyy-MM-dd}");
        sb.AppendLine($"*Total caught:* {s.TotalOccurrences} error logs  _({s.TotalCaught} unique)_");
        sb.AppendLine(divider);

        sb.AppendLine($"✅ *Jira tickets created:* {s.JiraCreated.Count}");
        foreach (var row in s.JiraCreated.Take(ListLimit))
            sb.AppendLine($"    • <{browse}/{row.JiraIssueKey}|{row.JiraIssueKey}>{(string.IsNullOrWhiteSpace(row.Header) ? "" : $" — {Escape(row.Header)}")}");
        if (s.JiraCreated.Count > ListLimit)
            sb.AppendLine($"    _…and {s.JiraCreated.Count - ListLimit} more_");
        sb.AppendLine(divider);

        sb.AppendLine($"⚠️ *Not solveable:* {s.NotSolveable.Count}");
        foreach (var row in s.NotSolveable.Take(ListLimit))
        {
            var label = !string.IsNullOrWhiteSpace(row.Header)
                ? Escape(row.Header)
                : Escape(Truncate(row.LogSnippet, 120));
            sb.AppendLine($"    • {row.OccurrenceCount}× {label}  _({SystemLabel(row.SystemId)})_");
        }
        if (s.NotSolveable.Count > ListLimit)
            sb.AppendLine($"    _…and {s.NotSolveable.Count - ListLimit} more_");
        sb.AppendLine(divider);

        sb.AppendLine($"🚫 *Ignored:* {s.IgnoredCount}     📂 *Still open:* {s.StillOpenCount}");

        if (s.BySystem.Count > 0)
            sb.AppendLine($"*By system:* {string.Join(", ", s.BySystem.OrderByDescending(kv => kv.Value).Select(kv => $"{SystemLabel(kv.Key)} {kv.Value}"))}");

        if (s.ByCriticalLevel.Count > 0)
        {
            var order = new[] { "critical", "high", "medium", "low" };
            var ordered = s.ByCriticalLevel
                .OrderBy(kv => { var i = Array.IndexOf(order, kv.Key); return i < 0 ? int.MaxValue : i; });
            sb.AppendLine($"*By level:* {string.Join(", ", ordered.Select(kv => $"{LevelEmoji(kv.Key)} {kv.Key} {kv.Value}"))}");
        }

        if (s.TopRecurring.Count > 0)
        {
            sb.AppendLine(divider);
            sb.AppendLine("🔁 *Top recurring:*");
            foreach (var row in s.TopRecurring)
            {
                var label = !string.IsNullOrWhiteSpace(row.Header)
                    ? Escape(row.Header)
                    : Escape(Truncate(row.LogSnippet, 120));
                var jiraLink = string.IsNullOrWhiteSpace(row.JiraIssueKey)
                    ? ""
                    : $" — <{browse}/{row.JiraIssueKey}|{row.JiraIssueKey}>";
                sb.AppendLine($"    • {row.OccurrenceCount}× {label}  _({SystemLabel(row.SystemId)})_{jiraLink}");
            }
        }

        return sb.ToString();
    }

    private static string LevelEmoji(string level) => level switch
    {
        "critical" => "🔴",
        "high"     => "🟠",
        "medium"   => "🟡",
        "low"      => "🟢",
        _          => "⚪"
    };

    private static string Escape(string s) =>
        s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    private static string Truncate(string s, int max) =>
        string.IsNullOrEmpty(s) || s.Length <= max ? s ?? "" : s.Substring(0, max) + "…";

    public async Task UpdateStatusAsync(string channelId, string messageTs, string statusText)
    {
        var token = _config.Slack.BotToken;
        var payload = new
        {
            channel = channelId,
            ts = messageTs,
            text = $"*Ai-Of-Sauron*\n{statusText}",
            blocks = new object[]
            {
                new
                {
                    type = "section",
                    text = new { type = "mrkdwn", text = $"*Ai-Of-Sauron*\n{statusText}" }
                }
            }
        };

        var request = new HttpRequestMessage(HttpMethod.Post, _config.Slack.UpdateUrl);
        request.Headers.Add("Authorization", $"Bearer {token}");
        request.Content = new StringContent(JsonConvert.SerializeObject(payload), Encoding.UTF8, "application/json");

        var response = await HttpClient.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();

        // Slack always returns HTTP 200 — check the JSON body for the real result
        var slackResponse = JsonConvert.DeserializeObject<dynamic>(body);
        if (slackResponse?.ok != true)
            _logger.LogError("Slack chat.update failed: {Body}", body);
    }
}

public interface ISlackService
{
    Task SendMessageAsync(string message, int errorEventId, bool log = false);
    Task ReplaceMessageAsync(string responseUrl, string text);
    Task UpdateStatusAsync(string channelId, string messageTs, string statusText);
    Task SendWeeklySummaryAsync(WeeklySummary summary);
}
