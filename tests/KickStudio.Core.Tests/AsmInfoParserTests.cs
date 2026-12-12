using KickStudio.Core.AsmInfo;
using KickStudio.Core.Build;

namespace KickStudio.Core.Tests;

public class AsmInfoParserTests
{
    // Shaped like the examples in chapter 15 of the Kick Assembler 5.25 manual.
    private const string Sample = """
        [version]
        5.25
        [libraries]
        Math;constant;PI
        Math;function;abs;1
        [directives]
        .text;.text "hello";Dumps text bytes to memory.
        .by;.by $01,$02,$03;An alias for '.byte'; short form.
        [ppdirectives]
        #define;#define DEBUG;Defines a preprocessor symbol.
        [files]
        0;KickAss.jar:/include/autoinclude.asm
        1;src/main.asm
        2;C:\games\my;odd folder\lib.asm
        [syntax]
        symbolReference;38,8,38,17,1
        functionCall;41,8,41,18,1
        [errors]
        Error;41,2,41,7,1;Unknown preprocessor directive #defin
        Warning;3,1,3,4,2;Something; with a semicolon
        """;

    [Fact]
    public void ParsesAllSections()
    {
        var info = AsmInfoParser.Parse(Sample);

        Assert.Equal("5.25", info.Version);
        Assert.Equal(2, info.Libraries.Count);
        Assert.Equal(LibraryEntryKind.Function, info.Libraries[1].Kind);
        Assert.Equal(1, info.Libraries[1].ArgumentCount);
        Assert.Equal(2, info.Directives.Count);
        Assert.Equal("An alias for '.byte'; short form.", info.Directives[1].Description);
        Assert.Single(info.PreprocessorDirectives);
        Assert.Equal(3, info.Files.Count);
        Assert.Equal(2, info.Syntax.Count);
        Assert.Equal(new SourceRange(38, 8, 38, 17, 1), info.Syntax[0].Range);
    }

    [Fact]
    public void FilePathsMayContainSemicolons()
    {
        var info = AsmInfoParser.Parse(Sample);
        Assert.Equal(@"C:\games\my;odd folder\lib.asm", info.GetFilePath(2));
    }

    [Fact]
    public void ParsesErrorsWithSeverityAndMessage()
    {
        var info = AsmInfoParser.Parse(Sample);

        Assert.Equal(2, info.Errors.Count);
        var error = info.Errors[0];
        Assert.Equal(AsmInfoSeverity.Error, error.Severity);
        Assert.Equal(41, error.Range.StartLine);
        Assert.Equal(2, error.Range.StartColumn);
        Assert.Equal("Unknown preprocessor directive #defin", error.Message);
        Assert.Equal("Something; with a semicolon", info.Errors[1].Message);
        Assert.Equal(AsmInfoSeverity.Warning, info.Errors[1].Severity);
    }

    [Fact]
    public void HandlesWindowsLineEndingsAndBlankLines()
    {
        var info = AsmInfoParser.Parse("[errors]\r\n\r\nError;1,1,1,3,0;Bad\r\n");
        Assert.Single(info.Errors);
        Assert.Equal("Bad", info.Errors[0].Message);
    }

    [Fact]
    public void IgnoresMalformedLines()
    {
        var info = AsmInfoParser.Parse("[errors]\nError;not-a-range;oops\n[syntax]\nlabel\n");
        Assert.Empty(info.Errors);
        Assert.Empty(info.Syntax);
    }

    [Fact]
    public void DiagnosticsResolveRelativePathsAndKeepJarPaths()
    {
        var info = AsmInfoParser.Parse(Sample);
        var root = Path.Combine(Path.GetTempPath(), "proj");
        var diagnostics = Diagnostic.FromAsmInfo(info, root);

        Assert.Equal(Path.GetFullPath(Path.Combine(root, "src/main.asm")), diagnostics[0].FilePath);
        Assert.Equal(DiagnosticSeverity.Error, diagnostics[0].Severity);
        Assert.Equal((41, 2), (diagnostics[0].Line, diagnostics[0].Column));

        var jar = Diagnostic.FromAsmInfo(AsmInfoParser.Parse("[files]\n0;KickAss.jar:/include/autoinclude.asm\n[errors]\nError;1,1,1,2,0;x"), root);
        Assert.True(jar[0].IsInsideAssembler);
    }

    [Fact]
    public void DiagnosticsInReplacementFilesMapBackToTheOriginal()
    {
        var root = Path.Combine(Path.GetTempPath(), "proj");
        var original = Path.Combine(root, "src", "main.asm");
        var temp = Path.Combine(Path.GetTempPath(), "kickstudio-123.asm");
        var info = AsmInfoParser.Parse($"[files]\n0;{temp}\n[errors]\nError;3,5,3,8,0;Unknown symbol 'lop'");

        var mapped = Diagnostic.MapReplacedFiles(Diagnostic.FromAsmInfo(info, root), new Dictionary<string, string> { [original] = temp });

        Assert.Equal(original, mapped[0].FilePath);
    }
}
