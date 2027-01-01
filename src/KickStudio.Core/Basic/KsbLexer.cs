using System.Globalization;
using System.Text.RegularExpressions;

namespace KickStudio.Core.Basic;

internal enum KsbTokenKind
{
    Number,
    Text,
    Word,
    Symbol,
    End,
}

/// <summary>One token of a KickStudio BASIC line. Words and symbols are in upper case; columns are 1-based.</summary>
internal readonly record struct KsbToken(KsbTokenKind Kind, string Text, int Column, int EndColumn, double Value = 0, byte[]? Bytes = null, bool IsDecimal = false)
{
    public bool Is(string text) => Kind is KsbTokenKind.Word or KsbTokenKind.Symbol && Text == text;
}

/// <summary>Splits a KickStudio BASIC line into tokens. Comments are left out.</summary>
internal static partial class KsbLexer
{
    private static readonly string[] TwoCharacterSymbols = ["<=", ">=", "<>", "=<", "=>", "><"];

    /// <param name="line">The line's text.</param>
    /// <param name="error">Called with a message, a column and an end column.</param>
    public static List<KsbToken> Read(string line, Action<string, int, int> error)
    {
        var tokens = new List<KsbToken>();
        var i = 0;
        while (i < line.Length)
        {
            var c = line[i];
            var start = i;
            if (char.IsWhiteSpace(c))
            {
                i++;
            }
            else if (c == '\'')
            {
                break;
            }
            else if (c == '"')
            {
                i++;

                // KEY also has names for keys that make no character, and says itself what is wrong.
                var isKey = tokens.Count >= 2 && tokens[^1].Is("(") && tokens[^2].Is("KEY");
                var bytes = ReadText(line, ref i, isKey ? (_, _, _) => { } : error);
                tokens.Add(new KsbToken(KsbTokenKind.Text, line[start..i], start + 1, i + 1, Bytes: bytes));
            }
            else if (char.IsAsciiLetter(c) || c == '_')
            {
                // A dot joins the parts of an asset's name: SPRITES.SHIP.
                while (i < line.Length && (char.IsAsciiLetterOrDigit(line[i]) || line[i] == '_'
                    || (line[i] == '.' && i + 1 < line.Length && (char.IsAsciiLetterOrDigit(line[i + 1]) || line[i + 1] == '_'))))
                {
                    i++;
                }

                if (i < line.Length && line[i] is '%' or '$')
                {
                    i++;
                }

                var word = line[start..i].ToUpperInvariant();
                if (word == "REM")
                {
                    break;
                }

                var begins = tokens.Count == 0 || tokens[^1].Is(":") || tokens[^1].Is("THEN") || tokens[^1].Is("ELSE") || (tokens.Count == 1 && tokens[0].Kind == KsbTokenKind.Number);
                tokens.Add(new KsbToken(KsbTokenKind.Word, word, start + 1, i + 1));
                if (word == "DATA" && begins)
                {
                    ReadData(line, ref i, tokens, error);
                }
            }
            else if (char.IsAsciiDigit(c) || (c == '.' && i + 1 < line.Length && char.IsAsciiDigit(line[i + 1])))
            {
                i += DecimalNumber().Match(line, i).Length;
                var text = line[start..i];
                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || number > KsbDecimal.Largest)
                {
                    error($"{text} is too big. Numbers go up to 1.70141183E+38.", start + 1, i + 1);
                    number = 0;
                }

                tokens.Add(new KsbToken(KsbTokenKind.Number, text, start + 1, i + 1, number, IsDecimal: number > 65535 || !text.All(char.IsAsciiDigit)));
            }
            else if (c == 'π')
            {
                i++;
                tokens.Add(new KsbToken(KsbTokenKind.Number, "π", start + 1, i + 1, Math.PI, IsDecimal: true));
            }
            else if (c == '$' && i + 1 < line.Length && char.IsAsciiHexDigit(line[i + 1]))
            {
                i++;
                while (i < line.Length && char.IsAsciiHexDigit(line[i]))
                {
                    i++;
                }

                tokens.Add(Number(line[(start + 1)..i], NumberStyles.AllowHexSpecifier, start, i, error));
            }
            else if (c == '%' && i + 1 < line.Length && line[i + 1] is '0' or '1')
            {
                i++;
                while (i < line.Length && line[i] is '0' or '1')
                {
                    i++;
                }

                tokens.Add(Number(line[(start + 1)..i], NumberStyles.AllowBinarySpecifier, start, i, error));
            }
            else
            {
                var two = i + 1 < line.Length ? line.Substring(i, 2) : string.Empty;
                var symbol = TwoCharacterSymbols.Contains(two) ? two : c.ToString();
                i += symbol.Length;
                if (!"+-*/^=<>(),;:?↑#".Contains(symbol[0], StringComparison.Ordinal))
                {
                    error($"'{symbol}' has no meaning here.", start + 1, i + 1);
                    continue;
                }

                symbol = symbol switch
                {
                    "=<" => "<=",
                    "=>" => ">=",
                    "><" => "<>",
                    "↑" => "^",
                    _ => symbol,
                };
                tokens.Add(new KsbToken(KsbTokenKind.Symbol, symbol, start + 1, i + 1));
            }
        }

