using System.Text.RegularExpressions;
using KickStudio.Core.Projects;

namespace KickStudio.Core.Assets;

/// <summary>
/// Which Kick Assembler segment each generated include is imported in, read from the project's source. Kick has a separate
/// program counter per segment, so an asset only has to keep clear of the bitmaps in its own segment. This follows
/// imports and <c>.segment</c> lines without evaluating anything: where a condition or a script block could change the
/// answer it keeps every possible segment, and an include it finds no import for counts as sharing memory with all others.
/// </summary>
internal sealed partial class AssetSegments
{
    private const string DefaultSegment = "Default";

    private readonly KickProject _project;
    private readonly IReadOnlyList<string> _assetsIncludes;
    private readonly IReadOnlyDictionary<string, string> _replacements;
    private readonly Dictionary<string, HashSet<string>> _segments = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _settled = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _importedOnce = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _open = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string[]> _definitions = new(StringComparer.Ordinal);
    private readonly List<string[]> _outputs = [];
    private HashSet<string> _current = new(StringComparer.Ordinal) { DefaultSegment };

    private AssetSegments(KickProject project, IReadOnlyList<string> assetsIncludes, IReadOnlyDictionary<string, string>? replacements)
    {
        _project = project;
        _assetsIncludes = assetsIncludes;
        _replacements = (replacements ?? new Dictionary<string, string>())
            .ToDictionary(r => Path.GetFullPath(r.Key), r => r.Value, StringComparer.OrdinalIgnoreCase);
    }

