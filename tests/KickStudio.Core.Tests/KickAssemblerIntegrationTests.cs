using KickStudio.Core.Build;
using KickStudio.Core.Projects;
using KickStudio.Core.Sound;
using KickStudio.Core.Tools;

namespace KickStudio.Core.Tests;

/// <summary>
/// End-to-end builds with a real Kick Assembler. Set KICKASS_JAR to the path of KickAss.jar to run
/// them; they are skipped otherwise (Kick Assembler is not redistributed with KickStudio).
/// </summary>
public sealed class KickAssemblerIntegrationTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kickstudio-e2e-").FullName;

    private static string? Jar => Environment.GetEnvironmentVariable("KICKASS_JAR") is { Length: > 0 } p && File.Exists(p) ? p : null;

    private static string? Java => JavaLocator.Find();

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private (KickProject Project, string Java, string Jar) Setup()
    {
        Assert.SkipWhen(Jar is null || Java is null, "Set KICKASS_JAR (and have Java installed) to run Kick Assembler integration tests.");
        return (KickProject.Create(_dir, "e2e"), Java!, Jar!);
    }

    [Fact]
    public async Task StarterProjectBuildsWithMemoryMapAndViceSymbols()
    {
        var (project, java, jar) = Setup();
        var result = await new KickAssemblerRunner(java, jar).BuildAsync(project, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Output);
        Assert.True(File.Exists(project.ProgramPath));
        Assert.True(File.Exists(project.ViceSymbolsPath), "VICE label file missing: " + project.ViceSymbolsPath);
        Assert.Contains(result.MemoryBlocks, b => b.Name == "Main" && b.Start == 0x0810);
        Assert.Contains("VIC_BORDER_COLOR", File.ReadAllText(project.ViceSymbolsPath));
    }

    [Theory]
    [InlineData("sample-game")]
    [InlineData("scroll-sample")]
    [InlineData("sprite-swarm")]
    public async Task ExampleProjectsBuild(string name)
    {
        Assert.SkipWhen(Jar is null || Java is null, "Set KICKASS_JAR (and have Java installed) to run Kick Assembler integration tests.");
        var dir = Path.Combine(_dir, name);
        ExampleProjectTests.Copy(Path.Combine(ExampleProjectTests.FindExamples(), name), dir);
        var project = KickProject.Load(dir);

        var result = await new KickAssemblerRunner(Java!, Jar!).BuildAsync(project, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Output);
    }

    [Fact]
    public async Task ProgramsLeftOffTheDiskAreWarningsUntilTheyAreListed()
    {
        var (project, java, jar) = Setup();
        project.Manifest.Target.Format = OutputFormat.D64;
        Song.CreateDefault().Save(Path.Combine(_dir, "assets", "title.song.json"));
        Song.CreateDefault().Save(Path.Combine(_dir, "assets", "boss.song.json"));
        File.AppendAllText(project.EntryPath, """

            #import "title.song.asm"
            .segmentdef Level1 [start=$4000, outPrg="level1.prg"]
            .segment Level1
            .byte 1
            """);
        var runner = new KickAssemblerRunner(java, jar);

        // The title song is in memory with the program, so only the boss song needs the disk.
        var result = await runner.BuildAsync(project, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(result.Success, result.Output);
        Assert.Equal(["build/level1.prg", "build/gen/boss.prg"], result.Diagnostics.Select(d => d.MissingDiskFile));

        project.Manifest.Target.DiskFiles.AddRange(result.Diagnostics.Select(d => d.MissingDiskFile!));
        result = await runner.BuildAsync(project, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(result.Success, result.Output);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public async Task ErrorsMapToTheRightLineAndColumn()
    {
        var (project, java, jar) = Setup();
        File.WriteAllText(project.EntryPath, File.ReadAllText(project.EntryPath).Replace("jmp loop", "jmp lop"));

        var result = await new KickAssemblerRunner(java, jar).BuildAsync(project, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal(project.EntryPath, error.FilePath);
        var line = File.ReadAllLines(project.EntryPath)[error.Line - 1];
        Assert.Equal("lop", line.Substring(error.Column - 1, error.EndColumn - error.Column + 1));
    }

    [Fact]
    public async Task LiveCheckReportsErrorsInUnsavedBufferAgainstTheOriginalFile()
    {
        var (project, java, jar) = Setup();
        var temp = Path.Combine(_dir, "unsaved.asm");
        File.WriteAllText(temp, File.ReadAllText(project.EntryPath).Replace("jmp loop", "jmp lop"));

        var result = await new KickAssemblerRunner(java, jar).BuildAsync(
            project, BuildMode.Check, new Dictionary<string, string> { [project.EntryPath] = temp },
            cancellationToken: TestContext.Current.CancellationToken);

        var error = Assert.Single(result.Diagnostics);
        Assert.Equal(project.EntryPath, error.FilePath);
        Assert.False(File.Exists(project.ProgramPath), "A live check must not write the real program.");
    }

    [Fact]
    public async Task BuildServerGivesTheSameResultsAsAFreshProcess()
    {
        var (project, java, jar) = Setup();
        using var server = await KickAssemblerServer.TryStartAsync(java, jar, [], Path.Combine(_dir, "data"), TestContext.Current.CancellationToken);
        Assert.NotNull(server);
        var runner = new KickAssemblerRunner(java, jar, server: server);

        var good = await runner.BuildAsync(project, cancellationToken: TestContext.Current.CancellationToken);
        File.WriteAllText(project.EntryPath, File.ReadAllText(project.EntryPath).Replace("jmp loop", "jmp lop"));
        var bad = await runner.BuildAsync(project, cancellationToken: TestContext.Current.CancellationToken);
        File.WriteAllText(project.EntryPath, File.ReadAllText(project.EntryPath).Replace("jmp lop", "jmp loop"));
        var goodAgain = await runner.BuildAsync(project, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(good.Success, good.Output);
        Assert.False(bad.Success);
        Assert.Single(bad.Diagnostics);
        Assert.True(goodAgain.Success, goodAgain.Output);
        Assert.NotEmpty(goodAgain.MemoryBlocks);
        Assert.True(server.IsAlive);
    }

    [Fact]
    public async Task SharedArchiveOptionsAreAcceptedByTheJvm()
    {
        var (project, java, jar) = Setup();
        var options = JavaOptions.ForShortRuns(JavaOptions.GetMajorVersion(java), jar, Path.Combine(_dir, "cds"));
        var result = await new KickAssemblerRunner(java, jar, options).BuildAsync(project, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(result.Success, result.Output);
    }
}
