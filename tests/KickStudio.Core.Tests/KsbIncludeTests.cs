using KickStudio.Core.Basic;
using KickStudio.Core.Build;
using KickStudio.Core.Languages;
using KickStudio.Core.Projects;
using KickStudio.Core.Tools;

namespace KickStudio.Core.Tests;

/// <summary>Programs of several .ksb files, put together with INCLUDE.</summary>
public sealed class KsbIncludeTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kickstudio-include-").FullName;
    private readonly KickProject _project;

    public KsbIncludeTests() => _project = KickProject.Create(_dir, "demo", ProjectLanguage.KickStudioBasic);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Source(string name, string text)
    {
        var path = Path.Combine(Path.GetDirectoryName(_project.EntryPath)!, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private KsbConverter.Result Convert(string main)
    {
        File.WriteAllText(_project.EntryPath, main);
        return KsbConverter.Convert(_project);
    }

    private IEnumerable<string> Problems(string main) =>
        Convert(main).Diagnostics.Select(d => $"{Path.GetFileName(d.FilePath)}:{d.Line}:{d.Column} {d.Message}");

    [Fact]
    public void NamesAreShared()
    {
        var enemies = Source("enemies.ksb", "CONST MOST = 5\nmove:\n  COUNT = COUNT + 1\n  RETURN\n");
        var result = Convert("DIM COUNT AS BYTE\nIF COUNT < MOST THEN GOSUB move\nEND\n10 include \"ENEMIES.ksb\" ' the enemies".Replace("ENEMIES", "enemies"));

        Assert.Empty(result.Diagnostics);
        Assert.Equal([_project.EntryPath, enemies], result.Output!.Files);
        var lines = result.Output.Text.Split('\n').Zip(result.Output.Lines).ToList();
        Assert.Contains(lines, l => l.First.Contains("inc var_count") && l.Second == new KsbLineSource(3, false) { File = enemies });
        Assert.Contains(lines, l => l.Second is { Line: 2, File: null });
        Assert.Contains("// ----- enemies.ksb -----", result.Output.Text);
    }

    [Fact]
    public void AFileIsInTheProgramOnce()
    {
        Source("a.ksb", "INCLUDE \"b.ksb\"\nINCLUDE \"main.ksb\"\na: RETURN");
        Source("b.ksb", "INCLUDE \"a.ksb\"\nb: RETURN");
        Assert.Empty(Problems("INCLUDE \"a.ksb\"\nINCLUDE \"b.ksb\"\nGOSUB a : GOSUB b"));
    }

    [Fact]
    public void FilesAreFoundByFolder()
    {
        Source(Path.Combine("lib", "a.ksb"), "INCLUDE \"b.ksb\"");
        Source(Path.Combine("lib", "b.ksb"), "B = 1 : PRINT B");
        Directory.CreateDirectory(Path.Combine(_dir, "shared"));
        File.WriteAllText(Path.Combine(_dir, "shared", "c.ksb"), "C = 1 : PRINT C");
        File.WriteAllText(Path.Combine(_dir, "d.ksb"), "D = 1 : PRINT D");
        _project.Manifest.LibraryDirectories.Add("shared");

        var result = Convert("INCLUDE \"lib\\a.ksb\"\nINCLUDE \"c.ksb\"\nINCLUDE \"d.ksb\"");
        Assert.Empty(result.Diagnostics);
        Assert.Equal(["main.ksb", "a.ksb", "b.ksb", "c.ksb", "d.ksb"], result.Output!.Files.Select(Path.GetFileName));
    }

    [Fact]
    public void MistakesShowInTheirFile()
    {
        Source("enemies.ksb", "PRINT 1\nmove: GOTO nowhere\n  X = = 2\n");
        var problems = Problems("move: PRINT 1\nINCLUDE \"enemies.ksb\"\nGOTO nothing").ToList();
        Assert.Equal(4, problems.Count);
        Assert.Contains(problems, p => p.StartsWith("enemies.ksb:2:1 There is a label MOVE already, on line 1 of main.ksb.", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.StartsWith("enemies.ksb:2:12 ", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.StartsWith("enemies.ksb:3:7 ", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.StartsWith("main.ksb:3:6 ", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("PRINT 1\nINCLUDE \"no.ksb\"", "main.ksb:2:9 There is no file no.ksb.")]
    [InlineData("INCLUDE \"fast.asm\"", "main.ksb:1:9 INCLUDE is for .ksb files. For Kick Assembler source, write #import \"fast.asm\" in an ASM block.")]
    [InlineData("INCLUDE \"\"", "main.ksb:1:9 INCLUDE needs the name of a file")]
    [InlineData("INCLUDE enemies", "main.ksb:1:1 INCLUDE needs a line of its own")]
    [InlineData("PRINT 1 : INCLUDE \"no.ksb\"", "main.ksb:1:11 INCLUDE needs a line of its own")]
    public void WhatCannotBeIncludedIsExplained(string main, string message) =>
        Assert.StartsWith(message, Assert.Single(Problems(main)));

    [Fact]
    public void IncludeInTextCommentsAndAssemblyIsLeftAlone() =>
        Assert.Empty(Problems("' INCLUDE \"no.ksb\"\nPRINT \"INCLUDE \"\nASM\n// a comment\ninclude \"no.ksb\"\nEND ASM"));

    [Fact]
    public void UnsavedTextIsUsed()
    {
        var other = Source("other.ksb", "PRINT NOTHING(1");
        var unsaved = Path.Combine(_dir, "unsaved.tmp");
        File.WriteAllText(unsaved, "PRINT 1");
        Assert.Single(Problems("INCLUDE \"other.ksb\""));
        Assert.Empty(KsbConverter.Convert(_project, new Dictionary<string, string> { [other] = unsaved }).Diagnostics);
    }

    [Fact]
    public void RenamingAFileFixesIncludes()
    {
        var enemies = Source(Path.Combine("lib", "enemies.ksb"), "PRINT 1");
        var user = Source(Path.Combine("lib", "user.ksb"), "10 include \"enemies.ksb\"\nASM\n#import \"fast.asm\"\nEND ASM");
        File.WriteAllText(_project.EntryPath, "INCLUDE \"lib/enemies.ksb\" ' enemies\nPRINT \"enemies.ksb\"");

        Assert.Equal(2, ProjectFiles.FindReferences(_project, enemies).Imports.Count);
        ProjectFiles.Rename(_project, enemies, Path.Combine(Path.GetDirectoryName(enemies)!, "foes.ksb"), updateReferences: true);
        Assert.Equal("INCLUDE \"lib/foes.ksb\" ' enemies\nPRINT \"enemies.ksb\"", File.ReadAllText(_project.EntryPath));
        Assert.StartsWith("10 include \"foes.ksb\"", File.ReadAllText(user));

        var fast = Source(Path.Combine("lib", "fast.asm"), "nop");
        ProjectFiles.Rename(_project, fast, Path.Combine(Path.GetDirectoryName(fast)!, "quick.asm"), updateReferences: true);
        Assert.Contains("#import \"quick.asm\"", File.ReadAllText(user));
    }

    [Fact]
    public async Task IncludedFilesBuildAndDebug()
    {
        var jar = Environment.GetEnvironmentVariable("KICKASS_JAR");
        var java = JavaLocator.Find();
        Assert.SkipWhen(string.IsNullOrEmpty(jar) || java is null, "Set KICKASS_JAR to run this test.");
        var ct = TestContext.Current.CancellationToken;
        var builder = new KsbBuilder(new KickAssemblerRunner(java!, jar!));
        Source(Path.Combine("lib", "fast.asm"), ".macro Flash() { inc $d020 }");
        var other = Source(Path.Combine("lib", "other.ksb"), "flash:\n  N = N + 1\n  ASM\n    #import \"fast.asm\"\n    lda #1\n    Flash()\n  END ASM\n  RETURN\n");
        File.WriteAllText(_project.EntryPath, "DIM N AS BYTE\nGOSUB flash\nEND\nINCLUDE \"lib/other.ksb\"\n");

        var build = await builder.BuildAsync(_project, cancellationToken: ct);
        Assert.True(build.Success, string.Join('\n', build.Diagnostics) + build.Output);
        Assert.Empty(build.Diagnostics);
        var info = _project.Language.LoadDebugInfo(_project);
        var add = Assert.Single(info.FindAddresses(other, 2));
        Assert.Equal(new(other, 2), info.FindLocation(add));
        Assert.Single(info.FindAddresses(other, 5));
        Assert.Single(info.FindAddresses(_project.EntryPath, 2));
        Assert.Empty(info.FindAddresses(_project.EntryPath, 5));

        // A mistake only Kick Assembler finds.
        File.WriteAllText(other, File.ReadAllText(other).Replace("lda #1", "lda #nothing"));
        build = await builder.BuildAsync(_project, cancellationToken: ct);
        Assert.False(build.Success);
        Assert.Contains(build.Diagnostics, d => d.FilePath == other && d.Line == 5);
    }
}
