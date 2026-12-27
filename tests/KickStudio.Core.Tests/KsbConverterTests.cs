using KickStudio.Core.Basic;
using KickStudio.Core.Build;
using KickStudio.Core.Debugging;
using KickStudio.Core.Languages;
using KickStudio.Core.Projects;

namespace KickStudio.Core.Tests;

public sealed class KsbConverterTests
{
    private static KsbConverter.Result Convert(string text) => KsbConverter.Convert(text, "/game/src/main.ksb");

    /// <summary>The instructions made from one line of a program.</summary>
    private static string[] Code(string text, int line)
    {
        var result = Convert(text);
        Assert.Empty(result.Diagnostics);
        return [.. result.Output!.Text.Split('\n').Zip(result.Output.Lines).Where(l => l.Second.Line == line).Select(l => l.First.Trim())];
    }

    [Theory]
    [InlineData("X = X + 1", "inc var_x")]
    [InlineData("X = Y", "lda var_y|sta var_x")]
    [InlineData("X = Y + 3", "lda var_y|clc|adc #3|sta var_x")]
    [InlineData("X = (X + Y) / 2", "lda var_x|ldx #0|clc|adc var_y|bcc !+|inx|!:|stx rt_t|lsr rt_t|ror|ldx rt_t|sta var_x")]
    [InlineData("S = S + 1", "inc var_s|bne !+|inc var_s + 1|!:")]
    [InlineData("S = X * 40", "lda var_x|ldx #0|stx rt_t|sta rt_a|stx rt_a + 1|asl|rol rt_t|asl|rol rt_t|clc|adc rt_a|bcc !+|inc rt_t|!:|asl|rol rt_t|asl|rol rt_t|asl|rol rt_t|ldx rt_t|sta var_s|stx var_s + 1")]
    [InlineData("A(X) = Y", "lda var_y|ldy var_x|sta var_a, y")]
    [InlineData("A(2) = 7", "lda #7|sta var_a + 2")]
    [InlineData("W(X) = S", "lda var_s|ldx var_s + 1|ldy var_x|sta var_w_lo, y|txa|sta var_w_hi, y")]
    [InlineData("POKE $D020, X", "lda var_x|sta VIC_BORDER_COLOR")]
    [InlineData("POKE 1024 + X, 1", "lda #1|ldy var_x|sta $0400, y")]
    [InlineData("POKE vic_border_color, PEEK(VIC_RASTER)", "lda VIC_RASTER|sta VIC_BORDER_COLOR")]
    [InlineData("POKE SID_V1_FREQ_LO + 7, 1", "lda #1|sta SID_V2_FREQ_LO")]
    [InlineData("SYS KERNAL_CHROUT", "jsr $ffd2")]
    [InlineData("S = VIC_COLOR_RAM", "lda #0|ldx #216|sta var_s|stx var_s + 1")]
    [InlineData("poke 53280, peek(2) and 15", "lda $0002|and #15|sta VIC_BORDER_COLOR")]
    public void ShortStatementsBecomeShortCode(string statement, string code) =>
        Assert.Equal(code, string.Join('|', Code($"DIM X, Y AS BYTE, S AS WORD, D AS INTEGER, A(9) AS BYTE, W(9) AS WORD\n{statement}", 2)));

