using System.Text.RegularExpressions;
using KickStudio.Core.AsmInfo;
using KickStudio.Core.Assets;
using KickStudio.Core.Build;
using KickStudio.Core.Projects;
using KickStudio.Core.Sound;

namespace KickStudio.Core.Images;

/// <summary>Finds the .prg files a build wrote that the project's disk image leaves out.</summary>
public static partial class DiskFileCheck
{
    /// <summary>Kick Assembler's line for each program it writes. The path is relative to the output folder.</summary>
    [GeneratedRegex(@"^\s*Writing prg file:\s*(?<path>.+?)\s*$", RegexOptions.Multiline)]
    private static partial Regex WritingLine();

    /// <summary>A warning for each .prg this build wrote that is not in the disk files list. Empty unless the project makes a disk.</summary>
    /// <param name="project">The project that was built.</param>
    /// <param name="output">Kick Assembler's output.</param>
    /// <param name="info">The build's asminfo, which tells the songs that are in memory with the program from those that need the disk.</param>
    public static IReadOnlyList<Diagnostic> Check(KickProject project, string output, AsmInfoFile? info)
    {
        var target = project.Manifest.Target;
        if (target.Format != OutputFormat.D64)
        {
            return [];
        }

        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFullPath(project.ProgramPath) };
        known.UnionWith(target.DiskFiles.Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => project.Resolve(f.Trim())));

        var written = WritingLine().Matches(output).Select(m => Path.GetFullPath(Path.Combine(project.OutputDirectory, m.Groups["path"].Value)));
        return written.Concat(SongPrograms(project, info))
            .Where(path => path.EndsWith(".prg", StringComparison.OrdinalIgnoreCase) && File.Exists(path) && known.Add(path))
            .Select(path =>
            {
                var file = Path.GetRelativePath(project.RootDirectory, path).Replace('\\', '/');
                return new Diagnostic(DiagnosticSeverity.Warning, $"{file} is not in the project's Extra files, so it is not on the disk.", project.ManifestPath, 1, 1, 1, 1)
                {
                    MissingDiskFile = file,
                };
            })
            .ToList();
    }

    /// <summary>The .prg of each song, when the project has several, except songs whose include the program imports.</summary>
    private static IEnumerable<string> SongPrograms(KickProject project, AsmInfoFile? info)
    {
        var songs = AssetPipeline.FindAssets(project, Song.Extension).ToList();
        if (songs.Count < 2)
        {
            return [];
        }

        var imported = (info?.Files.Values ?? Enumerable.Empty<string>())
            .Select(f => Path.GetFileName(f))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return songs.Select(song => AssetPipeline.GeneratedStem(project, song, Song.Extension))
            .Where(stem => !imported.Contains(stem + ".song.asm"))
            .Select(stem => Path.Combine(project.GeneratedDirectory, stem + ".prg"));
    }
}
