using KickStudio.Core.Language;
using TextMateSharp.Grammars;
using TextMateSharp.Internal.Grammars.Reader;
using TextMateSharp.Internal.Types;
using TextMateSharp.Registry;
using TextMateSharp.Themes;

namespace KickStudio.Core.Tests;

public class GrammarTests
{
    private static readonly IGrammar Grammar = LoadGrammar();

    private static IGrammar LoadGrammar()
    {
        var registry = new Registry(new Options());
        return registry.LoadGrammar(KickAssGrammar.ScopeName);
    }

    private sealed class Options : IRegistryOptions
    {
        public IRawGrammar GetGrammar(string scopeName)
        {
            using var reader = new StreamReader(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(KickAssGrammar.ToJson())));
            return GrammarReader.ReadGrammarSync(reader);
        }

        public ICollection<string> GetInjections(string scopeName) => [];

        private static readonly RegistryOptions BuiltIn = new(ThemeName.DarkPlus);

        public IRawTheme GetTheme(string scopeName) => BuiltIn.GetTheme(scopeName);

        public IRawTheme GetDefaultTheme() => BuiltIn.GetDefaultTheme();
    }

    /// <summary>Returns the innermost scope of the token that covers the given text.</summary>
    private static string ScopeOf(string line, string text)
    {
        var index = line.IndexOf(text, StringComparison.Ordinal);
        Assert.True(index >= 0, $"'{text}' not in '{line}'");
        var result = Grammar.TokenizeLine(line, null, TimeSpan.FromSeconds(5));
        var token = result.Tokens.First(t => t.StartIndex <= index && index < t.EndIndex);
        return token.Scopes[^1];
    }

    [Theory]
    [InlineData("        lda #$01", "lda", "keyword.mnemonic.kickass")]
    [InlineData("        LDA #$01", "LDA", "keyword.mnemonic.kickass")]
    [InlineData("        lda.z $fb", "lda.z", "keyword.mnemonic.kickass")]
    [InlineData("        lax $fb", "lax", "keyword.mnemonic.illegal.kickass")]
    [InlineData("        stz $fb", "stz", "keyword.mnemonic.65c02.kickass")]
    [InlineData("        lda #$01", "$01", "constant.numeric.hex.kickass")]
    [InlineData("        lda #%1010", "%1010", "constant.numeric.binary.kickass")]
    [InlineData("        lda #$01", "#", "keyword.operator.immediate.kickass")]
    [InlineData("#import \"lib.asm\"", "#import", "keyword.control.preprocessor.kickass")]
    [InlineData("#importonce", "#importonce", "keyword.control.preprocessor.kickass")]
    [InlineData(".byte 1,2,3", ".byte", "keyword.other.directive.kickass")]
    [InlineData(".segmentdef Code [start=$0810]", ".segmentdef", "keyword.other.directive.kickass")]
    [InlineData(".var s = sin(toRadians(90))", "sin", "support.function.builtin.kickass")]
    [InlineData(".var m = LoadSid(\"a.sid\")", "LoadSid", "support.function.builtin.kickass")]
    [InlineData("        lda #LIGHT_BLUE", "LIGHT_BLUE", "support.constant.color.kickass")]
    [InlineData("BasicUpstart2(start)", "BasicUpstart2", "support.function.macro.kickass")]
    [InlineData("loop:   inc $d020", "loop:", "entity.name.label.kickass")]
    [InlineData("        bne !-", "!-", "entity.name.label.local.kickass")]
    [InlineData("        inc $d020 // border", "// border", "comment.line.double-slash.kickass")]
    [InlineData(".text \"HELLO\"", "\"HELLO\"", "string.quoted.double.kickass")]
    [InlineData("} else {", "else", "keyword.control.kickass")]
    [InlineData("* = $0810 \"Main\"", "* =", "keyword.other.pc.kickass")]
    public void TokensGetExpectedScopes(string line, string text, string scope)
    {
        Assert.Equal(scope, ScopeOf(line, text));
    }

    [Fact]
    public void BlockCommentsSpanLines()
    {
        var first = Grammar.TokenizeLine("/* start", null, TimeSpan.FromSeconds(5));
        var second = Grammar.TokenizeLine("lda still comment */ lda", first.RuleStack, TimeSpan.FromSeconds(5));
        Assert.Equal("comment.block.kickass", second.Tokens[0].Scopes[^1]);
        Assert.Equal("keyword.mnemonic.kickass", second.Tokens[^1].Scopes[^1]);
    }

    [Fact]
    public void EveryDirectiveIsHighlighted()
    {
        foreach (var directive in KickAssLanguage.Directives)
        {
            Assert.Equal("keyword.other.directive.kickass", ScopeOf($"{directive.Name} x", directive.Name));
        }
    }

    [Fact]
    public void EveryMnemonicIsHighlighted()
    {
        foreach (var mnemonic in KickAssLanguage.AllMnemonics)
        {
            Assert.StartsWith("keyword.mnemonic", ScopeOf($"  {mnemonic} $10", mnemonic));
        }
    }

    [Theory]
    [InlineData("#")]
    [InlineData("#i")]
    [InlineData("    #")]
    [InlineData("lda #")]
    [InlineData("lda #$")]
    [InlineData("lda #%")]
    [InlineData("lda #'")]
    [InlineData("#if")]
    [InlineData("##")]
    [InlineData(".")]
    [InlineData("\"#")]
    public void PartialLinesTokenize(string line)
    {
        var result = Grammar.TokenizeLine(line, null, TimeSpan.FromSeconds(5));
        Assert.NotEmpty(result.Tokens);
    }
}
