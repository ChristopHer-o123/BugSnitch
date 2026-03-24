using System.Text.RegularExpressions;

namespace Combo_BugSnitch.BuisnessLogic.Features;


public class StackTraceParser
{
    private static readonly Regex FileLinePattern = new(
        @"in\s+([\w/\\.:\-]+\.cs):line\s+(\d+)",
        RegexOptions.Compiled | RegexOptions.Multiline);

    private static readonly Regex JsFileLinePattern = new(
        @"at\s+.*?\((/src/[\w/\\.:\-]+\.[jt]sx?):(\d+):\d+\)",
        RegexOptions.Compiled | RegexOptions.Multiline);

    public static List<(string FilePath, int Line)> ExtractFiles(string stackTrace)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var results = new List<(string FilePath, int Line)>();

        foreach (Match match in FileLinePattern.Matches(stackTrace))
        {
            var filePath = match.Groups[1].Value;
            var line = int.Parse(match.Groups[2].Value);

            if (filePath.StartsWith("/src/", StringComparison.OrdinalIgnoreCase) && seen.Add(filePath))
                results.Add((filePath, line));
        }

        return results;
    }

    public static List<(string FilePath, int Line)> ExtractFilesJavaScript(string stackTrace)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var results = new List<(string FilePath, int Line)>();

        foreach (Match match in JsFileLinePattern.Matches(stackTrace))
        {
            var filePath = match.Groups[1].Value;
            var line = int.Parse(match.Groups[2].Value);

            if (seen.Add(filePath))
                results.Add((filePath, line));
        }

        return results;
    }
}
