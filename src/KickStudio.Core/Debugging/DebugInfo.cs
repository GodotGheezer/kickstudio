using System.Globalization;
using System.Xml.Linq;

namespace KickStudio.Core.Debugging;

/// <summary>A source location: a full file path (or a "KickAss.jar:" path) and a 1-based line.</summary>
public sealed record SourceLocation(string File, int Line);

/// <summary>A run of bytes produced by one source line.</summary>
public sealed record LineMapping(ushort Start, ushort End, string Block, SourceLocation Location)
{
    /// <summary>The number of the overlay the code is in, or 0 when it is always in memory.</summary>
    public int Overlay { get; init; }
}

/// <summary>Pieces of a program that take turns at the same addresses.</summary>
/// <param name="Address">Where the program keeps the number of the one that is in memory.</param>
/// <param name="Blocks">The number of each one, by the name of its memory block.</param>
public sealed record OverlayInfo(ushort Address, IReadOnlyDictionary<string, int> Blocks);

public sealed record DebugLabel(ushort Address, string Name, SourceLocation Location);

/// <summary>A <c>.break</c> or <c>.watch</c> directive from the source.</summary>
public sealed record SourceCheckpoint(ushort Start, ushort End, string Argument);

/// <summary>The contents of a Kick Assembler <c>-debugdump</c> (.dbg) file.</summary>
public sealed class DebugInfo
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private readonly List<LineMapping> _byAddress;

    private DebugInfo(List<LineMapping> lines, List<DebugLabel> labels, List<SourceCheckpoint> breakpoints, List<SourceCheckpoint> watchpoints)
    {
        Lines = lines;
        Labels = labels;
        Breakpoints = breakpoints;
        Watchpoints = watchpoints;
        _byAddress = lines.OrderBy(l => l.Start).ThenBy(l => l.End).ToList();
    }

    public IReadOnlyList<LineMapping> Lines { get; }

    public IReadOnlyList<DebugLabel> Labels { get; }

    public IReadOnlyList<SourceCheckpoint> Breakpoints { get; }

    public IReadOnlyList<SourceCheckpoint> Watchpoints { get; }

    public static DebugInfo Load(string path) => Parse(File.ReadAllText(path));

    public static DebugInfo Parse(string xml)
    {
        var root = XDocument.Parse(xml).Root ?? throw new InvalidDataException("Empty debug dump.");
        var sources = new Dictionary<int, string>();
        foreach (var row in Rows(root.Element("Sources")))
        {
            var comma = row.IndexOf(',');
            if (comma > 0 && int.TryParse(row[..comma], NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
            {
                sources[index] = NormalizePath(row[(comma + 1)..]);
            }
        }

        string SourceOf(string index) =>
            sources.TryGetValue(int.Parse(index, CultureInfo.InvariantCulture), out var file) ? file : "?";

        var lines = new List<LineMapping>();
        foreach (var segment in root.Elements("Segment"))
        {
            foreach (var block in segment.Elements("Block"))
            {
                var blockName = (string?)block.Attribute("name") ?? "";
                foreach (var row in Rows(block))
                {
                    // START,END,FILE_IDX,LINE1,COL1,LINE2,COL2
                    var f = row.Split(',');
                    if (f.Length >= 4)
                    {
                        lines.Add(new LineMapping(ParseAddress(f[0]), ParseAddress(f[1]), blockName,
                            new SourceLocation(SourceOf(f[2]), int.Parse(f[3], CultureInfo.InvariantCulture))));
                    }
                }
            }
        }

        var labels = new List<DebugLabel>();
        foreach (var row in Rows(root.Element("Labels")))
        {
            // SEGMENT,ADDRESS,NAME,START,END,FILE_IDX,LINE1,COL1,LINE2,COL2 (START/END are really FILE_IDX,LINE1 in 5.x)
            // A label can hold any number (such as .label SPEED = -2, written as $fffffffe); only addresses are kept.
            var f = row.Split(',');
            if (f.Length >= 5 && TryParseAddress(f[1], out var address))
            {
                labels.Add(new DebugLabel(address, f[2],
                    new SourceLocation(SourceOf(f[3]), int.Parse(f[4], CultureInfo.InvariantCulture))));
            }
        }

        var breakpoints = new List<SourceCheckpoint>();
        foreach (var row in Rows(root.Element("Breakpoints")))
        {
            // SEGMENT,ADDRESS,ARGUMENT
            var f = row.Split(',', 3);
            if (f.Length >= 2)
            {
                var address = ParseAddress(f[1]);
                breakpoints.Add(new SourceCheckpoint(address, address, f.Length > 2 ? f[2].Trim() : ""));
            }
        }

        var watchpoints = new List<SourceCheckpoint>();
        foreach (var row in Rows(root.Element("Watchpoints")))
        {
            // SEGMENT,ADDRESS1,ADDRESS2,ARGUMENT
            var f = row.Split(',', 4);
            if (f.Length >= 2)
            {
                var start = ParseAddress(f[1]);
                var end = f.Length > 2 && f[2].Trim().Length > 0 ? ParseAddress(f[2]) : start;
                watchpoints.Add(new SourceCheckpoint(start, end, f.Length > 3 ? f[3].Trim() : ""));
            }
        }

        return new DebugInfo(lines, labels, breakpoints, watchpoints);
    }

    /// <summary>
    /// True when the lines are those of a language that Kick Assembler source was generated from. One line can then be many
    /// instructions, and stepping goes by line.
    /// </summary>
    public bool StepsByLine { get; private init; }

    /// <summary>The overlays of a program that says which one is in memory, or null.</summary>
    public OverlayInfo? Overlays { get; private init; }

    /// <summary>The same information, with the overlays the code is in.</summary>
    public DebugInfo WithOverlays(OverlayInfo overlays) =>
        new([.. Lines.Select(l => l with { Overlay = overlays.Blocks.GetValueOrDefault(l.Block) })], [.. Labels], [.. Breakpoints], [.. Watchpoints]) { StepsByLine = StepsByLine, Overlays = overlays };

    /// <summary>
    /// The same information for a program that was generated from other files, by line of those files. Instructions in a row
    /// that belong to one line become one piece. Generated code that belongs to no line is left out.
    /// </summary>
    /// <param name="generated">The generated Kick Assembler file.</param>
    /// <param name="sourceLines">For each generated line, the line it was made from, or null.</param>
    public DebugInfo WithSourceLines(string generated, IReadOnlyList<SourceLocation?> sourceLines)
    {
        var paths = sourceLines.OfType<SourceLocation>().Select(l => l.File).Distinct().ToDictionary(f => f, NormalizePath);
        var lines = new List<LineMapping>();
        foreach (var line in _byAddress.OrderBy(l => l.Overlay))
        {
            if (Move(line.Location) is not { } location)
            {
                continue;
            }

            if (lines.Count > 0 && lines[^1] is var last && last.Location == location && last.End + 1 == line.Start && last.Overlay == line.Overlay)
            {
                lines[^1] = last with { End = line.End };
            }
            else
            {
                lines.Add(line with { Location = location });
            }
        }

        return new DebugInfo(lines, [.. Labels.Select(l => l with { Location = Move(l.Location) ?? l.Location })], [.. Breakpoints], [.. Watchpoints]) { StepsByLine = true, Overlays = Overlays };

        SourceLocation? Move(SourceLocation location) =>
            !SamePath(location.File, generated) ? location
            : location.Line >= 1 && location.Line <= sourceLines.Count && sourceLines[location.Line - 1] is { } source ? source with { File = paths[source.File] }
            : null;
    }

    /// <summary>The code of every line except the one at an address, as few ranges as possible.</summary>
    /// <param name="address">An address in the line.</param>
    /// <param name="overlay">The number of the overlay that is in memory.</param>
    public IReadOnlyList<(ushort Start, ushort End, int Overlay)> CodeOutsideLine(ushort address, int overlay = 0)
    {
        var current = _byAddress.FirstOrDefault(l => l.Start <= address && address <= l.End && (l.Overlay == 0 || l.Overlay == overlay));
        var ranges = new List<(ushort Start, ushort End, int Overlay)>();
        foreach (var line in _byAddress.OrderBy(l => l.Overlay))
        {
            if (line == current || line.Location.File.StartsWith("KickAss.jar:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (ranges.Count > 0 && ranges[^1].Overlay == line.Overlay && ranges[^1].End + 1 >= line.Start)
            {
                ranges[^1] = (ranges[^1].Start, Math.Max(ranges[^1].End, line.End), line.Overlay);
            }
            else
            {
                ranges.Add((line.Start, line.End, line.Overlay));
            }
        }

        return ranges;
    }

    /// <summary>Finds the source line that produced the byte at <paramref name="address"/>.</summary>
    /// <param name="address">The address.</param>
    /// <param name="overlay">The number of the overlay that is in memory.</param>
    public SourceLocation? FindLocation(ushort address, int overlay = 0)
    {
        LineMapping? best = null;
        foreach (var line in _byAddress)
        {
            if (line.Start > address)
            {
                break;
            }

            if (address <= line.End && (line.Overlay == 0 || line.Overlay == overlay) && (best is null || line.End - line.Start < best.End - best.Start))
            {
                best = line;
            }
        }

        return best?.Location;
    }

    /// <summary>
    /// Finds the start address of every piece of code a source line produced. A line that calls a macro or
    /// pseudocommand has no code of its own in the dump, because Kick Assembler credits the bytes to the macro's
    /// own lines; given the file's text, this returns where that call's expansion starts instead.
    /// </summary>
    public IReadOnlyList<ushort> FindAddresses(string file, int line, IReadOnlyList<string>? sourceLines = null)
    {
        var normalized = NormalizePath(file);
        var direct = Lines.Where(l => l.Location.Line == line && PathComparer.Equals(l.Location.File, normalized))
            .Select(l => l.Start).Distinct().ToList();
        if (direct.Count > 0 || sourceLines is null || StepsByLine)
        {
            return direct;
        }

        return FindExpansionStart(normalized, line, sourceLines) is { } start ? [start] : [];
    }

    /// <summary>
    /// Walks the code that follows the nearest earlier line of the same file that produced code of its own. Every
    /// call between that line and <paramref name="line"/> takes up the bytes that come from elsewhere (the macro's
    /// lines), so the call on <paramref name="line"/> starts where the earlier calls' bytes end. A label on the way
    /// pins the address.
    /// </summary>
    private ushort? FindExpansionStart(string file, int line, IReadOnlyList<string> sourceLines)
    {
        if (line < 1 || line > sourceLines.Count || !LooksLikeCall(sourceLines[line - 1]))
        {
            return null;
        }

        bool InFile(LineMapping m) => PathComparer.Equals(m.Location.File, file);

        var before = Lines.Where(l => InFile(l) && l.Location.Line < line).ToList();
        var previousLine = before.Count == 0 ? 0 : before.Max(l => l.Location.Line);
        var labels = Labels.Where(l => PathComparer.Equals(l.Location.File, file) && l.Location.Line > previousLine && l.Location.Line <= line)
            .ToLookup(l => l.Location.Line);

        // The previous line may have produced code more than once (in a loop, say); try each run.
        IEnumerable<int> starts = previousLine > 0
            ? before.Where(l => l.Location.Line == previousLine).Select(l => l.End + 1).Distinct().Order().ToList()
            : [-1];
        foreach (var first in starts)
        {
            var address = first;
            for (var k = previousLine + 1; k <= line; k++)
            {
                if (labels[k].LastOrDefault() is { } label)
                {
                    address = label.Address;
                }

                var isCall = k == line || (k <= sourceLines.Count && LooksLikeCall(sourceLines[k - 1]));
                if (!isCall)
                {
                    continue;
                }

                if (address < 0 || address > ushort.MaxValue)
                {
                    break;
                }

                var head = _byAddress.FirstOrDefault(m => m.Start == address);
                var fromElsewhere = head is not null && !(InFile(head) && head.Location.Line > previousLine);
                if (k == line)
                {
                    if (fromElsewhere)
                    {
                        return (ushort)address;
                    }

                    break;
                }

                // Skip this earlier call's bytes. A run that starts on the same line as this call's first one
                // is the next call of the same macro.
                SourceLocation? firstLine = null;
                while (_byAddress.FirstOrDefault(m => m.Start == address) is { } m && !(InFile(m) && m.Location.Line > previousLine)
                    && (firstLine is null || m.Location != firstLine))
                {
                    firstLine ??= m.Location;
                    address = m.End + 1;
                }
            }
        }

        return null;
    }

    private static readonly string[] NoCodeDirectives =
    [
        ".const", ".var", ".label", ".macro", ".function", ".pseudocommand", ".namespace", ".filenamespace",
        ".encoding", ".eval", ".define", ".struct", ".enum", ".return", ".print", ".error", ".assert", ".break", ".watch",
    ];

    /// <summary>
    /// True when a source line holds something other than a comment, labels or a directive that makes no code:
    /// in practice a macro or pseudocommand call, since a line of plain code would have its own bytes in the dump.
    /// </summary>
    public static bool LooksLikeCall(string text)
    {
        var comment = text.IndexOf("//", StringComparison.Ordinal);
        if (comment >= 0)
        {
            text = text[..comment];
        }

        text = text.Trim();
        while (true)
        {
            // Leading labels such as "start:" or "!loop:" (but not a ":macro()" call).
            var colon = text.IndexOf(':');
            if (colon > 0 && text[..colon].All(c => char.IsLetterOrDigit(c) || c is '_' or '!' or '.'))
            {
                text = text[(colon + 1)..].TrimStart();
                continue;
            }

            break;
        }

        if (text.StartsWith(':'))
        {
            text = text[1..];
        }

        return text.Length > 0
            && (char.IsLetter(text[0]) || text[0] == '_')
            && !text.StartsWith('}')
            && !NoCodeDirectives.Any(d => text.StartsWith(d, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The number of the overlay with the code of a source line at an address, or 0.</summary>
    public int OverlayOf(string file, int line, ushort address)
    {
        var normalized = NormalizePath(file);
        return Lines.FirstOrDefault(l => l.Start == address && l.Location.Line == line && PathComparer.Equals(l.Location.File, normalized))?.Overlay ?? 0;
    }

    /// <summary>The nearest line at or after <paramref name="line"/> (within a few lines) that produced code.</summary>
    public int? FindCodeLine(string file, int line, int maxDistance = 20)
    {
        var normalized = NormalizePath(file);
        var candidates = Lines.Where(l => PathComparer.Equals(l.Location.File, normalized) && l.Location.Line >= line && l.Location.Line <= line + maxDistance)
            .Select(l => l.Location.Line).ToList();
        return candidates.Count == 0 ? null : candidates.Min();
    }

    public string? FindLabel(ushort address) => Labels.FirstOrDefault(l => l.Address == address)?.Name;

    public static bool SamePath(string a, string b) => PathComparer.Equals(NormalizePath(a), NormalizePath(b));

    private static string NormalizePath(string path)
    {
        path = path.Trim();
        if (path.StartsWith("KickAss.jar:", StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception)
        {
            return path;
        }
    }

    private static IEnumerable<string> Rows(XElement? element)
    {
        if (element is null)
        {
            yield break;
        }

        foreach (var raw in element.Nodes().OfType<XText>().SelectMany(t => t.Value.Split('\n')))
        {
            var row = raw.Trim();
            if (row.Length > 0)
            {
                yield return row;
            }
        }
    }

    private static bool TryParseAddress(string text, out ushort address)
    {
        text = text.Trim();
        return text.StartsWith('$')
            ? ushort.TryParse(text.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out address)
            : ushort.TryParse(text, CultureInfo.InvariantCulture, out address);
    }

    private static ushort ParseAddress(string text)
    {
        text = text.Trim();
        return text.StartsWith('$')
            ? ushort.Parse(text.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture)
            : ushort.Parse(text, CultureInfo.InvariantCulture);
    }
}

/// <summary>Helpers for VICE label files.</summary>
public static class ViceSymbols
{
    /// <summary>Copies only the label lines (<c>al ...</c>) of a -vicesymbols file, dropping break and watch commands.</summary>
    public static void WriteLabelsOnly(string symbolsPath, string labelsPath)
    {
        var lines = File.Exists(symbolsPath)
            ? File.ReadLines(symbolsPath).Where(l => l.StartsWith("al ", StringComparison.Ordinal))
            : [];
        File.WriteAllLines(labelsPath, lines);
    }
}
