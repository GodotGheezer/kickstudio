using System.Globalization;
using KickStudio.Core.Build;

namespace KickStudio.Core.Basic;

/// <summary>
/// A Commodore BASIC V2 listing turned into the tokenized program the C64 runs. It reads the text the way the C64's own
/// editor does, so FORI=0TO7 works, and only the first two letters of a variable's name count.
/// </summary>
public sealed class BasicProgram
{
    public const int LoadAddress = 0x0801;

    public const int MaxLineNumber = 63999;

    /// <summary>Longest line in bytes. BASIC finds the end of a line with an 8-bit index.</summary>
    private const int MaxLineBytes = 250;

    /// <summary>BASIC's memory ends at $9fff.</summary>
    private const int MaxProgramBytes = 0xa000 - LoadAddress;

    /// <summary>One byte of a line, with the column (0-based) it came from.</summary>
    private readonly record struct Piece(byte Value, int Column, bool Quoted = false);

    private sealed record Line(int Number, int SourceLine, string Text, List<Piece> Pieces);

    private readonly string? _path;
    private readonly List<Diagnostic> _diagnostics = [];
    private readonly List<Line> _lines = [];
    private readonly Dictionary<string, string> _variables = [];
    private bool _lowerCase;

    private BasicProgram(string? path) => _path = path;

    public IReadOnlyList<Diagnostic> Diagnostics => _diagnostics;

    /// <summary>The program with its two-byte load address, ready to be a .prg. Only useful without errors.</summary>
    public byte[] Prg { get; private set; } = [];

    /// <param name="source">The listing.</param>
    /// <param name="path">The file to name in the diagnostics.</param>
    public static BasicProgram Parse(string source, string? path = null)
    {
        var program = new BasicProgram(path);
        program.Read(source);
        program.CheckLines();
        program.Write();
        return program;
    }

    private void Read(string source)
    {
        var rows = source.TrimStart('\ufeff').Split('\n');
        _lowerCase = IsLowerCase(rows);
        for (var i = 0; i < rows.Length; i++)
        {
            var text = rows[i].TrimEnd();
            var start = text.Length - text.TrimStart().Length;
            if (start == text.Length)
            {
                continue;
            }

            var end = start;
            while (end < text.Length && char.IsAsciiDigit(text[end]))
            {
                end++;
            }

            if (end == start)
            {
                Report(DiagnosticSeverity.Error, "Every line of a BASIC V2 program starts with a line number.", i, start, text.Length);
                continue;
            }

            if (!int.TryParse(text.AsSpan(start, end - start), NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number > MaxLineNumber)
            {
                Report(DiagnosticSeverity.Error, $"Line numbers go from 0 to {MaxLineNumber}.", i, start, end);
                continue;
            }

            while (end < text.Length && text[end] == ' ')
            {
                end++;
            }

            if (end == text.Length)
            {
                Report(DiagnosticSeverity.Warning, $"Line {number} is empty, so it is left out of the program.", i, start, end);
                continue;
            }

            var pieces = Tokenize(text, end, i);
            if (pieces.Count > MaxLineBytes)
            {
                Report(DiagnosticSeverity.Error, $"Line {number} is too long: {pieces.Count} bytes, and {MaxLineBytes} is the most.", i, start, text.Length);
            }

            _lines.Add(new Line(number, i, text, pieces));
        }
    }

    /// <summary>
    /// Whether the code is written in lower case, as in listings made with petcat. Capitals are then shifted letters.
    /// The first letter after a line number decides.
    /// </summary>
    private static bool IsLowerCase(string[] rows)
    {
        foreach (var row in rows)
        {
            var code = row.TrimStart().TrimStart("0123456789".ToCharArray()).TrimStart();
            if (code.Length > 0 && char.IsAsciiLetter(code[0]))
            {
                return char.IsAsciiLetterLower(code[0]);
            }
        }

        return false;
    }

    private List<Piece> Tokenize(string text, int start, int row)
    {
        var pieces = new List<Piece>();
        bool quoted = false, data = false, remark = false;
        var i = start;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '{')
            {
                var close = text.IndexOf('}', i);
                if (close > 0 && Petscii.FromName(text[(i + 1)..close]) is { } codes)
                {
                    pieces.AddRange(codes.Select(code => new Piece(code, i, true)));
                    i = close + 1;
                    continue;
                }

                if (remark)
                {
                    pieces.Add(new Piece((byte)'(', i, true));
                    i++;
                    continue;
                }

                var stop = close > 0 ? close + 1 : text.Length;
                Report(DiagnosticSeverity.Error, close > 0
                    ? $"{text[i..stop]} is not a known key. Use a name such as {{clr}}, {{down}} or {{red}}, or a code such as {{147}}."
                    : "This { has no closing }.", row, i, stop);
                i = stop;
                continue;
            }

            if (c == '"')
            {
                quoted = !quoted;
                pieces.Add(new Piece((byte)c, i, true));
                i++;
                continue;
            }

            if (!quoted && !remark)
            {
                if (c == ':')
                {
                    data = false;
                }

                if (!data && c == '?')
                {
                    pieces.Add(new Piece(BasicKeywords.Print, i));
                    i++;
                    continue;
                }

                if (!data && !char.IsAsciiDigit(c) && c is not (':' or ';' or ' ') && MatchKeyword(text, i) is var (token, length) && length > 0)
                {
                    pieces.Add(new Piece(token, i));
                    data = token == BasicKeywords.Data;
                    remark = token == BasicKeywords.Rem;
                    i += length;
                    continue;
                }
            }

            if (Petscii.FromChar(c == '\t' ? ' ' : c, _lowerCase) is { } code2)
            {
                // Code outside strings: a stray shifted letter would be read as a token.
                var value = !quoted && !remark && !data && code2 is >= 0xc1 and <= 0xda ? (byte)(code2 - 0x80) : code2;
                pieces.Add(new Piece(value, i, quoted || remark || data));
            }
            else if (remark)
            {
                pieces.Add(new Piece((byte)'?', i, true));
            }
            else
            {
                Report(DiagnosticSeverity.Error, $"The C64 has no {c} character.", row, i, i + 1);
            }

            i++;
        }

