using System.Globalization;

namespace KickStudio.Core.Basic;

/// <summary>
/// The Kick Assembler lines of a converted program, each with the .ksb line it came from. Branches to labels are kept open
/// until the end, when the distances are known: a near one becomes a plain branch, a far one a branch around a JMP.
/// </summary>
internal sealed class KsbCode
{
    private const int UnknownSize = 100_000;

    private static readonly Dictionary<string, string> Opposites = new(StringComparer.Ordinal)
    {
        ["beq"] = "bne",
        ["bne"] = "beq",
        ["bcc"] = "bcs",
        ["bcs"] = "bcc",
        ["bmi"] = "bpl",
        ["bpl"] = "bmi",
    };

    private readonly List<Line> _lines = [];

    /// <summary>The .ksb line that code added now belongs to, or 0 for none.</summary>
    public int SourceLine { get; set; }

    /// <summary>Adds one instruction or a few in a row.</summary>
    public void Add(params ReadOnlySpan<string> instructions)
    {
        foreach (var instruction in instructions)
        {
            _lines.Add(new Line("        " + instruction, SourceLine, SizeOf(instruction)));
        }
    }

    public void Label(string name) => _lines.Add(new Line(name + ":", SourceLine, 0) { Label = name });

    /// <summary>Jumps to a label when a condition holds, however far away it is.</summary>
    /// <param name="instruction">A branch instruction, such as "bne".</param>
    /// <param name="label">Where to go.</param>
    public void Branch(string instruction, string label) => _lines.Add(new Line(instruction, SourceLine, 5) { BranchTo = label });

    /// <summary>A line that makes no code, such as a comment.</summary>
    public void Text(string text) => _lines.Add(new Line(text, 0, 0));

    /// <summary>A line of the user's own assembly code.</summary>
    public void PassThrough(string text, int sourceLine) => _lines.Add(new Line(text, sourceLine, UnknownSize) { IsPassedThrough = true });

