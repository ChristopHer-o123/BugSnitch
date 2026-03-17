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
                Console.WriteLine($"[patch] Resolving: {fix.FilePath} → {localPath}");
                Console.WriteLine($"[patch] File exists: {File.Exists(localPath)}, Patches count: {fix.Patches.Count}");
                var fileText = await File.ReadAllTextAsync(localPath);
                var normalizedFile = fileText.Replace("\r\n", "\n");
                var patchApplied = false;

                foreach (var patch in fix.Patches)
                {
                    var normalizedOld = patch.OldCode?.Replace("\r\n", "\n") ?? string.Empty;
                    Console.WriteLine($"[patch] OldCode length: {normalizedOld.Length}, empty: {string.IsNullOrEmpty(normalizedOld)}");
                    if (string.IsNullOrEmpty(normalizedOld)) continue;

                    var found = normalizedFile.Contains(normalizedOld);
                    Console.WriteLine($"[patch] Match found: {found}");
                    if (found)
                    {
                        normalizedFile = normalizedFile.Replace(normalizedOld, patch.NewCode?.Replace("\r\n", "\n") ?? string.Empty);
                        patchApplied = true;
                    }
                    else
                    {
                        analysis.Errors.Add($"Patch target not found in {localPath}: {normalizedOld}");
                    }
                }

                if (patchApplied)
                {
                    // preserve original line endings
                    var output = fileText.Contains("\r\n") ? normalizedFile.Replace("\n", "\r\n") : normalizedFile;
                    await File.WriteAllTextAsync(localPath, output);
                    analysis.AppliedFiles.Add(fix.FilePath);
                }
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