        return pieces;
    }

    /// <summary>The first keyword of the ROM's table that the text has here, or its short form with a shifted letter (pO for poke).</summary>
    private (byte Token, int Length) MatchKeyword(string text, int at)
    {
        for (var k = 0; k < BasicKeywords.All.Length; k++)
        {
            var word = BasicKeywords.All[k];
            var n = 0;
            while (n < word.Length && at + n < text.Length)
            {
                var c = text[at + n] == '↑' ? '^' : text[at + n];
                if (char.ToUpperInvariant(c) != word[n])
                {
                    break;
                }

                n++;
                if (_lowerCase && n > 1 && n < word.Length && char.IsAsciiLetterUpper(c))
                {
                    return ((byte)(BasicKeywords.FirstToken + k), n);
                }
            }

            if (n == word.Length)
            {
                return ((byte)(BasicKeywords.FirstToken + k), n);
            }
        }

        return (0, 0);
    }

    private void CheckLines()
    {
        var seen = new Dictionary<int, int>();
        var previous = -1;
        foreach (var line in _lines)
        {
            if (seen.TryGetValue(line.Number, out var first))
            {
                Report(DiagnosticSeverity.Error, $"Line {line.Number} is already used on row {first + 1} of this file.", line.SourceLine, 0, line.Text.Length);
            }
            else
            {
                seen[line.Number] = line.SourceLine;
                if (line.Number < previous)
                {
                    Report(DiagnosticSeverity.Warning, $"Line {line.Number} comes after line {previous} here. The program runs in line number order.", line.SourceLine, 0, line.Text.Length);
                }
            }

            previous = Math.Max(previous, line.Number);
        }

        foreach (var line in _lines)
        {
            CheckStatements(line);
            CheckTargets(line, seen);
            CheckVariables(line);
        }
    }

    private void CheckStatements(Line line)
    {
        var pieces = line.Pieces;
        var i = 0;
        while (i < pieces.Count)
        {
            var end = i;
            while (end < pieces.Count && (pieces[end].Quoted || pieces[end].Value != ':'))
            {
                end++;
            }

            CheckStatement(line, i, end);
            i = end + 1;
        }
    }

    private void CheckStatement(Line line, int from, int to)
    {
        var pieces = line.Pieces;
        while (from < to && pieces[from].Value == ' ')
        {
            from++;
        }

        if (from == to)
        {
            return;
        }

        var first = pieces[from].Value;
        if (first is BasicKeywords.Rem or BasicKeywords.Data)
        {
            return;
        }

        var depth = 0;
        for (var i = from; i < to; i++)
        {
            if (pieces[i].Quoted)
            {
                continue;
            }

            depth += pieces[i].Value switch { (byte)'(' or BasicKeywords.Tab or BasicKeywords.Spc => 1, (byte)')' => -1, _ => 0 };
            if (depth < 0)
            {
                break;
            }
        }

        if (depth != 0)
        {
            Report(line, from, to, depth > 0 ? "A closing ) is missing." : "There is a ) too many.");
            return;
        }

        if (first == BasicKeywords.If)
        {
            var then = Find(line, from, to, BasicKeywords.Then);
            if (then < 0 && Find(line, from, to, BasicKeywords.Goto) < 0 && Find(line, from, to, BasicKeywords.Go) < 0)
            {
                Report(line, from, to, "IF needs a THEN or a GOTO.");
            }
            else if (then >= 0)
            {
                var next = then + 1;
                while (next < to && pieces[next].Value == ' ')
                {
                    next++;
                }

                if (next < to && !char.IsAsciiDigit((char)pieces[next].Value))
                {
                    CheckStatement(line, next, to);
                }
            }

            return;
        }

        if (BasicKeywords.IsStatement(first) && first != BasicKeywords.Let)
        {
            return;
        }

        if (first != BasicKeywords.Let && !IsLetter(first))
        {
            Report(line, from, to, first >= BasicKeywords.FirstToken && first != BasicKeywords.Pi
                ? $"A statement can't start with {BasicKeywords.Name(first)}."
                : "This is not a BASIC statement.");
            return;
        }

        if (Find(line, from, to, BasicKeywords.EqualSign) < 0)
        {
            var word = WordAt(line.Text, pieces[from].Column);
            Report(line, from, to, $"{word} is not a BASIC V2 command.");
            return;
        }

        // SCORE=0 is read as SC OR E=0: the first thing after the variable is a keyword and not = or (.
        var after = from + (first == BasicKeywords.Let ? 1 : 0);
        while (after < to && (pieces[after].Value == ' ' || IsNamePart(pieces[after].Value)))
        {
            after++;
        }

        if (after < to && pieces[after].Value is >= BasicKeywords.FirstToken and not (BasicKeywords.EqualSign or BasicKeywords.Pi))
        {
            var word = WordAt(line.Text, pieces[from].Column);
            var keyword = BasicKeywords.Name(pieces[after].Value);
            Report(line, from, to, word.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                ? $"{word} can't be a variable's name in BASIC V2, because it contains the keyword {keyword}."
                : $"{keyword} can't be here.");
        }
    }

    /// <summary>GOTO, GOSUB, THEN and RUN to lines that don't exist. BASIC only notices when it gets there, so these are warnings.</summary>
    private void CheckTargets(Line line, Dictionary<int, int> numbers)
    {
        var pieces = line.Pieces;
        for (var i = 0; i < pieces.Count; i++)
        {
            if (pieces[i].Quoted || pieces[i].Value is not (BasicKeywords.Goto or BasicKeywords.Gosub or BasicKeywords.Then or BasicKeywords.Run or BasicKeywords.To))
            {
                continue;
            }

            if (pieces[i].Value == BasicKeywords.To && !FollowsGo(pieces, i))
            {
                continue;
            }

            var list = pieces[i].Value is BasicKeywords.Goto or BasicKeywords.Gosub or BasicKeywords.To;
            var at = i + 1;
            while (true)
            {
                while (at < pieces.Count && pieces[at].Value == ' ')
                {
                    at++;
                }

                var start = at;
                var number = 0;
                while (at < pieces.Count && char.IsAsciiDigit((char)pieces[at].Value) && number <= MaxLineNumber)
                {
                    number = (number * 10) + pieces[at].Value - '0';
                    at++;
                }

                if (at > start && !numbers.ContainsKey(number))
                {
                    Report(DiagnosticSeverity.Warning, $"There is no line {number}.", line.SourceLine, pieces[start].Column, pieces[at - 1].Column + 1);
                }

                while (at < pieces.Count && pieces[at].Value == ' ')
                {
                    at++;
                }

                if (!list || at >= pieces.Count || pieces[at].Value != ',')
                {
                    break;
                }

                at++;
            }
        }
    }

    private static bool FollowsGo(List<Piece> pieces, int at)
    {
        do
        {
            at--;
        }
        while (at >= 0 && pieces[at].Value == ' ');

        return at >= 0 && pieces[at].Value == BasicKeywords.Go;
    }

    /// <summary>Two names that BASIC V2 takes for the same variable, because only the first two letters count.</summary>
    private void CheckVariables(Line line)
    {
        var pieces = line.Pieces;
        var i = 0;
        while (i < pieces.Count)
        {
            if (pieces[i].Quoted || !IsLetter(pieces[i].Value))
            {
                i++;
                continue;
            }

            var start = i;
            while (i < pieces.Count && !pieces[i].Quoted && (IsLetter(pieces[i].Value) || char.IsAsciiDigit((char)pieces[i].Value)))
            {
                i++;
            }

            var name = new string(pieces.Skip(start).Take(i - start).Select(p => (char)p.Value).ToArray());
            var suffix = i < pieces.Count && pieces[i].Value is (byte)'$' or (byte)'%' ? ((char)pieces[i].Value).ToString() : string.Empty;
            var array = i + suffix.Length < pieces.Count && pieces[i + suffix.Length].Value == '(' ? "(" : string.Empty;
            var key = name[..Math.Min(2, name.Length)] + suffix + array;
            if (!_variables.TryAdd(key, name) && _variables[key] != name)
            {
                Report(DiagnosticSeverity.Warning, $"{name}{suffix} and {_variables[key]}{suffix} are the same variable: BASIC V2 only looks at the first two letters.",
                    line.SourceLine, pieces[start].Column, pieces[i - 1].Column + 1);
                _variables[key] = name;
            }
        }
    }

    private void Write()
    {
        var bytes = new List<byte> { LoadAddress & 0xff, LoadAddress >> 8 };
        var address = LoadAddress;
        foreach (var line in _lines.OrderBy(l => l.Number))
        {
            address += line.Pieces.Count + 5;
            bytes.AddRange([(byte)address, (byte)(address >> 8), (byte)line.Number, (byte)(line.Number >> 8)]);
            bytes.AddRange(line.Pieces.Select(p => p.Value));
            bytes.Add(0);
        }

        bytes.AddRange([0, 0]);
        Prg = [.. bytes];
        if (_lines.Count == 0 && _diagnostics.Count == 0)
        {
            Report(DiagnosticSeverity.Error, "The program has no lines yet.", 0, 0, 0);
        }

        if (Prg.Length - 2 > MaxProgramBytes)
        {
            Report(DiagnosticSeverity.Error, $"The program is {Prg.Length - 2} bytes, and BASIC has room for {MaxProgramBytes}.", 0, 0, 0);
        }
    }

    private static bool IsLetter(byte value) => value is >= (byte)'A' and <= (byte)'Z';

    private static bool IsNamePart(byte value) => IsLetter(value) || value is >= (byte)'0' and <= (byte)'9' or (byte)'$' or (byte)'%';

    private static string WordAt(string text, int column)
    {
        var end = column;
        while (end < text.Length && char.IsAsciiLetterOrDigit(text[end]))
        {
            end++;
        }

        return end > column ? text[column..end].ToUpperInvariant() : text[column..Math.Min(text.Length, column + 1)];
    }

    private static int Find(Line line, int from, int to, byte token)
    {
        for (var i = from; i < to; i++)
        {
            if (!line.Pieces[i].Quoted && line.Pieces[i].Value == token)
            {
                return i;
            }
        }

        return -1;
    }

    private void Report(Line line, int from, int to, string message) =>
        Report(DiagnosticSeverity.Error, message, line.SourceLine, line.Pieces[from].Column, to < line.Pieces.Count ? line.Pieces[to].Column : line.Text.Length);

    private void Report(DiagnosticSeverity severity, string message, int row, int from, int to) =>
        _diagnostics.Add(new Diagnostic(severity, message, _path, row + 1, from + 1, row + 1, to + 1));
}
