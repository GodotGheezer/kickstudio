using System.Diagnostics;
using System.Globalization;
using KickStudio.Core.Build;
using KickStudio.Core.Images;
using KickStudio.Core.Projects;

namespace KickStudio.Core.Basic;

/// <summary>Builds a .bas project into the tokenized program the C64's own BASIC runs. Needs no Kick Assembler.</summary>
public sealed class BasicBuilder : IProjectBuilder
{
    public const string StarterProgram = """
        10 REM STARTER PROGRAM CREATED BY KICKSTUDIO
        20 REM PRESS F5 TO BUILD IT AND RUN IT IN VICE
        30 POKE 53280,0:POKE 53281,0
        40 PRINT "{clr}{yellow}HELLO FROM KICKSTUDIO!"
        50 FOR I=0 TO 15
        60 POKE 53280,I
        70 FOR W=1 TO 100:NEXT W
        80 NEXT I
        90 GOTO 50

        """;

    public async Task<BuildResult> BuildAsync(
        KickProject project,
        BuildMode mode = BuildMode.Full,
        IReadOnlyDictionary<string, string>? replacements = null,
        Action<string>? onOutputLine = null,
        CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();
        var path = project.EntryPath;
        if (!File.Exists(path))
        {
            return Result([new Diagnostic(DiagnosticSeverity.Error, $"The entry file {project.Manifest.Entry} was not found.", project.ManifestPath, 1, 1, 1, 1)], string.Empty);
        }

        var source = await File.ReadAllTextAsync(replacements?.GetValueOrDefault(path) ?? path, cancellationToken).ConfigureAwait(false);
        var program = BasicProgram.Parse(source, path);
        if (mode == BuildMode.Check)
        {
            return Result(program.Diagnostics, string.Empty);
        }

        if (project.Manifest.GetOutputFormat() == OutputFormat.Crt)
        {
            return Result([.. program.Diagnostics, new Diagnostic(DiagnosticSeverity.Error,
                "A BASIC V2 program can't be a cartridge. Choose PRG or D64 in Build > Project Options.", project.ManifestPath, 1, 1, 1, 1)], string.Empty);
        }

        if (program.Diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
        {
            return Result(program.Diagnostics, string.Empty);
        }

        Directory.CreateDirectory(project.OutputDirectory);
        await File.WriteAllBytesAsync(project.ProgramPath, program.Prg, cancellationToken).ConfigureAwait(false);

        // Labels and debug information of an earlier Kick Assembler build don't belong to this program.
        File.Delete(project.ViceSymbolsPath);
        File.Delete(project.DebugDumpPath);

        var packaging = await Task.Run(() => OutputPackager.Package(project), cancellationToken).ConfigureAwait(false);
        var size = program.Prg.Length - 2;
        var end = BasicProgram.LoadAddress + size - 1;
        var text = string.Create(CultureInfo.InvariantCulture, $"BASIC program: {size} bytes, ${BasicProgram.LoadAddress:x4}-${end:x4}. {0xa000 - end - 1} bytes left for variables.");
        onOutputLine?.Invoke(text);
        return Result([.. program.Diagnostics, .. packaging], text) with
        {
            MemoryBlocks = [new MemoryBlock("Default", BasicProgram.LoadAddress, end, "BASIC program", false)],
        };

        BuildResult Result(IReadOnlyList<Diagnostic> diagnostics, string output)
        {
            var success = !diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error);
            return new BuildResult(success, success ? 0 : 1, output, diagnostics, null, stopwatch.Elapsed);
        }
    }
}
