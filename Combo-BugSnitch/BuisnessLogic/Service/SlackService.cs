using System.Text;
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
}