        var end = tokens.Count > 0 ? tokens[^1].EndColumn : 1;
        tokens.Add(new KsbToken(KsbTokenKind.End, string.Empty, end, end));
        return tokens;
    }

    [GeneratedRegex(@"\G(\d+\.?\d*|\.\d+)(E[+-]?\d+)?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DecimalNumber();

    [GeneratedRegex(@"^([-+(\d.$%π]|[A-Z_]\w*\s*$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ExpressionItem();

    /// <summary>
    /// Splits what follows DATA. As in V2, text needs no quotes unless it has a comma or colon in it, or spaces at its ends.
    /// </summary>
    private static void ReadData(string line, ref int i, List<KsbToken> tokens, Action<string, int, int> error)
    {
        while (true)
        {
            while (i < line.Length && char.IsWhiteSpace(line[i]))
            {
                i++;
            }

            var start = i;
            if (i < line.Length && line[i] == '"')
            {
                i++;
                var bytes = ReadText(line, ref i, error);
                tokens.Add(new KsbToken(KsbTokenKind.Text, line[start..i], start + 1, i + 1, Bytes: bytes));
                while (i < line.Length && char.IsWhiteSpace(line[i]))
                {
                    i++;
                }
            }
            else
            {
                while (i < line.Length && line[i] is not (',' or ':' or '\''))
                {
                    i++;
                }

                var item = line[start..i].TrimEnd();
                var parts = item.Length > 0 && ExpressionItem().IsMatch(item) ? Read(item, (_, _, _) => { }) : [];
                if (parts.Count > 1 && !parts.Zip(parts.Skip(1)).Any(p => p.First.Kind != KsbTokenKind.Symbol && p.Second.Kind is KsbTokenKind.Number or KsbTokenKind.Word))
                {
                    // A number, a sum or a name. The name can still turn out to be text.
                    Read(item, (message, from, to) => error(message, from + start, to + start));
                    tokens.AddRange(parts.SkipLast(1).Select(t => t with { Column = t.Column + start, EndColumn = t.EndColumn + start }));
                }
                else
                {
                    var at = 0;
                    var bytes = ReadText(item + "\"", ref at, (message, from, to) => error(message, from + start, to + start));
                    tokens.Add(new KsbToken(KsbTokenKind.Text, item, start + 1, start + Math.Max(item.Length, 1) + 1, Bytes: bytes));
                }
            }

            if (i >= line.Length || line[i] != ',')
            {
                return;
            }

            tokens.Add(new KsbToken(KsbTokenKind.Symbol, ",", i + 1, i + 2));
            i++;
        }
    }

    /// <summary>The C64's codes for a word that stands for itself.</summary>
    public static byte[] TextOf(string word)
    {
        var at = 0;
        return ReadText(word + "\"", ref at, (_, _, _) => { });
    }

    private static KsbToken Number(string digits, NumberStyles style, int start, int end, Action<string, int, int> error)
    {
        if (!long.TryParse(digits, style, CultureInfo.InvariantCulture, out var value) || value is < 0 or > 65535)
        {
            error($"{digits} is too big. The largest is {(style == NumberStyles.AllowHexSpecifier ? "$FFFF" : "%1111111111111111")}.", start + 1, end + 1);
            value = 0;
        }

        return new KsbToken(KsbTokenKind.Number, digits, start + 1, end + 1, value);
    }

    private static byte[] ReadText(string line, ref int i, Action<string, int, int> error)
    {
        // Capitals and small letters mean the same key, as programs may be written in either. {shift-a} is a shifted letter.
        var close = line.IndexOf('"', i);
        var span = line[i..(close < 0 ? line.Length : close)];
        var bytes = new List<byte>();
        for (var k = 0; k < span.Length; k++)
        {
            if (span[k] == '{')
            {
                var end = span.IndexOf('}', k);
                var name = end < 0 ? span[(k + 1)..] : span[(k + 1)..end];
                if (end >= 0 && Petscii.FromName(name) is { } codes)
                {
                    bytes.AddRange(codes);
                }
                else
                {
                    error(end < 0 ? "This { has no }." : $"{{{name}}} is not a known key.", i + k + 1, i + k + name.Length + 3);
                }

                k = end < 0 ? span.Length : end;
            }
            else if (Petscii.FromChar(span[k], shiftedCapitals: false) is { } code)
            {
                bytes.Add(code);
            }
            else
            {
                error($"The C64 has no '{span[k]}' character.", i + k + 1, i + k + 2);
            }
        }

        i = close < 0 ? line.Length : close + 1;
        return [.. bytes];
    }
}
