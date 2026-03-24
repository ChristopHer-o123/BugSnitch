using System.Text.RegularExpressions;
using Combo_BugSnitch.BuisnessLogic.Model;

namespace Combo_BugSnitch.BuisnessLogic.Features;

public class BugHandler
{
    public static string? ExtractExceptionMessage(string log)
    {
        var match = Regex.Match(log, @"(?:System\.)?\w+Exception:\s*(.+)");
        return match.Success ? match.Groups[1].Value.Trim() : null;
    }

    public static string? ExtractTopSourceFrame(string log)
    {
        var match = Regex.Match(log, @"in\s+(/src/[\w/\\.:\-]+\.cs):line\s+(\d+)");
        return match.Success ? $"{match.Groups[1].Value}:line {match.Groups[2].Value}" : null;
    }
    
    public static string CreateBugTitle(string log)
    {
        var exceptionMatch = Regex.Match(log, @"System\.(\w+Exception)");
        var methodMatch = Regex.Match(log, @"at\s+([\w\.]+)\(");

        var exception = exceptionMatch.Success ? exceptionMatch.Groups[1].Value : "Exception";
        var method = methodMatch.Success ? methodMatch.Groups[1].Value : "UnknownMethod";

        return $"{exception} in {method}";
    }

    private static string GetLevelEmoji(string level) => level?.ToLower() switch
    {
        "critical" => "🔴",
        "high"     => "🟠",
        "medium"   => "🟡",
        "low"      => "🟢",
        _          => "⚪"
    };

    public static string CreateBugDescription(ErrorEvent errorEvent, slackReponseType responseType, BugAnalysisResult result, string pullRequestUrl)
    {
        if (responseType == slackReponseType.IdNotFound)
            return "🔴 EventId not found. This message was deleted 🔴";
        
        var bugTitle = CreateBugTitle(errorEvent.LogSnippet);
        var exceptionMessage = ExtractExceptionMessage(errorEvent.LogSnippet);
        var topFrame = ExtractTopSourceFrame(errorEvent.LogSnippet);
        var timestamp = errorEvent.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss");

        CustomizedResponse customizedResponse = new CustomizedResponse();
        switch (responseType)
        {
            case slackReponseType.Failed:
                customizedResponse.Message = $"🚫 *Something went wrong!*      *Time:* {DateTime.Now}";
                customizedResponse.Color = "🔴";
                break;
            case slackReponseType.Handled:
                customizedResponse.Message = $"✅ *The issue has been handled by bugSnitch successfully.*     *Handled:* {DateTime.Now}" +
                    $"\n - Jira Issue: <https://svenska360.atlassian.net/jira/software/c/projects/CB/boards/24?selectedIssue={errorEvent.JiraIssueKey}|Click here>" +
                    $"\n - Pull Request: <{pullRequestUrl}|Click here>";
                customizedResponse.Color = "🟢";
                break;
            case slackReponseType.Ignored:
                customizedResponse.Message = $"🚫 *The issue has been ignored.*      *Time:* {DateTime.Now}";
                customizedResponse.Color = "🟡";
                break;
        }
        var message = $"""
                       {customizedResponse.Color} *Exception Detected in pod logs* {customizedResponse.Color}
                       *────────────────────────────────*
                       *System:* {errorEvent.SystemId}    *Time:* {timestamp}
                       *Level:* {GetLevelEmoji(errorEvent.CriticalLevel)} {errorEvent.CriticalLevel}
                       *────────────────────────────────*
                       *Message:* {errorEvent.Summary}
                       {customizedResponse.Message}
                       
                       *────────────────────────────────*
                       
                       """;
        return message;
    }
}

public class CustomizedResponse
{
    public string Message { get; set; }
    public string Color { get; set; }
}

public enum slackReponseType
{
    Handled = 1,
    Ignored = 2,
    Failed = 3,
    IdNotFound = 4
}