    /// <summary>Text that already is Kick Assembler source, such as a routine of the runtime.</summary>
    public void Source(string text)
    {
        foreach (var line in text.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n'))
        {
            _lines.Add(new Line(line, 0, SizeOf(line)));
        }
    }

    /// <summary>Notes that what follows is somewhere else in memory, too far away for a branch.</summary>
    public void Gap() => _lines.Add(new Line(string.Empty, 0, UnknownSize) { IsGap = true });

    /// <summary>Where the next line goes, for <see cref="Cut"/>.</summary>
    public int Position => _lines.Count;

    /// <summary>The lines between two positions, and whether each is from an ASM block.</summary>
    public IEnumerable<(string Text, bool IsPassedThrough)> Between(int from, int to) => _lines[from..to].Select(l => (l.Text, l.IsPassedThrough));

    /// <summary>Takes out everything from a position on.</summary>
    public KsbCode Cut(int position)
    {
        var piece = new KsbCode();
        piece._lines.AddRange(_lines[position..]);
        _lines.RemoveRange(position, _lines.Count - position);
        return piece;
    }

    /// <summary>Adds everything another piece has.</summary>
    public void Append(KsbCode other) => _lines.AddRange(other._lines);

    /// <summary>
    /// About how many bytes this takes in memory. It is exact or a little high for generated code, but the size of macros
    /// and imports in ASM blocks isn't known here.
    /// </summary>
    public int EstimatedSize => _lines.Sum(l => l.IsPassedThrough ? SizeOf(l.Text) : l.IsGap ? 0 : l.Size);

    /// <summary>True when it has lines from an ASM block.</summary>
    public bool HasPassedThrough => _lines.Any(l => l.IsPassedThrough);

    private static readonly HashSet<string> ZeroPageNames = new(StringComparer.Ordinal)
    {
        "tmp0", "tmp1", "tmp2", "tmp3", "tmp4", "tmp5", "rt_a", "rt_b", "rt_r", "rt_ptr", "rt_t", "rt_sign", "rt_data", "rt_stack", "CPU_PORT",
        "rt_heap", "rt_from", "FAC_EXPONENT", "FAC_DIGITS", "FAC_SIGN", "FAC_ROUNDING", "ARG_EXPONENT", "ARG_DIGITS", "ARG_SIGN", "SIGNS",
    };

    /// <summary>The size of some lines of assembly source, never too low for the kind of lines the converter and the asset exports make.</summary>
    public static int SizeOf(string source)
    {
        var size = 0;
        foreach (var raw in source.Split('\n'))
        {
            var comment = raw.IndexOf("//", StringComparison.Ordinal);
            var text = (comment < 0 ? raw : raw[..comment]).Trim();
            var colon = text.IndexOf(':', StringComparison.Ordinal);
            if (colon >= 0 && !text[..colon].Contains(' ', StringComparison.Ordinal))
            {
                text = text[(colon + 1)..].Trim();
            }

            var space = text.IndexOf(' ', StringComparison.Ordinal);
            var (word, operand) = space < 0 ? (text, string.Empty) : (text[..space], text[(space + 1)..].Trim());
            size += word switch
            {
                "" => 0,
                ".byte" => operand.Count(c => c == ',') + 1,
                ".word" => 2 * (operand.Count(c => c == ',') + 1),
                ".fill" => int.TryParse(operand.Split(',')[0], NumberStyles.None, CultureInfo.InvariantCulture, out var count) ? count : 0,
                _ when !char.IsAsciiLetter(word[0]) => 0,
                _ when operand.Length == 0 => 1,
                "bcc" or "bcs" or "beq" or "bne" or "bmi" or "bpl" or "bvc" or "bvs" => 2,
                "jmp" or "jsr" => 3,
                _ when operand[0] is '#' or '(' => 2,
                _ when ZeroPageNames.Contains(operand.Split(' ', ',')[0]) && !operand.EndsWith('y') => 2,
                _ => 3,
            };
        }

        return size;
    }

    public KsbOutput ToOutput()
    {
        var positions = new Dictionary<string, long>(StringComparer.Ordinal);
        long position = 0;
        foreach (var line in _lines)
        {
            if (line.Label is not null)
            {
                positions[line.Label] = position;
            }

            position += line.Size;
        }

        var text = new List<string>();
        var sources = new List<KsbLineSource>();
        position = 0;
        foreach (var line in _lines)
        {
            position += line.Size;
            if (line.BranchTo is null)
            {
                Write(line.Text, line);
            }
            else if (positions.TryGetValue(line.BranchTo, out var target) && Math.Abs(target - position) < 120)
            {
                Write($"        {line.Text} {line.BranchTo}", line);
            }
            else
            {
                Write($"        {Opposites[line.Text]} !+", line);
                Write($"        jmp {line.BranchTo}", line);
                Write("!:", line);
            }
        }

        return new KsbOutput(string.Join('\n', text) + "\n", sources);

        void Write(string s, Line line)
        {
            text.Add(s);
            sources.Add(new KsbLineSource(line.SourceLine, line.IsPassedThrough));
        }
    }

    public static string Byte(int value) => string.Create(CultureInfo.InvariantCulture, $"#{value & 0xff}");

    private sealed record Line(string Text, int SourceLine, int Size)
    {
        public string? Label { get; init; }

        public string? BranchTo { get; init; }

        public bool IsPassedThrough { get; init; }

        public bool IsGap { get; init; }
    }
}

/// <summary>Where a generated line came from.</summary>
/// <param name="Line">The line in the .ksb file, or 0 when it belongs to none.</param>
/// <param name="IsAssembly">True for a line of an ASM block, which is the same text at the same columns.</param>
public readonly record struct KsbLineSource(int Line, bool IsAssembly)
{
    /// <summary>The included file it is in, or null for the program's own file.</summary>
    public string? File { get; init; }
}

/// <param name="Text">Kick Assembler source.</param>
/// <param name="Lines">The origin of each line of <paramref name="Text"/>.</param>
public sealed record KsbOutput(string Text, IReadOnlyList<KsbLineSource> Lines)
{
    /// <summary>The files the program loads its parts from, which Kick Assembler writes.</summary>
    public IReadOnlyList<KsbPartFile> Parts { get; init; } = [];

    /// <summary>The files in the build's gen folder with the sprites that stay in the cartridge, in the order of their numbers.</summary>
    public IReadOnlyList<string> Streams { get; init; } = [];

    /// <summary>The program's file and the ones it includes.</summary>
    public IReadOnlyList<string> Files { get; init; } = [];

    /// <summary>True when the last banks of the cartridge have to stay free, because the program saves games there.</summary>
    public bool SavesGames { get; init; }

    /// <summary>The names of the parts, in the order of their numbers, which begin at 1.</summary>
    public IReadOnlyList<string> PartNames { get; init; } = [];
}
