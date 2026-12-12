using System.Diagnostics;
using System.Text.RegularExpressions;

namespace KickStudio.Core.Tools;

/// <summary>
/// JVM options that make short Kick Assembler runs start faster. On Java 19 and newer, KickStudio
/// keeps an application class-data sharing (AppCDS) archive per Kick Assembler jar, so the classes
/// Kick loads are mapped from the archive instead of being parsed again on every build.
/// </summary>
public static partial class JavaOptions
{
    private static readonly Dictionary<string, int?> VersionCache = new(StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex("version \"(?:1\\.)?(?<major>\\d+)")]
    private static partial Regex VersionPattern();

    /// <summary>Parses the major version from `java -version` output ("1.8.0_391" is 8, "21.0.1" is 21).</summary>
    public static int? ParseMajorVersion(string versionOutput) =>
        VersionPattern().Match(versionOutput) is { Success: true } m && int.TryParse(m.Groups["major"].Value, out var v) ? v : null;

    public static int? GetMajorVersion(string javaPath)
    {
        lock (VersionCache)
        {
            if (VersionCache.TryGetValue(javaPath, out var cached))
            {
                return cached;
            }
        }

        int? version = null;
        try
        {
            var startInfo = new ProcessStartInfo(javaPath, "-version")
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var process = Process.Start(startInfo);
            if (process is not null)
            {
                var text = process.StandardError.ReadToEnd() + process.StandardOutput.ReadToEnd();
                process.WaitForExit(10_000);
                version = ParseMajorVersion(text);
            }
        }
        catch (System.ComponentModel.Win32Exception)
        {
            version = null;
        }

        lock (VersionCache)
        {
            VersionCache[javaPath] = version;
        }

        return version;
    }

    /// <summary>Options placed before -jar. Empty when the Java version is unknown or too old.</summary>
    public static IReadOnlyList<string> ForShortRuns(int? javaMajorVersion, string kickAssJarPath, string cacheDirectory)
    {
        var options = new List<string> { "-XX:TieredStopAtLevel=1", "-XX:+UseSerialGC" };
        if (javaMajorVersion is null)
        {
            return [];
        }

        if (javaMajorVersion >= 19)
        {
            // One archive per jar version (size + timestamp), so a Kick Assembler update starts a fresh archive.
            var info = new FileInfo(kickAssJarPath);
            var key = info.Exists ? $"{info.Length:x}-{info.LastWriteTimeUtc.Ticks:x}" : "unknown";
            Directory.CreateDirectory(cacheDirectory);
            options.Add("-XX:+AutoCreateSharedArchive");
            options.Add("-XX:SharedArchiveFile=" + Path.Combine(cacheDirectory, $"kickass-{javaMajorVersion}-{key}.jsa"));
        }

        return options;
    }
}
