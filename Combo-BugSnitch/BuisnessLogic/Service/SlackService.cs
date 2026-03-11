using System.Text;
using Newtonsoft.Json;

namespace Combo_BugSnitch.BuisnessLogic.Service;

public class SlackService
{
    // private readonly IConfiguration _config;
    //
    // public SlackService(IConfiguration config)
    // {
    //     _config = config;
    // }

    public async Task SendMessageAsync(string message, int errorEventId, bool log = false)
    {
        var channel = "combo-ai";

        HttpClient _httpClient = new HttpClient();
        try
        {
            var payload = new
            {
                channel = "combo-ai",
                blocks = new object[]
                {
                    new
                    {
                        type = "section",
                        text = new { type = "mrkdwn", text = $"*Ai-Of-Sauron*\n{message}" }
                    },
                    new
                    {
                        type = "actions",
                        elements = new[]
                        {
                            new
                            {
                                type = "button",
                                text = new { type = "plain_text", text = "Handle" },
                                value = errorEventId.ToString(),
                                action_id = "handle_error_event"
                            }
                        }
                    }
                }
            };
            var content = new StringContent(JsonConvert.SerializeObject(payload), Encoding.UTF8, "application/json");
            var response =
                await _httpClient.PostAsync(
                    "***REMOVED***", content);
            if (!response.IsSuccessStatusCode)
                Console.WriteLine($"Failed to send message to Slack. Status code: {response.StatusCode}");
            else
                Console.WriteLine("Message sent to Slack successfully!");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"An error occurred: {ex.Message}");
        }
    }
}