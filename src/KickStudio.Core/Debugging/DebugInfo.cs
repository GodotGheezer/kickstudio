using System.Globalization;
using System.Xml.Linq;

namespace KickStudio.Core.Debugging;

/// <summary>A source location: a full file path (or a "KickAss.jar:" path) and a 1-based line.</summary>
public sealed record SourceLocation(string File, int Line);

/// <summary>A run of bytes produced by one source line.</summary>
public sealed record LineMapping(ushort Start, ushort End, string Block, SourceLocation Location);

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
            var f = row.Split(',');
            if (f.Length >= 5)
            {
                labels.Add(new DebugLabel(ParseAddress(f[1]), f[2],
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

    /// <summary>Finds the source line that produced the byte at <paramref name="address"/>.</summary>
    public SourceLocation? FindLocation(ushort address)
    {
        LineMapping? best = null;
        foreach (var line in _byAddress)
        {
            if (line.Start > address)
            {
                break;
            }

            if (address <= line.End && (best is null || line.End - line.Start < best.End - best.Start))
            {
                best = line;
            }
        }

        return best?.Location;
    }

    /// <summary>Finds the start address of every piece of code a source line produced.</summary>
    public IReadOnlyList<ushort> FindAddresses(string file, int line)
    {
        var normalized = NormalizePath(file);
        return Lines.Where(l => l.Location.Line == line && PathComparer.Equals(l.Location.File, normalized))
            .Select(l => l.Start).Distinct().ToList();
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
