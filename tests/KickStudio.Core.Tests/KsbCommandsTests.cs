using KickStudio.Core.Basic;
using KickStudio.Core.Build;
using KickStudio.Core.Projects;

namespace KickStudio.Core.Tests;

/// <summary>SUB, SELECT CASE, ENUM, PRINT WRAP, CHARSET, ZONE, PRESSED, KEY and PAUSE. What they do is tested in VICE.</summary>
public sealed class KsbCommandsTests
{
    private static readonly KickProject Project = KickProject.Load(ExampleProjectTests.FindExample("alien-dodge"));

    private static KsbConverter.Result Convert(string text) => KsbConverter.Convert(text, Project.EntryPath, KsbAssets.Read(Project));

    private static string Code(string text, int line)
    {
        var result = Convert(text);
        Assert.Empty(result.Diagnostics);
        return string.Join('|', result.Output!.Text.Split('\n').Zip(result.Output.Lines).Where(l => l.Second.Line == line).Select(l => l.First.Trim()));
    }

    [Theory]
    [InlineData("SAY S, 5", "lda var_s|sta arg_say_who|lda #5|ldx #0|sta arg_say_n|stx arg_say_n + 1|jsr sub_say")]
    [InlineData("SAY(S, 5)", "lda var_s|sta arg_say_who|lda #5|ldx #0|sta arg_say_n|stx arg_say_n + 1|jsr sub_say")]
    [InlineData("PRINT AT 5, 10;", "lda #5|sta rt_a|lda #10|sta rt_b|ldy rt_a|ldx rt_b|clc|jsr KERNAL_PLOT")]
    [InlineData("CHARSET FONT", "jsr font_font")]
    [InlineData("CHARSET OFF", "jsr font_off")]
    [InlineData("PAUSE 300", "lda #44|ldx #1|jsr rt_pause")]
    [InlineData("IF KEY(\"W\") THEN END", "lda #9|jsr rt_key|beq line_2_else1|jmp rt_end|line_2_else1:")]
    [InlineData("IF PRESSED(1, FIRE) THEN END", "lda #16|ldx #1|jsr rt_pressed|beq line_2_else1|jmp rt_end|line_2_else1:")]
    public void CommandsBecomeShortCode(string statement, string code) =>
        Assert.Equal(code, Code($"DIM S AS BYTE\n{statement}\nSUB SAY(WHO AS BYTE, N AS WORD)\nEND SUB", 2));

