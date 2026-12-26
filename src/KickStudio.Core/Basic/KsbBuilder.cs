using KickStudio.Core.Build;
using KickStudio.Core.Debugging;
using KickStudio.Core.Images;
using KickStudio.Core.Projects;

namespace KickStudio.Core.Basic;

/// <summary>
/// Builds a .ksb project: converts the program to Kick Assembler source in the build folder, has Kick Assembler build that,
/// and brings its messages back to the lines of the .ksb file.
/// </summary>
/// <param name="assembler">Builds the converted program.</param>
public sealed class KsbBuilder(IProjectBuilder assembler) : IProjectBuilder
{
    public const string StarterProgram = """
        ' Starter program created by KickStudio.
        ' Press F5 to build it and debug it in VICE.
        CONST BORDER_COLOR = $D020
        DIM C AS BYTE, W AS WORD

        POKE BORDER_COLOR, 0 : POKE $D021, 0
        PRINT "{clr}{yellow}HELLO FROM KICKSTUDIO!"

        loop:
          FOR C = 0 TO 15
            POKE BORDER_COLOR, C
            FOR W = 1 TO 5000 : NEXT
          NEXT
          GOTO loop

        """;

    /// <summary>The Kick Assembler source that a build makes from the project's program.</summary>
    public static string GeneratedPath(KickProject project, BuildMode mode = BuildMode.Full) =>
        Path.Combine(mode == BuildMode.Check ? project.CheckDirectory : project.OutputDirectory, "basic", Path.GetFileNameWithoutExtension(project.Manifest.Entry) + ".asm");

    public async Task<BuildResult> BuildAsync(
        KickProject project,
        BuildMode mode = BuildMode.Full,
        IReadOnlyDictionary<string, string>? replacements = null,
        Action<string>? onOutputLine = null,
        CancellationToken cancellationToken = default)
    {
        var path = project.EntryPath;
        if (!File.Exists(path))
        {
            return Failed(new Diagnostic(DiagnosticSeverity.Error, $"The entry file {project.Manifest.Entry} was not found.", project.ManifestPath, 1, 1, 1, 1));
        }

        var converted = KsbConverter.Convert(await File.ReadAllTextAsync(replacements?.GetValueOrDefault(path) ?? path, cancellationToken).ConfigureAwait(false), path, KsbAssets.Read(project));
        if (converted.Output is not { } output)
        {
            return Failed([.. converted.Diagnostics]);
        }

        var generated = GeneratedPath(project, mode);
        Directory.CreateDirectory(Path.GetDirectoryName(generated)!);
        var partsDirectory = Path.Combine(mode == BuildMode.Check ? project.CheckDirectory : project.OutputDirectory, KsbParts.Folder);
        if (output.Parts.Count > 0)
        {
            Directory.CreateDirectory(partsDirectory);
        }

        await File.WriteAllTextAsync(generated, output.Text, cancellationToken).ConfigureAwait(false);

        var result = await assembler.BuildAsync(
            project.WithGeneratedEntry(generated, output.Parts, output.SavesGames),
            mode,
            replacements?.Where(r => !DebugInfo.SamePath(r.Key, path)).ToDictionary(),
            onOutputLine,
            cancellationToken).ConfigureAwait(false);
        return result with { Diagnostics = [.. converted.Diagnostics, .. result.Diagnostics.Select(d => ToSource(d, generated, path, output.Lines)).Distinct()] };

        static BuildResult Failed(params IReadOnlyList<Diagnostic> diagnostics) => new(false, 1, string.Empty, diagnostics, null, TimeSpan.Zero);
    }

    /// <summary>The debug information of the last build, by line of the .ksb file.</summary>
    public static DebugInfo LoadDebugInfo(KickProject project)
    {
        var info = DebugInfo.Load(project.DebugDumpPath);
        return KsbConverter.Convert(File.ReadAllText(project.EntryPath), project.EntryPath, KsbAssets.Read(project)).Output is { } output
            ? WithParts(info, output).WithSourceLines(GeneratedPath(project), project.EntryPath, [.. output.Lines.Select(l => l.Line)])
            : info;
    }

    private static DebugInfo WithParts(DebugInfo info, KsbOutput output) =>
        output.PartNames.Count > 0 && info.Labels.FirstOrDefault(l => l.Name == "rt_part") is { } number
            ? info.WithOverlays(new OverlayInfo(number.Address, output.PartNames.Index().ToDictionary(p => KsbParts.BlockName(p.Item), p => p.Index + 1)))
            : info;

    /// <summary>Moves a message about a generated line to the line it came from.</summary>
    public static Diagnostic ToSource(Diagnostic diagnostic, string generated, string source, IReadOnlyList<KsbLineSource> lines)
    {
        if (diagnostic.FilePath is null || diagnostic.IsInsideAssembler || !DebugInfo.SamePath(diagnostic.FilePath, generated))
        {
            return diagnostic;
        }

        var line = diagnostic.Line >= 1 && diagnostic.Line <= lines.Count ? lines[diagnostic.Line - 1] : default;
        return line.IsAssembly
            ? diagnostic with { FilePath = source, Line = line.Line, EndLine = Math.Max(line.Line, line.Line + diagnostic.EndLine - diagnostic.Line) }
            : diagnostic with { FilePath = source, Line = Math.Max(1, line.Line), Column = 1, EndLine = Math.Max(1, line.Line), EndColumn = 1 };
    }
}
