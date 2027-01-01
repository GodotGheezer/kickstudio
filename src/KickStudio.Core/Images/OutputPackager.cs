using System.Diagnostics;
using KickStudio.Core.Build;
using KickStudio.Core.Projects;

namespace KickStudio.Core.Images;

/// <summary>Turns the assembled .prg into the project's output format (D64 or CRT) after a full build.</summary>
public static class OutputPackager
{
    /// <summary>How long to keep trying when a file is in use, such as by a virus scanner or a VICE that is still closing.</summary>
    private static readonly TimeSpan DefaultRetryTime = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Writes the disk or cartridge image. Returns problems as diagnostics (empty when it worked or nothing was needed).
    /// Waits up to <paramref name="retryTime"/> (2 seconds by default) for a file that is in use, so don't call it on the UI thread.
    /// </summary>
    public static IReadOnlyList<Diagnostic> Package(KickProject project, TimeSpan? retryTime = null)
    {
        var limit = retryTime ?? DefaultRetryTime;
        var waited = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return PackageOnce(project);
            }
            catch (IOException ex) when (IsInUse(ex))
            {
                if (waited.Elapsed >= limit)
                {
                    return [Problem(project, $"{ex.Message} Close the program that has it open, such as VICE, then build again.")];
                }

                Thread.Sleep(100);
            }
        }
    }

    private static IReadOnlyList<Diagnostic> PackageOnce(KickProject project)
    {
        var target = project.Manifest.Target;
        var format = project.Manifest.GetOutputFormat();
        if (format == OutputFormat.Prg)
        {
            return [];
        }

        try
        {
            var prg = File.ReadAllBytes(project.ProgramPath);
            var name = string.IsNullOrWhiteSpace(project.Manifest.Name) ? project.Manifest.OutputName : project.Manifest.Name;
            if (format == OutputFormat.D64)
            {
                var disk = new D64Image(string.IsNullOrWhiteSpace(target.DiskName) ? name : target.DiskName, target.DiskId);
                disk.AddFile(project.Manifest.OutputName, prg);
                foreach (var part in project.Parts)
                {
                    disk.AddFile(part.DiskName, File.ReadAllBytes(Path.Combine(project.OutputDirectory, part.FileName)));
                }

                foreach (var file in target.DiskFiles.Where(f => !string.IsNullOrWhiteSpace(f)))
                {
                    var path = project.Resolve(file);
                    if (!File.Exists(path))
                    {
                        return [Problem(project, $"Disk file \"{file}\" was not found. Fix the list in Build > Project Options.")];
                    }

                    disk.AddFile(Path.GetFileNameWithoutExtension(path), File.ReadAllBytes(path));
                }

                File.WriteAllBytes(project.DiskImagePath, disk.ToArray());
            }
            else
            {
                var cartName = string.IsNullOrWhiteSpace(target.CartridgeName) ? name : target.CartridgeName;
                var type = project.Manifest.GetCartridgeType();
                var crt = project.IsConverted
                    ? CartridgeImage.FromBinary(type, Basic.KsbCartridge.ToRom(type, prg, [.. project.Parts.Select(p => File.ReadAllBytes(Path.Combine(project.OutputDirectory, p.FileName)))], project.SavesGames, [.. project.Streams.SelectMany(s => File.ReadAllBytes(Path.Combine(project.GeneratedDirectory, s)))]), cartName)
                    : RawImage(project) is { } raw
                    ? CartridgeImage.FromBinary(type, raw, cartName)
                    : CartridgeImage.FromProgram(type, prg, cartName);
                File.WriteAllBytes(project.CartridgePath, crt);
            }

            return [];
        }
        catch (Exception ex) when ((ex is IOException && !IsInUse(ex)) || ex is InvalidDataException or InvalidOperationException or UnauthorizedAccessException)
        {
            return [Problem(project, ex.Message)];
        }
    }

    /// <summary>
    /// A raw ROM image the program wrote this build with <c>.file [name="&lt;output name&gt;.bin", type="bin", segments="..."]</c>,
    /// for banked cartridges bigger than the program's address space. Older .bin files are ignored.
    /// </summary>
    public static byte[]? RawImage(KickProject project)
    {
        var bin = project.CartridgeBinaryPath;
        if (!File.Exists(bin) || !File.Exists(project.ProgramPath))
        {
            return null;
        }

        var fresh = File.GetLastWriteTimeUtc(bin) >= File.GetLastWriteTimeUtc(project.ProgramPath).AddSeconds(-5);
        return fresh ? File.ReadAllBytes(bin) : null;
    }

    private static bool IsInUse(Exception ex) => OperatingSystem.IsWindows()
        ? (ex.HResult & 0xffff) is 32 or 33 or 1224 // Sharing violation, lock violation, mapped into memory by another program.
        : ex.HResult is 11 or 35; // EWOULDBLOCK on Linux and macOS: .NET's own file locks.

    /// <summary>Says first that the image on disk is not from this build, because the old one stays in place.</summary>
    private static Diagnostic Problem(KickProject project, string reason) =>
        new(DiagnosticSeverity.Error, $"{Path.GetFileName(project.RunImagePath)} was not updated. {reason}", project.ManifestPath, 1, 1, 1, 1);
}
