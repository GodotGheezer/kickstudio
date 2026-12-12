namespace KickStudio.Core.Tools;

/// <summary>Finds executables on PATH and in a list of candidate folders.</summary>
public static class ExecutableSearch
{
    public static string ExecutableName(string baseName) =>
        OperatingSystem.IsWindows() ? baseName + ".exe" : baseName;

    public static string? FindOnPath(string baseName, string? pathVariable = null)
    {
        pathVariable ??= Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        var name = ExecutableName(baseName);
        foreach (var dir in pathVariable.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim('"'), name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>Returns the first candidate that exists, searching one level of subfolders in each root.</summary>
    public static string? FindUnder(IEnumerable<string> roots, string relativePath, Func<string, bool>? directoryFilter = null)
    {
        foreach (var root in roots)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
            {
                continue;
            }

            var direct = Path.Combine(root, relativePath);
            if (File.Exists(direct))
            {
                return direct;
            }

            IEnumerable<string> subdirs;
            try
            {
                subdirs = Directory.EnumerateDirectories(root).OrderDescending(StringComparer.OrdinalIgnoreCase).ToList();
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var dir in subdirs)
            {
                if (directoryFilter is not null && !directoryFilter(Path.GetFileName(dir)))
                {
                    continue;
                }

                var candidate = Path.Combine(dir, relativePath);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }
}
