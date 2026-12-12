using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace KickStudio.Core.Language;

/// <summary>
/// Generates the TextMate grammar for Kick Assembler from <see cref="KickAssLanguage"/>, so the
/// keyword lists exist in one place. The same JSON can be saved for use in other editors.
/// </summary>
public static class KickAssGrammar
{
    public const string ScopeName = "source.kickass";

    public static string ToJson(bool indented = false) =>
        Build().ToJsonString(new JsonSerializerOptions { WriteIndented = indented });

    public static JsonObject Build()
    {
        static string Alt(IEnumerable<string> words) =>
            string.Join('|', words.OrderByDescending(w => w.Length).Select(Regex.Escape));

        var directives = Alt(KickAssLanguage.Directives.Select(d => d.Name[1..]));
        var preprocessor = Alt(KickAssLanguage.PreprocessorDirectives.Select(d => d.Name[1..]));
        var mnemonicSuffix = @"(?:\.(?:z|zp|a|abs|i|im|imm|ab|ax|ay|zx|zy|ix|iy|r|zpx|zpy|absx|absy|izx|izy))?";

        var patterns = new JsonArray
        {
            Rule("comment.block.kickass", begin: @"/\*", end: @"\*/"),
            Match("comment.line.double-slash.kickass", @"//.*$"),
            Rule("string.quoted.double.kickass", begin: "\"", end: "\"", inner: new JsonArray { Match("constant.character.escape.kickass", @"\\.") }),
            Match("string.quoted.single.kickass", @"'(?:\\.|[^'\\])'"),
            Match("keyword.control.preprocessor.kickass", $@"(?<![\w.])#(?:{preprocessor})\b"),
            Match("keyword.other.directive.kickass", $@"(?<![\w.])\.(?:{directives})\b"),
            Match("keyword.control.kickass", @"\b(?:else)\b"),
            Match("keyword.other.pc.kickass", @"^\s*\*\s*="),
            Match("entity.name.label.kickass", @"^\s*(?:[A-Za-z_][\w]*|!)\s*:"),
            Match("entity.name.label.local.kickass", @"![\w]*[+-]+|!(?=\s|$)"),
            Match("keyword.mnemonic.illegal.kickass", $@"(?i)\b(?:{Alt(KickAssLanguage.IllegalMnemonics)}){mnemonicSuffix}\b"),
            Match("keyword.mnemonic.kickass", $@"(?i)\b(?:{Alt(KickAssLanguage.StandardMnemonics)}){mnemonicSuffix}\b"),
            Match("keyword.mnemonic.65c02.kickass", $@"(?i)\b(?:{Alt(KickAssLanguage.Mnemonics65C02.Concat(KickAssLanguage.DtvMnemonics).Distinct())}){mnemonicSuffix}\b"),
            Match("support.function.macro.kickass", $@"\b(?:{Alt(KickAssLanguage.BuiltInMacros)})\b"),
            Match("support.function.builtin.kickass", $@"\b(?:{Alt(KickAssLanguage.Functions)})(?=\s*\()"),
            Match("support.constant.color.kickass", $@"\b(?:{Alt(KickAssLanguage.ColorConstants)})\b"),
            Match("support.constant.kickass", $@"\b(?:{Alt(KickAssLanguage.Constants)})\b"),
            Match("constant.numeric.hex.kickass", @"\$[0-9A-Fa-f]+\b"),
            Match("constant.numeric.binary.kickass", @"%[01]+\b"),
            Match("constant.numeric.decimal.kickass", @"\b[0-9]+(?:\.[0-9]+)?\b"),
            Match("keyword.operator.immediate.kickass", @"#(?=[<>]?[\w$%'(.-])"),
            Match("keyword.operator.kickass", @"[<>]=?|==|!=|&&|\|\||[-+*/&|^~=!]"),
            Match("entity.name.function.call.kickass", @"\b[A-Za-z_]\w*(?=\s*\()"),
            Match("variable.other.kickass", @"\b[A-Za-z_][\w]*(?:\.[A-Za-z_]\w*)*\b"),
        };

        return new JsonObject
        {
            ["name"] = "Kick Assembler",
            ["scopeName"] = ScopeName,
            ["fileTypes"] = new JsonArray("asm", "s", "inc"),
            ["patterns"] = patterns,
        };
    }

    private static JsonObject Match(string name, string pattern) => new() { ["name"] = name, ["match"] = pattern };

    private static JsonObject Rule(string name, string begin, string end, JsonArray? inner = null)
    {
        var rule = new JsonObject { ["name"] = name, ["begin"] = begin, ["end"] = end };
        if (inner is not null)
        {
            rule["patterns"] = inner;
        }

        return rule;
    }
}
