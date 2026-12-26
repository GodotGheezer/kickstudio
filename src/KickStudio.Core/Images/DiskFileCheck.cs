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
        if (project.Manifest.GetOutputFormat() != OutputFormat.D64)
        {
            return [];
        }

        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFullPath(project.ProgramPath) };
        known.UnionWith(project.Manifest.Target.DiskFiles.Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => project.Resolve(f.Trim())));
        known.UnionWith(project.Parts.Select(p => Path.GetFullPath(Path.Combine(project.OutputDirectory, p.FileName))));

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

    /// <summary>
    /// The .prg of each song, when the project has several, except songs the program takes in itself: through the song's
    /// include, which imports its .prg, or by naming the .prg in .import, LoadBinary, a segment's prgFiles or a .disk.
    /// </summary>
    private static IEnumerable<string> SongPrograms(KickProject project, AsmInfoFile? info)
    {
        var songs = AssetPipeline.FindAssets(project, Song.Extension).ToList();

        // A converted BASIC program has the songs it uses in it or in its parts.
        if (songs.Count < 2 || project.IsConverted)
        {
            return [];
        }

        var used = ProgramsNamedInSource(project, info);
        return songs.Select(song => AssetPipeline.GeneratedStem(project, song, Song.Extension) + ".prg")
            .Where(name => !used.Contains(name))
            .Select(name => Path.Combine(project.GeneratedDirectory, name));
    }

    /// <summary>A comment, or a string. Comments come first so that a commented-out import doesn't count.</summary>
    [GeneratedRegex(@"//[^\r\n]*|/\*.*?\*/|""(?<text>[^""\r\n]*)""", RegexOptions.Singleline)]
    private static partial Regex CommentOrString();

    /// <summary>File names of the .prg files in strings in the source files this build read.</summary>
    private static HashSet<string> ProgramsNamedInSource(KickProject project, AsmInfoFile? info)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in info?.Files.Values.Where(f => !f.StartsWith("KickAss.jar:", StringComparison.OrdinalIgnoreCase)) ?? [])
        {
            string source;
            try
            {
                source = File.ReadAllText(project.Resolve(file));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            // A string can list several files: prgFiles="title.prg, boss.prg".
            names.UnionWith(CommentOrString().Matches(source)
                .SelectMany(m => m.Groups["text"].Value.Split(','))
                .Select(f => f[(f.LastIndexOfAny(['/', '\\']) + 1)..].Trim())
                .Where(f => f.EndsWith(".prg", StringComparison.OrdinalIgnoreCase)));
        }

        return names;
    }
}
