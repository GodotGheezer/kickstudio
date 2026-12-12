using System.Diagnostics;
using System.Text;
using KickStudio.Core.AsmInfo;
using KickStudio.Core.Projects;

namespace KickStudio.Core.Build;

/// <summary>Runs Kick Assembler as a child process and maps its asminfo errors to diagnostics.</summary>
public sealed class KickAssemblerRunner
{
    private readonly string _javaPath;
    private readonly string _kickAssJarPath;

    public KickAssemblerRunner(string javaPath, string kickAssJarPath)
    {
        _javaPath = javaPath;
        _kickAssJarPath = kickAssJarPath;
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

        var startInfo = new ProcessStartInfo(_javaPath)
        {
            WorkingDirectory = project.RootDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        startInfo.ArgumentList.Add("-jar");
        startInfo.ArgumentList.Add(_kickAssJarPath);
        foreach (var arg in KickAssemblerCommand.BuildArguments(project, mode, replacements))
        {
            startInfo.ArgumentList.Add(arg);
        }

        var output = new StringBuilder();
        var stopwatch = Stopwatch.StartNew();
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

        stopwatch.Stop();
        AsmInfoFile? info = null;
        IReadOnlyList<Diagnostic> diagnostics = [];
        if (File.Exists(asmInfoPath))
        {
            info = AsmInfoParser.Parse(await File.ReadAllTextAsync(asmInfoPath, cancellationToken).ConfigureAwait(false));
            diagnostics = Diagnostic.MapReplacedFiles(Diagnostic.FromAsmInfo(info, project.RootDirectory), replacements);
        }

        var success = process.ExitCode == 0 && !diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error);
        return new BuildResult(success, process.ExitCode, output.ToString(), diagnostics, info, stopwatch.Elapsed);
    }
}
