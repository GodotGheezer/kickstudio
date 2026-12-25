using System.Diagnostics;
using System.Text;
using KickStudio.Core.AsmInfo;
using KickStudio.Core.Projects;

namespace KickStudio.Core.Build;

/// <summary>Runs Kick Assembler as a child process and maps its asminfo errors to diagnostics.</summary>
public sealed class KickAssemblerRunner : IProjectBuilder
{
    private readonly string _javaPath;
    private readonly string _kickAssJarPath;

    private readonly IReadOnlyList<string> _jvmOptions;
    private readonly KickAssemblerServer? _server;

    /// <param name="javaPath">The java executable.</param>
    /// <param name="kickAssJarPath">KickAss.jar.</param>
    /// <param name="jvmOptions">Options placed before -jar, such as <see cref="Tools.JavaOptions.ForShortRuns"/>.</param>
    /// <param name="server">A warm build server to use when it is alive; otherwise each build starts a JVM.</param>
    public KickAssemblerRunner(string javaPath, string kickAssJarPath, IReadOnlyList<string>? jvmOptions = null, KickAssemblerServer? server = null)
    {
        _javaPath = javaPath;
        _kickAssJarPath = kickAssJarPath;
        _jvmOptions = jvmOptions ?? [];
        _server = server;
    }

    public async Task<BuildResult> BuildAsync(
        KickProject project,
        BuildMode mode = BuildMode.Full,
        IReadOnlyDictionary<string, string>? replacements = null,
        Action<string>? onOutputLine = null,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_kickAssJarPath))
        {
            throw new FileNotFoundException("Kick Assembler jar not found. Set its path in Settings.", _kickAssJarPath);
        }

        var asmInfoPath = mode == BuildMode.Check ? project.CheckAsmInfoPath : project.AsmInfoPath;
        Directory.CreateDirectory(project.OutputDirectory);
        Directory.CreateDirectory(project.GeneratedDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(asmInfoPath)!);
        if (File.Exists(asmInfoPath))
        {
            File.Delete(asmInfoPath);
        }

        var assetProblems = Assets.AssetPipeline.Run(project, replacements);
        var arguments = KickAssemblerCommand.BuildArguments(project, mode, replacements);
        var stopwatch = Stopwatch.StartNew();
        int exitCode;
        string text;
        if (_server is { IsAlive: true })
        {
            try
            {
                (exitCode, text) = await _server.RunAsync(arguments, cancellationToken).ConfigureAwait(false);
                foreach (var line in text.Split('\n'))
                {
                    onOutputLine?.Invoke(line.TrimEnd('\r'));
                }
            }
            catch (IOException)
            {
                (exitCode, text) = await RunProcessAsync(project, arguments, onOutputLine, cancellationToken).ConfigureAwait(false);
            }
        }
        else
        {
            (exitCode, text) = await RunProcessAsync(project, arguments, onOutputLine, cancellationToken).ConfigureAwait(false);
        }

        stopwatch.Stop();
        AsmInfoFile? info = null;
        IReadOnlyList<Diagnostic> diagnostics = [];
        if (File.Exists(asmInfoPath))
        {
            info = AsmInfoParser.Parse(await File.ReadAllTextAsync(asmInfoPath, cancellationToken).ConfigureAwait(false));
            diagnostics = Diagnostic.MapReplacedFiles(Diagnostic.FromAsmInfo(info, project.RootDirectory), replacements);
        }

        diagnostics = [.. assetProblems, .. diagnostics];
        if (exitCode != 0 && !diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
        {
            // Some Kick errors (such as overlapping memory blocks) have no source position, so they are not in the asminfo file.
            diagnostics = [.. diagnostics, new Diagnostic(DiagnosticSeverity.Error, KickErrorMessage(text, exitCode), project.EntryPath, 1, 1, 1, 1)];
        }
        if (mode == BuildMode.Full && exitCode == 0 && !diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
        {
            diagnostics = [.. diagnostics, .. Images.OutputPackager.Package(project), .. Images.DiskFileCheck.Check(project, text, info)];
        }

        var success = exitCode == 0 && !diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error);
        var memory = mode == BuildMode.Full ? MemoryMap.Parse(text) : [];
        var check = memory.Count > 0
            ? MemoryMap.Check(memory, Assets.AssetSegments.Read(project, [], replacements).ShareOutput)
            : MemoryCheck.Empty;
        return new BuildResult(success, exitCode, text, diagnostics, info, stopwatch.Elapsed) { MemoryBlocks = memory, MemoryCheck = check };
    }

    /// <summary>Assembles one stand-alone source file to a .prg (such as a .sid player), with a fresh JVM.</summary>
    public async Task<(bool Success, string Output)> AssembleAsync(string sourcePath, string outputPath, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_kickAssJarPath))
        {
            throw new FileNotFoundException("Kick Assembler jar not found. Set its path in Settings.", _kickAssJarPath);
        }

        var directory = Path.GetDirectoryName(sourcePath)!;
        var (exitCode, text) = await RunProcessAsync(directory, [sourcePath, "-o", outputPath, "-odir", Path.GetDirectoryName(outputPath)!], null, cancellationToken).ConfigureAwait(false);
        return (exitCode == 0 && File.Exists(outputPath), text);
    }

    /// <summary>The "Error: ..." line of Kick's output, or its last line when there is none.</summary>
    public static string KickErrorMessage(string output, int exitCode)
    {
        var lines = output.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        var error = lines.FirstOrDefault(l => l.StartsWith("Error", StringComparison.OrdinalIgnoreCase));
        return error ?? (lines.Count > 0 ? lines[^1] : $"Kick Assembler stopped with exit code {exitCode}.");
    }

    private Task<(int ExitCode, string Output)> RunProcessAsync(
        KickProject project,
        IReadOnlyList<string> arguments,
        Action<string>? onOutputLine,
        CancellationToken cancellationToken) => RunProcessAsync(project.RootDirectory, arguments, onOutputLine, cancellationToken);

    private async Task<(int ExitCode, string Output)> RunProcessAsync(
        string workingDirectory,
        IReadOnlyList<string> arguments,
        Action<string>? onOutputLine,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo(_javaPath)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var option in _jvmOptions)
        {
            startInfo.ArgumentList.Add(option);
        }

        startInfo.ArgumentList.Add("-jar");
        startInfo.ArgumentList.Add(_kickAssJarPath);
        foreach (var arg in arguments)
        {
            startInfo.ArgumentList.Add(arg);
        }

        var output = new StringBuilder();
        using var process = new Process { StartInfo = startInfo };
        void OnLine(string? line)
        {
            if (line is null)
            {
                return;
            }

            lock (output)
            {
                output.AppendLine(line);
            }

            onOutputLine?.Invoke(line);
        }

        process.OutputDataReceived += (_, e) => OnLine(e.Data);
        process.ErrorDataReceived += (_, e) => OnLine(e.Data);
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Already exited.
            }

            throw;
        }

        return (process.ExitCode, output.ToString());
    }
}