    /// <param name="project">The project whose entry file to start from.</param>
    /// <param name="assetsIncludes">The includes that assets.asm imports.</param>
    /// <param name="replacements">Unsaved editor buffers: original path to temporary file path.</param>
    public static AssetSegments Read(KickProject project, IReadOnlyList<string> assetsIncludes, IReadOnlyDictionary<string, string>? replacements)
    {
        var result = new AssetSegments(project, assetsIncludes, replacements);
        try
        {
            result.ReadFile(Path.GetFullPath(project.EntryPath), conditional: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Kick reports the file it can't read. Until then, everything may share memory.
            result._segments.Clear();
        }

        return result;
    }

    /// <summary>
    /// Whether two generated includes can end up in the same memory: in one segment, or in segments that one output
    /// (such as <c>.file [segments="Code,Data"]</c>) puts together.
    /// </summary>
    public bool MayShareMemory(string include, string other)
    {
        if (!_segments.TryGetValue(include, out var a) || !_segments.TryGetValue(other, out var b))
        {
            return true;
        }

        return a.Overlaps(b) || ShareOutput(a, b);
    }

    /// <summary>Whether the source imports a generated include anywhere, also where that depends on a condition.</summary>
    public bool Imports(string include) => _segments.ContainsKey(include);

    /// <summary>Whether one output puts the contents of two segments together.</summary>
    public bool ShareOutput(string segment, string other) => ShareOutput([segment], [other]);

    private bool ShareOutput(HashSet<string> a, HashSet<string> b) =>
        _outputs.Any(output =>
        {
            var together = new HashSet<string>(StringComparer.Ordinal);
            foreach (var segment in output)
            {
                Expand(segment, together);
            }

            return together.Overlaps(a) && together.Overlaps(b);
        });

    /// <summary>Adds a segment and those its <c>.segmentdef [segments="..."]</c> takes in.</summary>
    private void Expand(string segment, HashSet<string> into)
    {
        if (into.Add(segment) && _definitions.TryGetValue(segment, out var members))
        {
            foreach (var member in members)
            {
                Expand(member, into);
            }
        }
    }

    private void ReadFile(string path, bool conditional)
    {
        if (_importedOnce.Contains(path) || !_open.Add(path))
        {
            return;
        }

        var text = File.ReadAllText(_replacements.GetValueOrDefault(path, path));
        var directives = 0;
        var blocks = new Stack<bool>();
        var script = -1; // where a .if, .macro or similar started whose block has not opened yet
        foreach (Match match in TokenRegex().Matches(text))
        {
            var uncertain = conditional || directives > 0 || blocks.Contains(true);
            if (match.Groups["if"].Success)
            {
                directives++;
            }
            else if (match.Groups["endif"].Success)
            {
                directives = Math.Max(0, directives - 1);
            }
            else if (match.Groups["once"].Success)
            {
                if (!uncertain)
                {
                    _importedOnce.Add(path);
                }
            }
            else if (match.Groups["script"].Success)
            {
                script = match.Index;
            }
            else if (match.Groups["open"].Success)
            {
                blocks.Push(script >= 0);
                script = -1;
            }
            else if (match.Groups["close"].Success)
            {
                blocks.TryPop(out _);
            }
            else if (match.Groups["path"].Success)
            {
                Import(path, match.Groups["path"].Value, uncertain || match.Groups["cond"].Success);
            }
            else if (match.Groups["segment"].Success)
            {
                // ".if (x) .segment A" has no block, so the rest of its line depends on the condition too.
                if (script >= 0 && !text.AsSpan(script, match.Index - script).Contains('\n'))
                {
                    uncertain = true;
                }

                script = -1;
                _current = uncertain ? new HashSet<string>(_current, StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal);
                _current.Add(match.Groups["segment"].Value);
            }
            else if (match.Groups["def"].Success)
            {
                if (SegmentsRegex().Match(match.Groups["options"].Value) is { Success: true } list)
                {
                    var name = match.Groups["def"].Value;
                    _definitions[name] = Names(list.Groups["list"].Value);
                    _outputs.Add([name]);
                }
            }
            else if (match.Groups["list"].Success)
            {
                _outputs.Add(Names(match.Groups["list"].Value));
            }
        }

        _open.Remove(path);
    }

    private static string[] Names(string list) => list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private void Import(string source, string written, bool conditional)
    {
        // The search order of Kick Assembler: next to the importing file, the project folder, then the library folders.
        var folders = new List<string> { Path.GetDirectoryName(source) ?? _project.RootDirectory, _project.RootDirectory, _project.GeneratedDirectory };
        folders.AddRange(_project.Manifest.LibraryDirectories.Select(_project.Resolve));
        var generated = Path.GetFullPath(_project.GeneratedDirectory);
        foreach (var folder in folders)
        {
            string candidate;
            try
            {
                candidate = Path.GetFullPath(Path.Combine(folder, written));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return;
            }

            if (string.Equals(Path.GetDirectoryName(candidate), generated, StringComparison.OrdinalIgnoreCase))
            {
                // Not read: this build may not have written it yet, and generated files never switch segments.
                var name = Path.GetFileName(candidate);
                foreach (var include in name.Equals(AssetPipeline.AssetsInclude, StringComparison.OrdinalIgnoreCase) ? _assetsIncludes : [name])
                {
                    Record(include, conditional);
                }

                return;
            }

            if (File.Exists(candidate))
            {
                ReadFile(candidate, conditional);
                return;
            }
        }
    }

    /// <summary>Generated includes are #importonce, so the first import that always happens decides the segment.</summary>
    private void Record(string include, bool conditional)
    {
        if (_settled.Contains(include))
        {
            return;
        }

        if (!_segments.TryGetValue(include, out var segments))
        {
            _segments[include] = segments = new HashSet<string>(StringComparer.Ordinal);
        }

        segments.UnionWith(_current);
        if (!conditional)
        {
            _settled.Add(include);
        }
    }

    // Comments, strings and characters come first or match as a whole, so that nothing inside them counts.
    [GeneratedRegex("""
        //[^\r\n]* | /\*[\s\S]*?\*/ | '[^\r\n]'
        | (?<once>\#importonce\b)
        | \#import(?<cond>if\b[^"\r\n]*)?\s*"(?<path>[^"\r\n]+)"
        | \.import\s+source\s*"(?<path>[^"\r\n]+)"
        | (?<if>\#if\b) | (?<endif>\#endif\b)
        | \.segmentdef\s+(?<def>\w+)(?<options>\s*\[(?:[^\]"]|"[^"\r\n]*")*\])?
        | \.segment\s+(?<segment>\w+)
        | \bsegments\s*=\s*"(?<list>[^"\r\n]*)"
        | (?<script>\.(?:macro|function|pseudocommand|define|if|for|while)\b | \belse\b)
        | "[^"\r\n]*"
        | (?<open>\{) | (?<close>\})
        """, RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant)]
    private static partial Regex TokenRegex();

    [GeneratedRegex("""\bsegments\s*=\s*"(?<list>[^"\r\n]*)" """, RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant)]
    private static partial Regex SegmentsRegex();
}
