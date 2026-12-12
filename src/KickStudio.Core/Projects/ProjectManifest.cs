using System.Text.Json;
using System.Text.Json.Serialization;

namespace KickStudio.Core.Projects;

/// <summary>A named set of build options, such as Debug or Release.</summary>
public sealed class BuildProfile
{
    /// <summary>Preprocessor symbols passed to Kick Assembler with -define.</summary>
    public List<string> Defines { get; set; } = [];

    /// <summary>Extra VICE command line arguments used when running this profile.</summary>
    public List<string> ViceArguments { get; set; } = [];
}

/// <summary>The kickstudio.json file at the root of a project folder.</summary>
public sealed class ProjectManifest
{
    public const string FileName = "kickstudio.json";

    public int FormatVersion { get; set; } = 1;

    public string Name { get; set; } = "game";

    /// <summary>Entry source file, relative to the project folder.</summary>
    public string Entry { get; set; } = "src/main.asm";

    /// <summary>Build output folder, relative to the project folder.</summary>
    public string OutputDirectory { get; set; } = "build";

    /// <summary>Output program name without extension.</summary>
    public string OutputName { get; set; } = "game";

    /// <summary>Extra library folders, relative to the project folder.</summary>
    public List<string> LibraryDirectories { get; set; } = [];

    public string ActiveProfile { get; set; } = "Debug";

    public Dictionary<string, BuildProfile> Profiles { get; set; } = new()
    {
        ["Debug"] = new BuildProfile { Defines = ["DEBUG"] },
        ["Release"] = new BuildProfile(),
    };

    public BuildProfile GetActiveProfile() =>
        Profiles.TryGetValue(ActiveProfile, out var profile) ? profile : new BuildProfile();

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static ProjectManifest FromJson(string json) =>
        JsonSerializer.Deserialize<ProjectManifest>(json, JsonOptions)
        ?? throw new InvalidDataException("The project manifest is empty.");

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
}
