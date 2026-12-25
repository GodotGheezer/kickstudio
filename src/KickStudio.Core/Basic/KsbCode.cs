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
            _lines.Add(new Line("        " + instruction, SourceLine, 3));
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
            _lines.Add(new Line(line, 0, UnknownSize));
        }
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
    }
}

/// <summary>Where a generated line came from.</summary>
/// <param name="Line">The line in the .ksb file, or 0 when it belongs to none.</param>
/// <param name="IsAssembly">True for a line of an ASM block, which is the same text at the same columns.</param>
public readonly record struct KsbLineSource(int Line, bool IsAssembly);

/// <param name="Text">Kick Assembler source.</param>
/// <param name="Lines">The origin of each line of <paramref name="Text"/>.</param>
public sealed record KsbOutput(string Text, IReadOnlyList<KsbLineSource> Lines);
