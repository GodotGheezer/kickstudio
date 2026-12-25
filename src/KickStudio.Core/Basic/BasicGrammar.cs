using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace KickStudio.Core.Basic;

/// <summary>Generates the TextMate grammar for BASIC V2 from <see cref="BasicKeywords"/>. Keywords match without spaces, as on the C64.</summary>
public static class BasicGrammar
{
    public const string ScopeName = "source.c64basic";

    public static string ToJson()
    {
        // The words split by role; the rest of the table is operators.
        string[] functions = ["SGN", "INT", "ABS", "USR", "FRE", "POS", "SQR", "RND", "LOG", "EXP", "COS", "SIN", "TAN", "ATN", "PEEK", "LEN", "STR$", "VAL", "ASC", "CHR$", "LEFT$", "RIGHT$", "MID$", "TAB(", "SPC(", "FN"];
        var words = BasicKeywords.All.Where(k => char.IsAsciiLetter(k[0]) && !functions.Contains(k));
        var key = new JsonArray { Match("constant.character.escape.c64basic", @"\{[^}]*\}") };
        var patterns = new JsonArray
        {
            Match("constant.numeric.line-number.c64basic", @"^\s*\d+"),
            Match("comment.line.rem.c64basic", @"(?i)REM.*$"),
            new JsonObject
            {
                ["name"] = "string.quoted.double.c64basic",
                ["begin"] = "\"",
                ["end"] = "\"|$",
                ["patterns"] = key,
            },
            Match("support.function.c64basic", $"(?i)(?:{Alternatives(functions)})"),
            Match("keyword.control.c64basic", $"(?i)(?:{Alternatives(words)})|\\?"),
            Match("constant.numeric.c64basic", @"(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?"),
            Match("keyword.operator.c64basic", @"[-+*/^<>=↑]"),
        };
        return new JsonObject
        {
            ["name"] = "BASIC V2",
            ["scopeName"] = ScopeName,
            ["patterns"] = patterns,
        }.ToJsonString();
    }

    private static string Alternatives(IEnumerable<string> words) => string.Join('|', words.OrderByDescending(w => w.Length).Select(w => Regex.Escape(w)));

    private static JsonObject Match(string name, string pattern) => new() { ["name"] = name, ["match"] = pattern };
}
