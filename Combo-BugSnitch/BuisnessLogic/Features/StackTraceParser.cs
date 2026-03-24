using System.Text.RegularExpressions;

namespace Combo_BugSnitch.BuisnessLogic.Features;


public class StackTraceParser
{
    // C#: "in /src/Combo.Api/Service.cs:line 45"
    private static readonly Regex CSharpPattern = new(
        @"in\s+([\w/\\.:\-]+\.cs):line\s+(\d+)",
        RegexOptions.Compiled | RegexOptions.Multiline);

    // TypeScript/Node.js — with or without leading function name:
    // "at UserRoute (/app/routes/index.tsx:42:15)"
    // "at /app/routes/index.tsx:42:15"
    private static readonly Regex TypeScriptPattern = new(
        @"at\s+(?:\S+\s+)?\(?(/(?:src|app)/[\w/\\.:\-@]+\.(?:ts|tsx|js)):(\d+):\d+\)?",
        RegexOptions.Compiled | RegexOptions.Multiline);

    public static List<(string FilePath, int Line)> ExtractFiles(string stackTrace)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var results = new List<(string FilePath, int Line)>();

        foreach (var pattern in new[] { CSharpPattern, TypeScriptPattern })
        {
            foreach (Match match in pattern.Matches(stackTrace))
            {
                var filePath = match.Groups[1].Value;
                var line = int.Parse(match.Groups[2].Value);

                if (!filePath.Contains("node_modules", StringComparison.OrdinalIgnoreCase) && seen.Add(filePath))
                    results.Add((filePath, line));
            }
        }

        return results;
    }
}
