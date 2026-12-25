using System.Globalization;
using System.Text.RegularExpressions;

namespace KickStudio.Core.Build;

/// <summary>One memory block from Kick Assembler's -showmem output.</summary>
public sealed record MemoryBlock(string Segment, int Start, int End, string Name, bool IsVirtual)
{
    /// <summary>Bytes used. Kick lists empty blocks with an end one below the start ("$080e-$080d Basic End").</summary>
    public int Size => Math.Max(0, End - Start + 1);

    public bool IsEmpty => Size == 0;

    public string Range => string.Create(CultureInfo.InvariantCulture, $"${Start:x4}-${End:x4}");

    public bool Overlaps(MemoryBlock other) => !IsEmpty && !other.IsEmpty && Start <= other.End && other.Start <= End;
}

/// <summary>An area of the C64 address space that needs care when placing data.</summary>
public sealed record MemoryArea(string Name, int Start, int End, string Note);

public sealed record MemoryWarning(MemoryBlock Block, string Message);

/// <param name="Warnings">Overlaps in shared memory, and blocks in special areas.</param>
/// <param name="Overlapping">The blocks that the overlap warnings are about.</param>
/// <param name="OverlapsBetweenSegments">Overlaps between segments that don't share an output, which overlays have by design.</param>
public sealed record MemoryCheck(IReadOnlyList<MemoryWarning> Warnings, IReadOnlySet<MemoryBlock> Overlapping, int OverlapsBetweenSegments)
{
    public static readonly MemoryCheck Empty = new([], new HashSet<MemoryBlock>(), 0);

    /// <summary>One line about the overlaps between segments, or null when there are none.</summary>
    public string? OverlapSummary => OverlapsBetweenSegments switch
    {
        0 => null,
        1 => "1 overlap between segments (normal for overlays)",
        _ => string.Create(CultureInfo.InvariantCulture, $"{OverlapsBetweenSegments} overlaps between segments (normal for overlays)"),
    };
}

/// <summary>Parses the memory map Kick Assembler prints with -showmem and checks it against the C64 memory layout.</summary>
public static partial class MemoryMap
{
    /// <summary>C64 areas worth flagging. RAM sits under all of them, so these are warnings, not errors.</summary>
    public static readonly MemoryArea[] SpecialAreas =
    [
        new("Zero page and stack", 0x0000, 0x01FF, "used by the CPU and KERNAL"),
        new("Default screen", 0x0400, 0x07FF, "the screen and sprite pointers at power on"),
        new("BASIC ROM", 0xA000, 0xBFFF, "RAM here is hidden while BASIC ROM is banked in"),
        new("I/O and character ROM", 0xD000, 0xDFFF, "VIC-II, SID, colour RAM and CIA registers"),
        new("KERNAL ROM", 0xE000, 0xFFFF, "RAM here is hidden while the KERNAL is banked in"),
    ];

    [GeneratedRegex(@"^\s*(?<virtual>\*)?\$(?<start>[0-9a-fA-F]{1,4})-\$(?<end>[0-9a-fA-F]{1,4})\s*(?<name>.*?)\s*$")]
    private static partial Regex BlockLine();

    [GeneratedRegex(@"^\s*(?<segment>[^\s$*].*?)-segment:\s*$")]
    private static partial Regex SegmentLine();

    public static IReadOnlyList<MemoryBlock> Parse(string output)
    {
        var blocks = new List<MemoryBlock>();
        var segment = "Default";
        var inMap = false;
        foreach (var rawLine in output.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line.Trim().Equals("Memory Map", StringComparison.OrdinalIgnoreCase))
            {
                inMap = true;
                continue;
            }

            if (SegmentLine().Match(line) is { Success: true } seg)
            {
                inMap = true;
                segment = seg.Groups["segment"].Value.Trim();
                continue;
            }

            // The manual's examples show the first block glued to the dashes under the heading.
            var candidate = line.TrimStart('-');
            if (inMap && BlockLine().Match(candidate) is { Success: true } m)
            {
                blocks.Add(new MemoryBlock(
                    segment,
                    int.Parse(m.Groups["start"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                    int.Parse(m.Groups["end"].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                    m.Groups["name"].Value,
                    m.Groups["virtual"].Success));
            }
        }

        return blocks;
    }

    /// <summary>
    /// Checks the blocks against each other and the C64 memory layout. Segments that go to different outputs are loaded at
    /// different times, so an overlap is only a warning within a segment or between segments that share an output.
    /// </summary>
    /// <param name="blocks">The blocks of one build.</param>
    /// <param name="shareOutput">Whether two different segments go into one output. Without it, none do.</param>
    public static MemoryCheck Check(IReadOnlyList<MemoryBlock> blocks, Func<string, string, bool>? shareOutput = null)
    {
        var warnings = new List<MemoryWarning>();
        var overlapping = new HashSet<MemoryBlock>();
        var betweenSegments = 0;
        for (var i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];
            for (var j = i + 1; j < blocks.Count; j++)
            {
                var other = blocks[j];
                if (block.IsVirtual || other.IsVirtual || !block.Overlaps(other))
                {
                    continue;
                }

                var sameSegment = block.Segment == other.Segment;
                if (sameSegment || shareOutput?.Invoke(block.Segment, other.Segment) == true)
                {
                    var name = sameSegment ? other.Name : $"{other.Segment}: {other.Name}";
                    warnings.Add(new MemoryWarning(block, $"overlaps {name} ({other.Range})"));
                    overlapping.Add(block);
                    overlapping.Add(other);
                }
                else
                {
                    betweenSegments++;
                }
            }

            foreach (var area in SpecialAreas)
            {
                if (!block.IsVirtual && !block.IsEmpty && block.Start <= area.End && area.Start <= block.End)
                {
                    warnings.Add(new MemoryWarning(block, $"uses {area.Name}: {area.Note}"));
                }
            }
        }

        return new MemoryCheck(warnings, overlapping, betweenSegments);
    }
}
