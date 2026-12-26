using System.Text.Json.Nodes;
using KickStudio.Core.Language;

namespace KickStudio.Core.Basic;

/// <summary>Generates the TextMate grammar for KickStudio BASIC. ASM blocks use the Kick Assembler grammar.</summary>
public static class KsbGrammar
{
    public const string ScopeName = "source.ksb";

    public static string ToJson()
    {
        static string Words(IEnumerable<string> words) => $@"(?i)(?<![\w]){"(?:" + string.Join('|', words.OrderByDescending(w => w.Length)) + ")"}(?![\w%$])";

        var functions = KsbParser.Functions.Select(f => f.Replace("$", @"\$", StringComparison.Ordinal));
        return new JsonObject
        {
            ["name"] = "KickStudio BASIC",
            ["scopeName"] = ScopeName,
            ["patterns"] = new JsonArray
            {
                new JsonObject
                {
                    ["begin"] = @"(?i)^\s*(asm)\b",
                    ["end"] = @"(?i)^\s*(end\s+asm)\b",
                    ["beginCaptures"] = new JsonObject { ["1"] = new JsonObject { ["name"] = "keyword.control.ksb" } },
                    ["endCaptures"] = new JsonObject { ["1"] = new JsonObject { ["name"] = "keyword.control.ksb" } },
                    ["patterns"] = new JsonArray { new JsonObject { ["include"] = KickAssGrammar.ScopeName } },
                },
                Match("comment.line.ksb", @"'.*$|(?i)\bREM\b.*$"),
                new JsonObject
                {
                    ["name"] = "string.quoted.double.ksb",
                    ["begin"] = "\"",
                    ["end"] = "\"|$",
                    ["patterns"] = new JsonArray { Match("constant.character.escape.ksb", @"\{[^}]*\}") },
                },
                Match("constant.numeric.line-number.ksb", @"^\s*\d+"),
                Match("entity.name.label.ksb", @"^\s*[A-Za-z_]\w*(?=:)"),
                Match("keyword.control.ksb", @"(?i)(?<![\w])(?:LOAD|SAVE)\s+GAME(?![\w%$])"),
                Match("keyword.control.ksb", Words(KsbParser.StatementWords)),
                Match("storage.type.ksb", Words(KsbParser.TypeWords)),
                Match("keyword.operator.word.ksb", Words(KsbParser.OperatorWords)),
                Match("support.function.ksb", Words(functions)),
                Match("constant.numeric.ksb", @"\$[0-9A-Fa-f]+\b|(?<![\w])%[01]+\b|(?<!\w)(?:\d+\.?\d*|\.\d+)(?:[Ee][+-]?\d+)?(?!\w)|π"),
                Match("keyword.operator.ksb", @"[-+*/^<>=↑?#]"),
                Match("variable.other.ksb", @"\b[A-Za-z_]\w*[%$]?"),
            },
        }.ToJsonString();
    }

    private static JsonObject Match(string name, string pattern) => new() { ["name"] = name, ["match"] = pattern };
}
