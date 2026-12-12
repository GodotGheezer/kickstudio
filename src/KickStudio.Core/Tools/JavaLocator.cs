namespace KickStudio.Core.Tools;

/// <summary>Finds a Java runtime: explicit setting, bundled JRE, JAVA_HOME, then PATH.</summary>
public static class JavaLocator
{
    public static string? Find(string? configuredPath = null)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath) && File.Exists(configuredPath))
        {
            return configuredPath;
        }

        var java = ExecutableSearch.ExecutableName("java");
        var bundled = Path.Combine(AppContext.BaseDirectory, "jre", "bin", java);
        if (File.Exists(bundled))
        {
            return bundled;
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
