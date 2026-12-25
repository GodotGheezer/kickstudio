using System.Globalization;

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
internal readonly record struct KsbToken(KsbTokenKind Kind, string Text, int Column, int EndColumn, long Value = 0, byte[]? Bytes = null)
{
    public bool Is(string text) => Kind is KsbTokenKind.Word or KsbTokenKind.Symbol && Text == text;
}

/// <summary>Splits a KickStudio BASIC line into tokens. Comments are left out.</summary>
internal static class KsbLexer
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
                var bytes = ReadText(line, ref i, error);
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

                tokens.Add(new KsbToken(KsbTokenKind.Word, word, start + 1, i + 1));
            }
            else if (char.IsAsciiDigit(c) || (c == '.' && i + 1 < line.Length && char.IsAsciiDigit(line[i + 1])))
            {
                while (i < line.Length && (char.IsAsciiDigit(line[i]) || line[i] == '.'))
                {
                    i++;
                }

                var text = line[start..i];
                if (text.Contains('.', StringComparison.Ordinal))
                {
                    error("Decimal numbers don't work in .ksb files yet.", start + 1, i + 1);
                }

                tokens.Add(Number(text, NumberStyles.None, start, i, error));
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
                if (!"+-*/^=<>(),;:?↑".Contains(symbol[0], StringComparison.Ordinal))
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

    private static KsbToken Number(string digits, NumberStyles style, int start, int end, Action<string, int, int> error)
    {
        if (!long.TryParse(digits, style, CultureInfo.InvariantCulture, out var value) || value is < 0 or > 65535)
        {
            if (!digits.Contains('.', StringComparison.Ordinal))
            {
                error($"{digits} is too big. Whole numbers go up to 65535.", start + 1, end + 1);
            }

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
