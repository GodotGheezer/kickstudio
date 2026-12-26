using System.Text.RegularExpressions;
using KickStudio.Core.Build;
using KickStudio.Core.Projects;

namespace KickStudio.Core.Basic;

/// <summary>How a program gets at the files it includes.</summary>
/// <param name="Read">The text of a file, or null when there is none.</param>
/// <param name="Folders">Where to look for a file after the folder of the file that includes it.</param>
public sealed record KsbFiles(Func<string, string?> Read, IReadOnlyList<string> Folders)
{
    /// <summary>The files on the disk, next to the ones that include them.</summary>
    public static readonly KsbFiles OnDisk = new(ReadFromDisk, []);

    /// <summary>A project's files, also found by their path from the project folder and in its library folders.</summary>
    /// <param name="project">The project.</param>
    /// <param name="replacements">Unsaved editor text: original path to temporary file path.</param>
    public static KsbFiles Of(KickProject project, IReadOnlyDictionary<string, string>? replacements = null) =>
        new(path => ReadFromDisk(replacements?.GetValueOrDefault(path) ?? path), [project.RootDirectory, .. project.Manifest.LibraryDirectories.Select(project.Resolve)]);

    private static string? ReadFromDisk(string path) => File.Exists(path) ? File.ReadAllText(path) : null;
}

/// <summary>
/// The text of a whole program, with the files it includes at the lines that include them. The rest of the converter works
/// with one long text and its line numbers, and this knows which line of which file each one is.
/// </summary>
internal sealed partial class KsbProgramText
{
    private readonly KsbFiles _files;
    private readonly List<Diagnostic> _diagnostics;
    private readonly List<string> _lines = [];
    private readonly List<(string File, int Line)> _places = [];
    private readonly List<string> _paths = [];

    private KsbProgramText(KsbFiles files, List<Diagnostic> diagnostics)
    {
        _files = files;
        _diagnostics = diagnostics;
    }

    /// <summary>All lines, without their line ends.</summary>
    public IReadOnlyList<string> Lines => _lines;

    /// <summary>The files, the program's own first.</summary>
    public IReadOnlyList<string> Paths => _paths;

    [GeneratedRegex(@"^\s*asm\s*('.*)?$", RegexOptions.IgnoreCase)]
    public static partial Regex AsmLine();

    [GeneratedRegex(@"^\s*end\s+asm\s*('.*)?$", RegexOptions.IgnoreCase)]
    public static partial Regex EndAsmLine();

    /// <summary>A line that includes a file. It can have a line number before it and a comment after it.</summary>
    [GeneratedRegex(@"^(?<before>\s*\d*\s*)include\s*""(?<path>[^""]*)""\s*(?:'.*|:?\s*rem\b.*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex IncludeLine();

    /// <param name="text">The program's own file.</param>
    /// <param name="path">Its path.</param>
    /// <param name="files">Gets the included files.</param>
    /// <param name="diagnostics">Gets a message for each file that can't be included, by line of the whole text.</param>
    public static KsbProgramText Read(string text, string path, KsbFiles files, List<Diagnostic> diagnostics)
    {
        var program = new KsbProgramText(files, diagnostics);
        program.Add(text, path);
        return program;
    }

    private void Add(string text, string path)
    {
        _paths.Add(path);
        var inAsm = false;
        foreach (var (index, raw) in text.Split('\n').Index())
        {
            var line = raw.TrimEnd('\r');
            var include = inAsm ? Match.Empty : IncludeLine().Match(line);
            inAsm = inAsm ? !EndAsmLine().IsMatch(line) : AsmLine().IsMatch(line);
            _places.Add((path, index + 1));
            _lines.Add(include.Success ? include.Groups["before"].Value : line);
            if (include.Success)
            {
                Include(include.Groups["path"], path);
            }
        }
    }

    private void Include(Group written, string from)
    {
        var name = written.Value.Trim();
        if (name.Length == 0)
        {
            Error("INCLUDE needs the name of a file, such as INCLUDE \"enemies.ksb\".");
            return;
        }

        if (!Path.GetExtension(name).Equals(".ksb", StringComparison.OrdinalIgnoreCase))
        {
            Error($"INCLUDE is for .ksb files. For Kick Assembler source, write #import \"{name}\" in an ASM block.");
            return;
        }

        try
        {
            foreach (var folder in _files.Folders.Prepend(Path.GetDirectoryName(from) ?? string.Empty))
            {
                var path = Path.GetFullPath(Path.Combine(folder, name.Replace('\\', '/')));

                // Every file is in the program once, so files can include each other, and all include what they need.
                if (_paths.Any(p => SamePath(p, path)))
                {
                    return;
                }

                if (_files.Read(path) is { } text)
                {
                    Add(text, path);
                    return;
                }
            }

            Error($"There is no file {name}. INCLUDE looks in the folder of this file, then in the project folder and its library folders.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Error($"The file {name} can't be read: {ex.Message}");
        }

        void Error(string message) =>
            _diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, message, from, _lines.Count, written.Index, _lines.Count, written.Index + written.Length + 2));
    }

    /// <summary>A line as a message names it: with its file when that isn't the one the message is in.</summary>
    /// <param name="line">The line to name.</param>
    /// <param name="from">The line the message is at.</param>
    public string Describe(int line, int from) =>
        _places[line - 1].File == _places[from - 1].File ? $"line {_places[line - 1].Line}" : $"line {_places[line - 1].Line} of {Path.GetFileName(_places[line - 1].File)}";

    /// <summary>The file a line is in.</summary>
    public string FileOf(int line) => _places[line - 1].File;

    /// <summary>Moves a message from a line of the whole text to the line of its file.</summary>
    public Diagnostic Place(Diagnostic diagnostic)
    {
        if (diagnostic.Line < 1 || diagnostic.Line > _places.Count)
        {
            return diagnostic;
        }

        var (file, line) = _places[diagnostic.Line - 1];
        return diagnostic with { FilePath = file, Line = line, EndLine = line + diagnostic.EndLine - diagnostic.Line };
    }

    /// <summary>The same for the origin of a generated line.</summary>
    public KsbLineSource Place(KsbLineSource source)
    {
        if (source.Line < 1 || source.Line > _places.Count)
        {
            return source;
        }

        var (file, line) = _places[source.Line - 1];
        return source with { Line = line, File = file == _paths[0] ? null : file };
    }

    private static bool SamePath(string a, string b) => string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
}
