using Combo_BugSnitch.BuisnessLogic.Model;

namespace Combo_BugSnitch.BuisnessLogic.Features;

public class ReaderWriter
{
    private static readonly string containerPrefix = "/src/";

    public static async Task ApplyPatches(BugAnalysisResult analysis, string localBase)
    {
        foreach (var fix in analysis.Fixes)
        {
            var localPath = ResolveLocalPath(fix.FilePath, containerPrefix, localBase);
            if (string.IsNullOrEmpty(localPath))
            {
                analysis.Errors.Add($"Cannot apply fix — LocalSourceBasePath not configured for {fix.FilePath}");
                continue;
            }

            try
            {
                var fileText = await File.ReadAllTextAsync(localPath);
                foreach (var patch in fix.Patches)
                {
                    if (!string.IsNullOrEmpty(patch.OldCode) && fileText.Contains(patch.OldCode))
                        fileText = fileText.Replace(patch.OldCode, patch.NewCode);
                    else
                        analysis.Errors.Add($"Patch target not found in {localPath}: {patch.OldCode}");
                }
                await File.WriteAllTextAsync(localPath, fileText);
                analysis.AppliedFiles.Add(fix.FilePath);
            }
            catch (Exception ex)
            {
                analysis.Errors.Add($"Failed to apply fix to {localPath}: {ex.Message}");
            }
        }
    }


    public static async Task<Dictionary<string, string>> FileContents(List<(string FilePath, int Line)> extracted, string localBase, BugAnalysisResult result)
    {
        var fileContents = new Dictionary<string, string>();

        foreach (var (containerPath, _) in extracted)
        {
            var localPath = ResolveLocalPath(containerPath, containerPrefix, localBase);
            result.AffectedFiles.Add(containerPath);

            if (string.IsNullOrEmpty(localPath))
            {
                result.Errors.Add($"LocalSourceBasePath not configured — cannot read {containerPath}");
                continue;
            }

            try
            {
                var text = await File.ReadAllTextAsync(localPath);
                fileContents[containerPath] = text;
            }
            catch (Exception ex)
            {
                result.Errors.Add($"Could not read {localPath}: {ex.Message}");
            }
        }

        return fileContents;
    }

    private static string ResolveLocalPath(string containerPath, string containerPrefix, string localBase)
    {
        if (string.IsNullOrEmpty(localBase))
            return string.Empty;

        var relative = containerPath.StartsWith(containerPrefix, StringComparison.OrdinalIgnoreCase)
            ? containerPath[containerPrefix.Length..]
            : containerPath.TrimStart('/', '\\');

        relative = relative.Replace('/', Path.DirectorySeparatorChar)
            .Replace('\\', Path.DirectorySeparatorChar);

        return Path.Combine(localBase, relative);
    }
}
