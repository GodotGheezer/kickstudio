using System.Text.Json;
using KickStudio.Core.Projects;

namespace KickStudio.Core.Settings;

/// <summary>Per-user settings, stored as settings.json in the KickStudio data folder.</summary>
public sealed class AppSettings
{
    /// <summary>Path to KickAss.jar. Null means "look next to the app, then in the data folder".</summary>
    public string? KickAssemblerJarPath { get; set; }

    /// <summary>Path to java / java.exe. Null means "bundled JRE, then JAVA_HOME, then PATH".</summary>
    public string? JavaPath { get; set; }

    /// <summary>Path to x64sc / x64sc.exe. Null means "auto-detect".</summary>
    public string? VicePath { get; set; }

    /// <summary>TCP port for VICE's binary monitor.</summary>
    public int ViceMonitorPort { get; set; } = 6502;

    /// <summary>Columns between tab stops in the code editor. Tab inserts spaces up to the next stop.</summary>
    public int TabSize { get; set; } = KickStudio.Core.Editing.TabStops.DefaultSize;

    public List<string> RecentProjects { get; set; } = [];

    public string? LastProject { get; set; }

    /// <summary>Folder for settings, downloaded tools and caches.</summary>
    public static string DataDirectory
    {
        get
        {
            var root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(root, "KickStudio");
        }
    }

    public static string DefaultPath => Path.Combine(DataDirectory, "settings.json");

    public static AppSettings Load(string? path = null)
    {
        path ??= DefaultPath;
        if (!File.Exists(path))
        {
            return new AppSettings();
        }

        try
        {
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), ProjectManifest.JsonOptions) ?? new AppSettings();
        }
        catch (JsonException)
        {
            return new AppSettings();
        }
    }

    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, ProjectManifest.JsonOptions));
    }

    public void AddRecentProject(string directory)
    {
        RecentProjects.RemoveAll(p => string.Equals(p, directory, StringComparison.OrdinalIgnoreCase));
        RecentProjects.Insert(0, directory);
        if (RecentProjects.Count > 10)
        {
            RecentProjects.RemoveRange(10, RecentProjects.Count - 10);
        }

        LastProject = directory;
    }
}