    [Fact]
    public void HardwareNamesAreFixedNumbers()
    {
        Assert.Equal(["lda #0", "sta SID_V2_FREQ_LO"], Code("CONST VOICE = SID_V1_FREQ_LO + 7\nPOKE VOICE, 0", 2));
        Assert.Contains(".word 53280", Convert("DIM W AS WORD\nREAD W\nDATA VIC_BORDER_COLOR").Output!.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void TheProgramsOwnNamesWinFromTheHardware()
    {
        Assert.Equal(["inc var_vic_raster"], Code("DIM VIC_RASTER AS BYTE\nVIC_RASTER = VIC_RASTER + 1", 2));
        Assert.Equal(["lda #1", "sta VIC_BG_COLOR0"], Code("CONST VIC_BORDER_COLOR = $D021\nPOKE VIC_BORDER_COLOR, 1", 2));
    }

    [Fact]
    public void ConditionsBranchDirectly()
    {
        const string program = "DIM X AS BYTE\nplay:\nIF X > 5 AND X <> 9 THEN GOTO play\nIF X = 0 THEN X = 4";
        Assert.Equal(["lda var_x", "cmp #6", "bcc line_3_skip1", "lda var_x", "cmp #9", "bne lbl_play", "line_3_skip1:"], Code(program, 3));
        Assert.Equal(["lda var_x", "bne line_4_else2", "lda #4", "sta var_x", "line_4_else2:"], Code(program, 4));
    }

    [Fact]
    public void FarBranchesGoAroundAJump()
    {
        var program = "DIM X AS BYTE\nIF X THEN\n" + string.Concat(Enumerable.Repeat("POKE $D020, 1\n", 40)) + "END IF";
        Assert.Equal(["lda var_x", "bne !+", "jmp line_2_else1", "!:"], Code(program, 2));
    }

    [Fact]
    public void LoopsTestBeforeTheyStepSoAByteCanReach255()
    {
        const string program = "DIM I AS BYTE\nFOR I = 0 TO 255\nPOKE 1024 + I, I\nNEXT";
        Assert.Equal(["lda var_i", "cmp #255", "bcs line_4_done2", "inc var_i", "jmp line_2_for1", "line_4_done2:"], Code(program, 4));
    }

    [Fact]
    public void AsmBlocksPassThroughWithTheirLineNumbers()
    {
        var output = Convert("DIM X AS BYTE\nASM\n    lda #5 // five\n      sta var_x\nEND ASM\nX = 1").Output!;
        var lines = output.Text.Split('\n');
        var index = Array.IndexOf(lines, "    lda #5 // five");
        Assert.Equal(new KsbLineSource(3, true), output.Lines[index]);
        Assert.Equal("      sta var_x", lines[index + 1]);
        Assert.Equal(new KsbLineSource(4, true), output.Lines[index + 1]);
    }

    [Theory]
    [InlineData("A$ = 1", "1:6", "needs text")]
    [InlineData("D% = \"A\"", "1:6", "needs a number")]
    [InlineData("D% = 70000", "1:6", "fit in 16 bits")]
    [InlineData("X = 1E39", "1:5", "too big")]
    [InlineData("X = 2 ^ 200", "1:5", "too big")]
    [InlineData("X = SQR(-1)", "1:9", "zero or more")]
    [InlineData("PRINT \"A\" + 1", "1:13", "STR$ makes text")]
    [InlineData("A$ = \"A\" * 2", "1:12", "text and a number")]
    [InlineData("IF A$ - B$ THEN END", "1:4", "needs numbers")]
    [InlineData("DIM A$ AS BYTE", "1:5", "takes no type")]
    [InlineData("CONST A = \"X\"", "1:7", "ends with $")]
    [InlineData("DIM B AS BYTE\nFOR B = 0 TO 5 STEP 0.5 : NEXT", "2:21", "whole number")]
    [InlineData("FOR A$ = 1 TO 2 : NEXT", "1:5", "not a text")]
    [InlineData("X = FNA(1)", "1:5", "no function FN A")]
    [InlineData("DEF FNA(X) = FNA(X) + 1", "1:14", "can't use itself")]
    [InlineData("DEF FNA(X) = 1\nDEF FN A(Y) = 2", "2:5", "already")]
    [InlineData("TI = 5", "1:1", "TI$")]
    [InlineData("A$ = MID$(B$, 0)", "1:15", "number 1")]
    [InlineData("PRINT#1, TAB(5)", "1:10", "only works on the screen")]
    [InlineData("SAVE \"GAME\", 8", "1:1", "first address")]
    [InlineData("VERIFY \"A\"", "1:1", "doesn't work in .ksb files")]
    [InlineData("GOTO nowhere", "1:6", "no label NOWHERE")]
    [InlineData("GOTO 100", "1:6", "no line 100")]
    [InlineData("a:\na:", "2:1", "already, on line 1")]
    [InlineData("NEXT", "1:1", "NEXT without FOR")]
    [InlineData("FOR I% = 1 TO 5", "1:1", "FOR has no NEXT")]
    [InlineData("FOR I% = 1 TO 5\nNEXT J%", "2:6", "NEXT I%")]
    [InlineData("WHILE D% < 5\nNEXT", "2:1", "NEXT without FOR")]
    [InlineData("FOR I% = 1 TO 5\nWHILE D% < 5\nNEXT", "3:1", "The WHILE on line 2 needs its WEND")]
    [InlineData("FOR I% = 1 TO 5\nIF I% = 3 THEN NEXT", "2:16", "inside a one-line IF")]
    [InlineData("IF D% = 1 THEN\nD% = 2", "1:1", "IF has no END IF")]
    [InlineData("END IF", "1:1", "END IF without IF")]
    [InlineData("ELSE", "1:1", "ELSE without IF")]
    [InlineData("ASM\nnop", "1:1", "no END ASM")]
    [InlineData("DIM I AS BYTE\nFOR I = 0 TO 300 : NEXT", "2:14", "can't get to 300")]
    [InlineData("DIM A(3) AS BYTE\nA(4) = 1", "2:3", "goes from 0 to 3")]
    [InlineData("DIM A(3) AS BYTE\nA = 1", "2:1", "needs an index")]
    [InlineData("X(11) = 1", "1:3", "goes from 0 to 10")]
    [InlineData("CONST N = 1\nN = 2", "2:1", "is a constant")]
    [InlineData("VIC_BORDER_COLOR = 2", "1:1", "write POKE VIC_BORDER_COLOR, value")]
    [InlineData("SAVE GAME VIC_RASTER", "1:11", "nothing to save")]
    [InlineData("CONST N = D%", "1:11", "needs a fixed value")]
    [InlineData("DIM A(D%) AS BYTE", "1:7", "fixed number")]
    [InlineData("D% = D% / 0", "1:6", "divides by zero")]
    [InlineData("LIST", "1:1", "Use a .bas file")]
    [InlineData("jump", "1:1", "GOTO JUMP")]
    [InlineData("D% = (1 + 2", "1:12", ") is missing")]
    [InlineData("D% = 1 2", "1:8", "didn't expect '2'")]
    [InlineData("READ D%", "1:1", "READ needs DATA")]
    [InlineData("DATA 1\na:\nRESTORE a", "3:9", "no DATA after a")]
    [InlineData("PRINT \"{hello}\"", "1:8", "not a known key")]
    public void MistakesShowWhereTheyAre(string program, string place, string message)
    {
        var result = Convert(program);
        Assert.Null(result.Output);
        var error = Assert.Single(result.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal(place, $"{error.Line}:{error.Column}");
        Assert.Contains(message, error.Message);
    }

    [Theory]
    [InlineData("IF X < 0 THEN END", "never true. The left side goes from 0 to 255")]
    [InlineData("IF X <= 255 THEN END", "always true")]
    [InlineData("X = 300", "X is a BYTE, so it becomes 44")]
    [InlineData("X = -1", "it becomes 255")]
    [InlineData("D% = 40000", "D% is an INTEGER, so it becomes -25536")]
    [InlineData("POKE 1024, 256", "it becomes 0")]
    public void SuspiciousNumbersGetAWarning(string statement, string message)
    {
        var result = Convert("DIM X AS BYTE\n" + statement);
        Assert.NotNull(result.Output);
        var warning = Assert.Single(result.Diagnostics);
        Assert.Equal((DiagnosticSeverity.Warning, 2), (warning.Severity, warning.Line));
        Assert.Contains(message, warning.Message);
    }

    [Theory]
    [InlineData("SCORE = 1 : PRINT SCROE", "1:19", "Nothing gives SCROE a value, so it is always 0")]
    [InlineData("PRINT N$", "1:7", "always an empty text")]
    public void NamesThatNeverGetAValueGetAWarning(string program, string place, string message)
    {
        var warning = Assert.Single(Convert(program).Diagnostics);
        Assert.Equal(DiagnosticSeverity.Warning, warning.Severity);
        Assert.Equal(place, $"{warning.Line}:{warning.Column}");
        Assert.Contains(message, warning.Message);
    }

    [Theory]
    [InlineData("X = Y", "lda #<(var_y)|ldy #>(var_y)|jsr rt_num_load|lda #<(var_x)|ldy #>(var_x)|jsr rt_num_store")]
    [InlineData("B = Y", "lda #<(var_y)|ldy #>(var_y)|jsr rt_num_load|jsr rt_num_whole|sta var_b")]
    [InlineData("B = 10 / 4 * 4", "lda #10|sta var_b")]
    [InlineData("IF Y THEN B = 1", "lda var_y|beq line_2_else1|lda #1|sta var_b|line_2_else1:")]
    [InlineData("A$ = \"HI\" + CHR$(33)", "lda #<(var_a_text)|ldy #>(var_a_text)|sta rt_ptr|sty rt_ptr + 1|lda #<string_1|ldy #>string_1|jsr rt_text_set")]
    public void DecimalsAndTextCallTheRuntime(string statement, string code) =>
        Assert.Equal(code, string.Join('|', Code($"DIM X, Y : DIM B AS BYTE, A$\n{statement}\nY = 1", 2)));

    [Theory]
    [InlineData(1, "$81, $00, $00, $00, $00")]
    [InlineData(-1.5, "$81, $c0, $00, $00, $00")]
    [InlineData(0.1, "$7d, $4c, $cc, $cc, $cd")]
    [InlineData(1e10, "$a2, $15, $02, $f9, $00")]
    public void DecimalConstantsUseTheFormatOfTheC64(double value, string bytes)
    {
        var program = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"X = {value:0.0}");
        Assert.Contains($"number_1: .byte {bytes} ", Convert(program).Output!.Text);
    }

    [Theory]
    [InlineData("DATA 1, 2, 255", ".byte 1, 2, 255")]
    [InlineData("DATA 1, -2", ".word 1, 65534")]
    [InlineData("DATA 1, 1.5", ".byte 129, 0, 0, 0, 0, 129, 64, 0, 0, 0")]
    [InlineData("DATA 1, RED", ".byte 1, 49")]
    [InlineData("DATA TWO WORDS , \"A, B\"", ".byte 9, 84, 87, 79, 32, 87, 79, 82, 68, 83")]
    public void DataTakesTheSmallestFormThatFits(string data, string bytes) =>
        Assert.Contains("        " + bytes + "\n", Convert("READ X\n" + data).Output!.Text);

    [Fact]
    public void ProblemsAfterAMistakeStillShow() =>
        Assert.Equal([1, 3], Convert("GOTO 5\nPRINT 1\nA$ = 2").Diagnostics.Select(d => d.Line));

    [Fact]
    public void KickMessagesMoveToTheirLine()
    {
        KsbLineSource[] lines = [default, new(4, false), new(7, true)];
        Diagnostic At(int line) => KsbBuilder.ToSource(new Diagnostic(DiagnosticSeverity.Error, "m", "/p/build/basic/main.asm", line, 5, line, 9), "/p/build/basic/main.asm", "/p/src/main.ksb", lines);

        Assert.Equal(("/p/src/main.ksb", 1, 1), (At(1).FilePath, At(1).Line, At(1).Column));
        Assert.Equal((4, 1), (At(2).Line, At(2).Column));
        Assert.Equal((7, 5, 7, 9), (At(3).Line, At(3).Column, At(3).EndLine, At(3).EndColumn));
        var elsewhere = new Diagnostic(DiagnosticSeverity.Error, "m", "/p/src/other.asm", 1, 5, 1, 9);
        Assert.Same(elsewhere, KsbBuilder.ToSource(elsewhere, "/p/build/basic/main.asm", "/p/src/main.ksb", lines));
    }

    [Fact]
    public void DebugInformationGoesByBasicLine()
    {
        var generated = Path.GetFullPath("/p/build/basic/main.asm");
        var source = Path.GetFullPath("/p/src/main.ksb");
        var info = DebugInfo.Parse($"""
            <C64debugger version="1.0">
            <Sources values="INDEX,FILE">
            0,{generated}
            </Sources>
            <Segment name="Default" dest="" values="START,END,FILE_IDX,LINE1,COL1,LINE2,COL2">
            <Block name="Main">
            $0810,$0811,0,1,1,1,2
            $0812,$0814,0,2,1,2,2
            $0815,$0817,0,3,1,3,2
            $0818,$081a,0,4,1,4,2
            $081b,$081d,0,2,1,2,2
            </Block>
            </Segment>
            </C64debugger>
            """).WithSourceLines(generated, [new(source, 5), new(source, 5), null, new(source, 6)]);

        Assert.True(info.StepsByLine);
        Assert.Equal([0x0810, 0x081b], info.FindAddresses(source, 5));
        Assert.Equal(new SourceLocation(source, 5), info.FindLocation(0x0813));
        Assert.Null(info.FindLocation(0x0816));
        Assert.Empty(info.FindAddresses(source, 7, ["", "", "", "", "", "", "play()"]));
        Assert.Equal([((ushort)0x0818, (ushort)0x081d, 0)], info.CodeOutsideLine(0x0812));
    }

    [Fact]
    public void KsbFilesPickKickStudioBasic()
    {
        Assert.Same(ProjectLanguage.KickStudioBasic, ProjectLanguage.ForFile("src/main.ksb"));
        Assert.Empty(Convert(ProjectLanguage.KickStudioBasic.StarterProgram).Diagnostics);
        Assert.True(ProjectFiles.IsCode("src/main.ksb"));
        Assert.False(ProjectFiles.IsSource("src/main.ksb"));
    }
}
