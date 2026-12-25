using KickStudio.Core.Basic;
using KickStudio.Core.Build;
using KickStudio.Core.Languages;
using KickStudio.Core.Projects;

namespace KickStudio.Core.Tests;

public class BasicProgramTests
{
    /// <summary>The bytes of the first line, after its link and number and without the closing 0.</summary>
    private static byte[] FirstLine(string source)
    {
        var program = BasicProgram.Parse(source);
        Assert.DoesNotContain(program.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        var end = Array.IndexOf(program.Prg, (byte)0, 6);
        return program.Prg[6..end];
    }

    private static Diagnostic Only(string source) => Assert.Single(BasicProgram.Parse(source).Diagnostics);

    [Fact]
    public void KeywordTableMatchesTheRom()
    {
        Assert.Equal(76, BasicKeywords.All.Length);
        Assert.Equal("PRINT", BasicKeywords.Name(0x99));
        Assert.Equal("=", BasicKeywords.Name(0xb2));
        Assert.Equal("MID$", BasicKeywords.Name(0xca));
        Assert.Equal("GO", BasicKeywords.Name(0xcb));
    }

    [Fact]
    public void ProgramsHaveLinksNumbersAndAnEnd()
    {
        var prg = BasicProgram.Parse("20 END\n10 PRINT\n").Prg;
        Assert.Equal(new byte[] { 0x01, 0x08, 0x07, 0x08, 10, 0, 0x99, 0, 0x0d, 0x08, 20, 0, 0x80, 0, 0, 0 }, prg);
    }

    [Theory]
    [InlineData("10 FORI=0TO7", new byte[] { 0x81, 0x49, 0xb2, 0x30, 0xa4, 0x37 })]
    [InlineData("10 ?\"PRINT\"", new byte[] { 0x99, 0x22, 0x50, 0x52, 0x49, 0x4e, 0x54, 0x22 })]
    [InlineData("10 DATA TO:END", new byte[] { 0x83, 0x20, 0x54, 0x4f, 0x3a, 0x80 })]
    [InlineData("10 REM TO:END", new byte[] { 0x8f, 0x20, 0x54, 0x4f, 0x3a, 0x45, 0x4e, 0x44 })]
    [InlineData("10 pO1,2", new byte[] { 0x97, 0x31, 0x2c, 0x32 })]
    [InlineData("10 print\"aA\"", new byte[] { 0x99, 0x22, 0x41, 0xc1, 0x22 })]
    [InlineData("10 PRINT\"{clr}{2 down}{red*2}{$93}{147}{shift-a}{cbm-a}\"", new byte[] { 0x99, 0x22, 0x93, 0x11, 0x11, 0x1c, 0x1c, 0x93, 0x93, 0xc1, 0xb0, 0x22 })]
    public void LinesTokenizeAsOnAC64(string source, byte[] expected) => Assert.Equal(expected, FirstLine(source));

    [Theory]
    [InlineData("PRINT", "starts with a line number", 1)]
    [InlineData("70000 PRINT", "63999", 1)]
    [InlineData("10 PRINT\n10 END", "already used on row 1", 2)]
    [InlineData("10 PRINT \"{nope}\"", "{nope} is not a known key", 1)]
    [InlineData("10 PRINT (1+2", "closing )", 1)]
    [InlineData("10 PRINT 1)", "too many", 1)]
    [InlineData("10 IF A=1 PRINT", "THEN", 1)]
    [InlineData("10 HELLO", "HELLO is not a BASIC V2 command", 1)]
    [InlineData("10 SCORE=0", "contains the keyword OR", 1)]
    [InlineData("10 IF A THEN HELLO", "HELLO is not", 1)]
    public void MistakesAreErrorsOnTheirLine(string source, string message, int line)
    {
        var problem = Only(source);
        Assert.Equal(DiagnosticSeverity.Error, problem.Severity);
        Assert.Contains(message, problem.Message);
        Assert.Equal(line, problem.Line);
    }

    [Theory]
    [InlineData("10 GOTO 20", "no line 20")]
    [InlineData("10 ON A GOSUB 10,30", "no line 30")]
    [InlineData("10 GO TO 40", "no line 40")]
    [InlineData("10 IF A THEN 50", "no line 50")]
    [InlineData("20 END\n10 END", "comes after line 20")]
    [InlineData("10 COUNT=1:COINS=2", "same variable")]
    public void DoubtfulLinesAreWarnings(string source, string message)
    {
        var problem = Only(source);
        Assert.Equal(DiagnosticSeverity.Warning, problem.Severity);
        Assert.Contains(message, problem.Message);
    }

    [Theory]
    [InlineData("10 A=1:A$=\"1\":A%=1:A(1)=1:LET B=2")]
    [InlineData("10 FOR I=1 TO 2:NEXT:PRINT TAB(3);SPC(2);\"(\"")]
    [InlineData("10 IF A=1 THEN PRINT \"X\":GOTO 10")]
    [InlineData("10 IF A GOTO 10")]
    [InlineData("10 DEF FNA(X)=X*π:REM {anything} (")]
    [InlineData("10 GET A$:GET#1,A$:INPUT#1,B$:PRINT#1,B$;")]
    [InlineData("10 DATA \"A:B\",(,{red}:READ X$")]
    public void GoodLinesHaveNoProblems(string source) => Assert.Empty(BasicProgram.Parse(source).Diagnostics);

    [Fact]
    public async Task ProjectsBuildWithoutKickAssembler()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-basic-").FullName;
        try
        {
            var project = KickProject.Create(dir, "hello", ProjectLanguage.BasicV2);
            Assert.EndsWith("main.bas", project.EntryPath);
            Assert.False(project.Language.UsesKickAssembler);

            var check = await new BasicBuilder().BuildAsync(project, BuildMode.Check, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Empty(check.Diagnostics);
            Assert.False(File.Exists(project.ProgramPath));

            project.Manifest.Target.Format = OutputFormat.D64;
            var result = await new BasicBuilder().BuildAsync(project, cancellationToken: TestContext.Current.CancellationToken);
            Assert.True(result.Success);
            Assert.True(File.Exists(project.ProgramPath));
            Assert.True(File.Exists(project.DiskImagePath));
            Assert.Equal(0x0801, Assert.Single(result.MemoryBlocks).Start);

            project.Manifest.Target.Format = OutputFormat.Crt;
            Assert.False((await new BasicBuilder().BuildAsync(project, cancellationToken: TestContext.Current.CancellationToken)).Success);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task UnsavedTextIsWhatGetsChecked()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-basic-").FullName;
        try
        {
            var project = KickProject.Create(dir, "hello", ProjectLanguage.BasicV2);
            var scratch = Path.Combine(dir, "scratch.bas");
            File.WriteAllText(scratch, "10 NOPE");
            var result = await new BasicBuilder().BuildAsync(project, BuildMode.Check, new Dictionary<string, string> { [project.EntryPath] = scratch }, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(project.EntryPath, Assert.Single(result.Diagnostics).FilePath);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
