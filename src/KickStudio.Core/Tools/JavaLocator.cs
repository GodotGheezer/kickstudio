namespace KickStudio.Core.Tools;

/// <summary>Finds a Java runtime: explicit setting, bundled JRE (jre next to the app, or in the macOS bundle's Resources), JAVA_HOME, then PATH.</summary>
public static class JavaLocator
{
    public static string? Find(string? configuredPath = null)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath) && File.Exists(configuredPath))
        {
            return configuredPath;
        }

        var java = ExecutableSearch.ExecutableName("java");
        // Next to the app, or in Contents/Resources of the macOS app bundle (the executable is in Contents/MacOS).
        string[] bundled =
        [
            Path.Combine(AppContext.BaseDirectory, "jre", "bin", java),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Resources", "jre", "bin", java)),
        ];
        if (bundled.FirstOrDefault(File.Exists) is { } found)
        {
            return found;
        }

        var javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (!string.IsNullOrEmpty(javaHome))
        {
            var fromHome = Path.Combine(javaHome, "bin", java);
            if (File.Exists(fromHome))
            {
                return fromHome;
            }
        }

        return ExecutableSearch.FindOnPath("java");
    }
}

/// <summary>Finds KickAss.jar: explicit setting, next to the app, then the data folder.</summary>
public static class KickAssemblerLocator
{
    public static string? Find(string? configuredPath, string dataDirectory)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath) && File.Exists(configuredPath))
        {
            return configuredPath;
        }

        string[] candidates =
        [
            Path.Combine(AppContext.BaseDirectory, "kickass", "KickAss.jar"),
            Path.Combine(dataDirectory, "kickass", "KickAss.jar"),
        ];
        return candidates.FirstOrDefault(File.Exists);
    }
}
