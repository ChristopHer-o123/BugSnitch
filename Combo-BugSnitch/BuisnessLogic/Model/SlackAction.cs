using System.Text.Json.Serialization;

namespace Combo_BugSnitch.BuisnessLogic.Model;

public class SlackActionPayload
{
    [JsonPropertyName("actions")]
    public List<SlackAction> Actions { get; set; }

    [JsonPropertyName("container")]
    public SlackContainer Container { get; set; }

    [JsonPropertyName("response_url")]
    public string ResponseUrl { get; set; }
}

public class SlackContainer
{
    [JsonPropertyName("channel_id")]
    public string ChannelId { get; set; }

    [JsonPropertyName("message_ts")]
    public string MessageTs { get; set; }
}

public class SlackAction
{
    [JsonPropertyName("action_id")]
    public string ActionId { get; set; }

    [JsonPropertyName("value")]
    public string Value { get; set; }
}