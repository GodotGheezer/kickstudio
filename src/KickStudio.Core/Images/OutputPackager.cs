using KickStudio.Core.Build;
using KickStudio.Core.Projects;

namespace KickStudio.Core.Images;

/// <summary>Turns the assembled .prg into the project's output format (D64 or CRT) after a full build.</summary>
public static class OutputPackager
{
    /// <summary>Writes the disk or cartridge image. Returns problems as diagnostics (empty when it worked or nothing was needed).</summary>
    public static IReadOnlyList<Diagnostic> Package(KickProject project)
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
                var crt = RawImage(project) is { } raw
                    ? CartridgeImage.FromBinary(type, raw, cartName)
                    : CartridgeImage.FromProgram(type, prg, cartName);
                File.WriteAllBytes(project.CartridgePath, crt);
            }

            return [];
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException)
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

    private static Diagnostic Problem(KickProject project, string message) =>
        new(DiagnosticSeverity.Error, message, project.ManifestPath, 1, 1, 1, 1);
}
