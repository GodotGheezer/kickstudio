using KickStudio.Core.Languages;

namespace KickStudio.Core.Projects;

/// <summary>A project folder and its manifest.</summary>
public sealed class KickProject
{
    private KickProject(string rootDirectory, ProjectManifest manifest)
    {
        RootDirectory = rootDirectory;
        Manifest = manifest;
    }

    public string RootDirectory { get; }

    public ProjectManifest Manifest { get; }

    public string ManifestPath => Path.Combine(RootDirectory, ProjectManifest.FileName);

    public string EntryPath => Resolve(Manifest.Entry);

    /// <summary>The language of the entry file, which decides how the project is built.</summary>
    public ProjectLanguage Language => ProjectLanguage.ForFile(Manifest.Entry);

    public string OutputDirectory => Resolve(Manifest.OutputDirectory);

    public string ProgramPath => Path.Combine(OutputDirectory, Manifest.OutputName + ".prg");

    public string DiskImagePath => Path.Combine(OutputDirectory, Manifest.OutputName + ".d64");

    public string CartridgePath => Path.Combine(OutputDirectory, Manifest.OutputName + ".crt");

    /// <summary>A raw cartridge ROM image the program may write itself with .file (for big banked cartridges).</summary>
    public string CartridgeBinaryPath => Path.Combine(OutputDirectory, Manifest.OutputName + ".bin");

    /// <summary>The file VICE starts: the .prg, .d64 or .crt, depending on the active profile's output type.</summary>
    public string RunImagePath => Manifest.GetOutputFormat() switch
    {
        OutputFormat.D64 => DiskImagePath,
        OutputFormat.Crt => CartridgePath,
        _ => ProgramPath,
    };

    public string AsmInfoPath => Path.Combine(OutputDirectory, "asminfo.txt");

    /// <summary>Scratch folder for live checks while typing, so they never touch the real build output.</summary>
    public string CheckDirectory => Path.Combine(OutputDirectory, ".check");

    public string CheckAsmInfoPath => Path.Combine(CheckDirectory, "asminfo.txt");

    /// <summary>Kick Assembler names the -vicesymbols file after the entry source file, not the output.</summary>
    public string ViceSymbolsPath => Path.Combine(OutputDirectory, Path.GetFileNameWithoutExtension(Manifest.Entry) + ".vs");

    /// <summary>Kick Assembler names the -debugdump file after the output program.</summary>
    public string DebugDumpPath => Path.Combine(OutputDirectory, Manifest.OutputName + ".dbg");

    /// <summary>Labels only (no break/watch commands), for VICE during a debug session where the IDE sets checkpoints itself.</summary>
    public string DebugLabelsPath => Path.Combine(OutputDirectory, Path.GetFileNameWithoutExtension(Manifest.Entry) + ".labels.vs");

    /// <summary>Folder the IDE writes generated asset includes into (added to the library path).</summary>
    public string GeneratedDirectory => Path.Combine(OutputDirectory, "gen");

    /// <summary>
    /// The same project with a generated Kick Assembler file as its entry. What the file imports is also looked for in the
    /// folder of the program it was made from. Not for saving.
    /// </summary>
    internal KickProject WithGeneratedEntry(string path, Basic.KsbOutput converted)
    {
        var manifest = ProjectManifest.FromJson(Manifest.ToJson());
        manifest.Entry = path;
        manifest.LibraryDirectories.InsertRange(0, converted.Files.Prepend(EntryPath).Select(f => Path.GetDirectoryName(f)!).Distinct());
        return new KickProject(RootDirectory, manifest) { IsConverted = true, Parts = converted.Parts, Streams = converted.Streams, SavesGames = converted.SavesGames };
    }

    /// <summary>True when the entry was made from a program in another language, which then needs help to start from a cartridge.</summary>
    internal bool IsConverted { get; private init; }

    /// <summary>True when a converted program saves games on its cartridge.</summary>
    internal bool SavesGames { get; private init; }

    /// <summary>Files with parts of a converted program, which go on the disk or the cartridge with it.</summary>
    internal IReadOnlyList<Basic.KsbPartFile> Parts { get; private init; } = [];

    /// <summary>Files in the generated folder with sprites that a converted program reads from its cartridge.</summary>
    internal IReadOnlyList<string> Streams { get; private init; } = [];

    public string Resolve(string relativePath) =>
        Path.GetFullPath(Path.Combine(RootDirectory, relativePath));

    /// <summary>What is wrong with a library folder entry, as a message for the user, or null when it is a folder.</summary>
    public string? LibraryDirectoryProblem(string entry)
    {
        string path;
        try
        {
            path = Resolve(entry);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return $"{entry} is not a valid path.";
        }

        return Directory.Exists(path) ? null
            : File.Exists(path) ? $"{entry} is a file, not a folder."
            : $"The folder {entry} does not exist.";
    }

    /// <summary>Loads the project in a folder, or the project whose folder holds the given file (its kickstudio.json).</summary>
    public static KickProject Load(string rootDirectory)
    {
        var root = Path.GetFullPath(rootDirectory);
        if (File.Exists(root))
        {
            root = Path.GetDirectoryName(root)!;
        }

        var manifestPath = Path.Combine(root, ProjectManifest.FileName);
        if (!File.Exists(manifestPath))
        {
            throw new FileNotFoundException($"No {ProjectManifest.FileName} found in {root}.", manifestPath);
        }

        return new KickProject(root, ProjectManifest.FromJson(File.ReadAllText(manifestPath)));
    }

    public void Save() => File.WriteAllText(ManifestPath, Manifest.ToJson());

    /// <summary>Creates a new project folder with a manifest and a small starter program.</summary>
    public static KickProject Create(string rootDirectory, string name, ProjectLanguage? language = null)
    {
        language ??= ProjectLanguage.KickAssembler;
        var root = Path.GetFullPath(rootDirectory);
        Directory.CreateDirectory(root);
        if (File.Exists(Path.Combine(root, ProjectManifest.FileName)))
        {
            throw new IOException($"{root} already contains a KickStudio project.");
        }

        var manifest = new ProjectManifest { Name = name, OutputName = SafeFileName(name), Entry = "src/main" + language.Extensions[0] };
        var project = new KickProject(root, manifest);
        Directory.CreateDirectory(Path.GetDirectoryName(project.EntryPath)!);
        Directory.CreateDirectory(Path.Combine(root, "assets"));
        if (!File.Exists(project.EntryPath))
        {
            File.WriteAllText(project.EntryPath, language.StarterProgram);
        }

        File.WriteAllText(Path.Combine(root, ".gitignore"), "build/\n");
        project.Save();
        return project;
    }

    private static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) || c == ' ' ? '_' : c).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "game" : cleaned.ToLowerInvariant();
    }

    internal const string StarterProgram = """
        // Starter program created by KickStudio.
        // Press F5 to build and run it in VICE.

        // VIC_, SID_, CIA1_, CIA2_ and KERNAL_ names for the C64's addresses, written on every build.
        #import "hardware.asm"

        BasicUpstart2(start)

        * = $0810 "Main"
        start:
                sei
                lda #BLACK
                sta VIC_BG_COLOR0       // background color ($d021)
        loop:
                inc VIC_BORDER_COLOR    // cycle the border color ($d020)
                jmp loop

        // Sprites and other assets in the assets folder are exported on every build.
        #import "assets.asm"

        """;
}
