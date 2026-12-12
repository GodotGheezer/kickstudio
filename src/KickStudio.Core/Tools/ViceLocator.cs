namespace KickStudio.Core.Tools;

/// <summary>
/// Finds the VICE x64sc emulator: explicit setting, the copy KickStudio downloaded,
/// PATH, then common install folders.
/// </summary>
public static class ViceLocator
{
    public const string EmulatorName = "x64sc";

    public static string? Find(string? configuredPath, string dataDirectory, string? pathVariable = null)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath) && File.Exists(configuredPath))
        {
            return configuredPath;
        }

        var exe = ExecutableSearch.ExecutableName(EmulatorName);
        var downloaded = ExecutableSearch.FindUnder([Path.Combine(dataDirectory, "vice")], Path.Combine("bin", exe));
        if (downloaded is not null)
        {
            return downloaded;
        }

        var onPath = ExecutableSearch.FindOnPath(EmulatorName, pathVariable);
        if (onPath is not null)
        {
            return onPath;
        }

        return ExecutableSearch.FindUnder(CommonRoots(), Path.Combine("bin", exe), IsViceFolder)
            ?? ExecutableSearch.FindUnder(CommonRoots(), exe, IsViceFolder);
    }

    private static bool IsViceFolder(string name) => name.Contains("VICE", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<string> CommonRoots()
    {
        if (OperatingSystem.IsWindows())
        {
            yield return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            yield return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");
            yield return @"C:\";
            yield return @"C:\Tools";
        }
        else if (OperatingSystem.IsMacOS())
        {
            yield return "/Applications";
            yield return "/opt/homebrew/bin";
            yield return "/usr/local/bin";
        }
        else
        {
            yield return "/usr/bin";
            yield return "/usr/local/bin";
            yield return "/snap/bin";
        }
    }
}