    [Theory]
    [InlineData("SAY 1", "2:1", "SAY takes 2 values, WHO and T$, not 1.")]
    [InlineData("SAY 1, 2", "2:8", "text")]
    [InlineData("SAY = 1", "2:1", "SAY is a SUB")]
    [InlineData("GOTO inside", "2:6", "inside the SUB SAY")]
    [InlineData("SUB A\nGOTO outside\nEND SUB\noutside: END", "3:6", "GOTO can't leave the SUB A")]
    [InlineData("SUB A\nA\nEND SUB", "3:1", "A can't call itself")]
    [InlineData("SUB A(B, B)\nEND SUB", "2:10", "two parameters B")]
    [InlineData("SUB A(B(5))\nEND SUB", "2:8", "can't take an array")]
    [InlineData("SUB A(B$ AS BYTE)\nEND SUB", "2:7", "its type already")]
    [InlineData("SUB A%\nEND SUB", "2:5", "only letters, digits and _")]
    [InlineData("SUB A\nS = 1", "5:1", "needs its END SUB")]
    [InlineData("END SUB", "2:1", "SUB")]
    [InlineData("SUB PRINT\nEND SUB", "2:5", "PRINT is a BASIC word")]
    [InlineData("WHILE S\nSUB A\nEND SUB\nWEND", "3:1", "can't be inside a WHILE")]
    [InlineData("SUB A\nEND SUB\nSUB A\nEND SUB", "4:5", "A")]
    [InlineData("ON RASTER 100 GOSUB bar\nEND\nbar:\nSAY 1, \"A\"\nRETURN", "5:1", "ON RASTER")]
    [InlineData("SELECT CASE S\nEND SELECT", "2:1", "no CASE")]
    [InlineData("SELECT CASE S\nCASE 1", "5:1", "can't be inside a SELECT CASE")]
    [InlineData("SELECT CASE S\nS = 2\nCASE 1\nEND SELECT", "3:1", "CASE")]
    [InlineData("SELECT CASE S\nCASE ELSE\nCASE 1\nEND SELECT", "4:1", "CASE ELSE has to be the last")]
    [InlineData("SELECT CASE S\nCASE \"A\"\nEND SELECT", "3:6", "needs numbers")]
    [InlineData("SELECT CASE S\nCASE 9 TO 1\nEND SELECT", "3:6", "lower number to the higher")]
    [InlineData("CASE 1", "2:1", "SELECT CASE")]
    [InlineData("ENUM", "2:5", "")]
    [InlineData("ENUM 5", "2:7", ",")]
    [InlineData("ENUM A, A", "2:9", "A")]
    [InlineData("PRINT WRAP 1, 2; \"A\"", "2:1", "a column, a row and a width")]
    [InlineData("PRINT WRAP 40, 2, 5; \"A\"", "2:12", "columns are 0 to 39")]
    [InlineData("PRINT WRAP 30, 2, 20; \"A\"", "2:19", "can be 10 wide")]
    [InlineData("PRINT WRAP 1, 2, 5, LEFT; \"A\"", "2:21", "CENTER")]
    [InlineData("PRINT WRAP 1, 2, 5; \"A\", \"B\"", "2:24", "semicolons")]
    [InlineData("PRINT WRAP 1, 2, 5; TAB(5); \"B\"", "2:21", "TAB doesn't work with PRINT WRAP")]
    [InlineData("CHARSET NOTHING", "2:9", "There is no charset NOTHING. The project has FONT.")]
    [InlineData("ZONE 1, 2, 3", "2:1", "left, top, right and bottom")]
    [InlineData("ZONE 65, 1, 2, 3, 4", "2:6", "1 to 64")]
    [InlineData("ZONE OFF : S = ZONE(1)", "2:16", "x and y of a place")]
    [InlineData("IF KEY(\"{f9}\") THEN END", "2:8", "There is no key")]
    [InlineData("IF KEY(\"!\") THEN END", "2:8", "There is no key")]
    [InlineData("IF PRESSED(3, FIRE) THEN END", "2:12", "ports are 1 and 2")]
    [InlineData("PAUSE", "2:1", "PAUSE 30")]
    public void MistakesShowWhereTheyAre(string statement, string place, string message)
    {
        var result = Convert($"DIM S AS BYTE\n{statement}\nEND\nSUB SAY(WHO AS BYTE, T$)\ninside: S = WHO\nEND SUB");
        Assert.Null(result.Output);
        var error = result.Diagnostics.First(d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal((place, true), ($"{error.Line}:{error.Column}", error.Message.Contains(message, StringComparison.Ordinal)));
    }

    /// <summary>Programs from before these commands can have all of their words as names.</summary>
    [Theory]
    [InlineData("DIM SUB, SELECT, CASE, ENUM, WRAP, CENTER, CHARSET, ZONE, PRESSED, KEY, PAUSE AS BYTE\nSUB = 1 : SELECT = 2 : CASE = SUB : ENUM = 4 : WRAP = 5 : CENTER = 6 : CHARSET = 7 : ZONE = 8 : PRESSED = 9 : KEY = 10 : PAUSE = ZONE + KEY\nPRINT WRAP : PRINT WRAP; CENTER : PRINT WRAP, CENTER : PRINT WRAP + 1\nIF KEY = 5 AND PAUSE THEN PRINT SELECT; CASE; ENUM; CHARSET; PRESSED")]
    [InlineData("DIM KEY(5) AS BYTE, ZONE(3, 3) AS BYTE, PRESSED(2) AS BYTE, PAUSE(3)\nKEY(1) = 2 : ZONE(1, 2) = KEY(1) : PRESSED(2) = ZONE(1, 2) : PAUSE(1) = 5 : PRINT PRESSED(1); PAUSE(1)")]
    [InlineData("KEY(1) = 2 : PRINT KEY(1)")]
    [InlineData("CONST KEY = 5, KEY$ = \"W\"\nPRINT KEY; KEY$")]
    [InlineData("pause: GOTO pause\nzone: GOSUB zone\nkey: RETURN\ncase: GOTO case")]
    public void TheWordsCanStillBeNames(string program) => Assert.Empty(Convert(program).Diagnostics.Select(d => $"{d.Line}:{d.Column} {d.Message}"));

    [Fact]
    public void AParameterCoversAVariableAndAConstant()
    {
        const string Program = "CONST N = 5\nDIM S AS BYTE\nSHOW_IT S\nS = N\nEND\nSUB SHOW_IT(N AS BYTE)\nBORDER N\nEND SUB";
        Assert.Equal("lda arg_show_it_n|sta VIC_BORDER_COLOR", Code(Program, 7));
        Assert.Equal("lda #5|sta var_s", Code(Program, 4));
    }

    [Fact]
    public void AnEnumNumbersItsNames()
    {
        Assert.Equal("lda #0|sta VIC_BORDER_COLOR|lda #2|sta VIC_BORDER_COLOR|lda #9|sta VIC_BORDER_COLOR|lda #10|sta VIC_BORDER_COLOR",
            Code("ENUM A, B, C\nENUM 8, D, E : ENUM E + 1, F\nBORDER A : BORDER C : BORDER E : BORDER F", 3));
    }
}
