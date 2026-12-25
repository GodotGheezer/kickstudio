using System.Net;
using System.Net.Sockets;
using KickStudio.Core.Basic;
using KickStudio.Core.Build;
using KickStudio.Core.Debugging;
using KickStudio.Core.Languages;
using KickStudio.Core.Projects;
using KickStudio.Core.Tools;

namespace KickStudio.Core.Tests;

/// <summary>Builds .ksb programs with a real Kick Assembler (KICKASS_JAR) and debugs one in a real VICE (VICE_PATH). Skipped otherwise.</summary>
public sealed class KsbIntegrationTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kickstudio-ksb-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
            // VICE may still hold a file for a moment.
        }
    }

    private (KickProject Project, KsbBuilder Builder) Create(string program)
    {
        var jar = Environment.GetEnvironmentVariable("KICKASS_JAR");
        var java = JavaLocator.Find();
        Assert.SkipWhen(string.IsNullOrEmpty(jar) || java is null, "Set KICKASS_JAR to run the Kick Assembler tests.");
        var project = KickProject.Create(_dir, "ksb", ProjectLanguage.KickStudioBasic);
        File.WriteAllText(project.EntryPath, program);
        return (project, new KsbBuilder(new KickAssemblerRunner(java!, jar!)));
    }

    [Fact]
    public async Task TheStarterProgramBuilds()
    {
        var (project, builder) = Create(KsbBuilder.StarterProgram);
        var result = await builder.BuildAsync(project, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(result.Success, result.Output);
        Assert.Empty(result.Diagnostics);
        Assert.True(File.Exists(project.ProgramPath));
        Assert.True(File.Exists(project.ViceSymbolsPath));
    }

    [Fact]
    public async Task EveryRoutineAssembles()
    {
        var (project, builder) = Create("""
            DIM B, C AS BYTE, S AS WORD, D AS INTEGER, L(300) AS BYTE, M(20, 20) AS WORD
            READ B, C, S, D : RESTORE more : READ L(S), M(B, C)
            B = B * C : B = B / C : S = S * D : S = S / 7 : D = D / 7 : D = ABS(D) + SGN(D)
            PRINT "A"; B, D; TAB(5); S; SPC(B); CHR$(C)
            ON B GOTO more, more : ON S GOSUB more
            SYS 65490 : SYS S : WAIT 53265, 128 : WAIT S, 1, 1
            S = PEEK(S) + PEEK(S + B) : POKE S, B : POKE S + D, L(S)
            END
            more: DATA 1, 2, 3, -4, $FF, %101
            RETURN
            """);
        var result = await builder.BuildAsync(project, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(result.Success, string.Join('\n', result.Diagnostics) + result.Output);
    }

    [Fact]
    public async Task ErrorsInAsmBlocksPointToTheBasicFile()
    {
        var (project, builder) = Create("DIM X AS BYTE\nASM\n    lda #5\n    sta var_y\nEND ASM");
        var result = await builder.BuildAsync(project, BuildMode.Check, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(result.Success);
        var error = Assert.Single(result.Diagnostics);
        Assert.Equal((project.EntryPath, 4), (error.FilePath, error.Line));
        Assert.Contains("var_y", error.Message);
    }

    [Fact]
    public async Task AProgramThatIsTooBigSaysSo()
    {
        var (project, builder) = Create("DIM A(30000) AS BYTE, B(25000) AS BYTE\nA(1) = 1");
        var result = await builder.BuildAsync(project, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, d => d.Message.Contains("too big", StringComparison.Ordinal) && d.FilePath == project.EntryPath);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(150)]
    public async Task EveryGameCommandAssembles(int copies)
    {
        // A big program goes after the assets, around the title bitmap.
        var (project, builder) = Create("""
            DIM S AS BYTE, W AS WORD, G AS INTEGER
            SHOW TITLE : SHOW GAMEOVER : DRAW PLAYFIELD, 1
            PRINT AT 3, 4; "HI"; : PRINT AT S, W; W;
            SPRITE 0, SPRITES.SHIP_BODY, W, 100 : SPRITE S, SPRITES.ALIEN_FLY(G / 4), 300, S : SPRITE 2, SPRITES.BOOM(5), 24, 50
            SPRITE 1 OFF : SPRITE S OFF : SPRITE OFF
            IF HIT(0) OR HITBG(S) AND NOT JOY(1, UP) THEN W = HIT(S) + JOY(2, FIRE)
            W = RANDOM(W) + RANDOM(6) + FLAGS(S, 3)
            MUSIC GAME : VSYNC : MUSIC OFF : SOUND SHOOT : BORDER 2 : BACKGROUND S

            """ + string.Concat(Enumerable.Repeat("PRINT \"A LONG PROGRAM\"; W * G + S\n", copies)));
        ExampleProjectTests.Copy(Path.Combine(ExampleProjectTests.FindExamples(), "alien-dodge", "assets"), Path.Combine(_dir, "assets"));
        var result = await builder.BuildAsync(project, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(result.Success, string.Join('\n', result.Diagnostics) + result.Output);
        Assert.Empty(result.Diagnostics);
        Assert.Equal(copies > 1, result.MemoryBlocks.Any(b => b.Name == "Rest of the program" && b.Start == 0x8710));
    }

    [Fact]
    public async Task AsmBlocksImportFilesNextToTheProgram()
    {
        var (project, builder) = Create("DIM X AS BYTE\nGOTO done\nASM\n#import \"extra.asm\"\n.import binary \"extra.bin\"\nEND ASM\ndone: SYS 65490");
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(project.EntryPath)!, "extra.asm"), "extra: rts\n");
        File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(project.EntryPath)!, "extra.bin"), [1, 2, 3]);
        var result = await builder.BuildAsync(project, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(result.Success, string.Join('\n', result.Diagnostics));
    }

    [Fact]
    public async Task BreaksAndStepsByBasicLine()
    {
        var vice = Environment.GetEnvironmentVariable("VICE_PATH");
        Assert.SkipWhen(string.IsNullOrEmpty(vice), "Set VICE_PATH to run the VICE debugger test.");
        var ct = TestContext.Current.CancellationToken;
        var (project, builder) = Create("""
            DIM X AS BYTE, S AS WORD
            X = 5 : S = X * 1000
            FOR X = 1 TO 3
              GOSUB add
            NEXT
            PRINT "SUM"; S
            IF S = 1 THEN
              X = 1
            ELSE
              X = 2
            END IF
            loop: GOTO loop

            add:
              S = S + X
              RETURN
            """);
        var build = await builder.BuildAsync(project, cancellationToken: ct);
        Assert.True(build.Success, build.Output);
        ViceSymbols.WriteLabelsOnly(project.ViceSymbolsPath, project.DebugLabelsPath);
        var info = project.Language.LoadDebugInfo(project);

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var process = ViceLauncher.Start(vice!, project.ProgramPath, project.DebugLabelsPath, port, ["-default", "-warp", "-sounddev", "dummy"]);
        try
        {
            var pauses = System.Threading.Channels.Channel.CreateUnbounded<PauseInfo>();
            var four = new SourceLocation(project.EntryPath, 4);
            await using var session = await DebugSession.AttachAsync(port, info, [four], process, cancellationToken: ct);
            session.Paused += p => pauses.Writer.TryWrite(p);

            async Task Stops(int line, PauseReason reason)
            {
                var pause = await pauses.Reader.ReadAsync(ct).AsTask().WaitAsync(TimeSpan.FromSeconds(30), ct);
                Assert.Equal((project.EntryPath, line, reason), (pause.Location?.File, pause.Location?.Line, pause.Reason));
            }

            await Stops(4, PauseReason.Breakpoint);

            // Over the subroutine, then into it.
            await session.StepOverAsync(ct);
            await Stops(5, PauseReason.Step);
            await session.StepOverAsync(ct);
            await Stops(4, PauseReason.Breakpoint);
            await session.StepIntoAsync(ct);
            await Stops(15, PauseReason.Step);
            await session.StepOverAsync(ct);
            await Stops(16, PauseReason.Step);
            await session.StepOverAsync(ct);
            await Stops(5, PauseReason.Step);

            // Past the printing routines and the first part of the IF.
            await session.RemoveLineBreakpointAsync(four, ct);
            await session.AddLineBreakpointAsync(new SourceLocation(project.EntryPath, 6), ct);
            await session.ContinueAsync(ct);
            await Stops(6, PauseReason.Breakpoint);
            await session.StepIntoAsync(ct);
            await Stops(7, PauseReason.Step);
            await session.StepOverAsync(ct);
            await Stops(10, PauseReason.Step);
            await session.StepOverAsync(ct);
            await Stops(12, PauseReason.Step);

            var sum = info.Labels.First(l => l.Name == "var_s").Address;
            Assert.Equal([5006 & 0xff, 5006 >> 8], await session.ReadMemoryAsync(sum, (ushort)(sum + 1), ct));
            await session.StopAsync();
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
    }

    [Fact]
    public async Task GameCommandsWorkWhileStepping()
    {
        var vice = Environment.GetEnvironmentVariable("VICE_PATH");
        Assert.SkipWhen(string.IsNullOrEmpty(vice), "Set VICE_PATH to run the VICE debugger test.");
        var ct = TestContext.Current.CancellationToken;
        var (project, builder) = Create("""
            DIM I AS WORD, R AS WORD, F AS WORD, H AS INTEGER, G AS INTEGER, B AS INTEGER, BAD AS BYTE
            DRAW PLAYFIELD, 1
            FOR I = 0 TO 499
              R = RANDOM(300)
              IF R > 299 THEN BAD = 1
            NEXT
            F = FLAGS(3, 0) + FLAGS(3, 24)
            SPRITE 0, SPRITES.SHIP_BODY, 100, 100
            SPRITE 1, SPRITES.ALIEN_FLY(-1), 104, 100
            SPRITE 2, SPRITES.SHIP_BODY, 300, 226
            MUSIC GAME
            VSYNC : VSYNC : VSYNC
            H = HIT(0) : G = HIT(2) : B = HITBG(2)
            loop: VSYNC
            I = I + 1
            GOTO loop
            """);
        ExampleProjectTests.Copy(Path.Combine(ExampleProjectTests.FindExamples(), "alien-dodge", "assets"), Path.Combine(_dir, "assets"));
        var build = await builder.BuildAsync(project, cancellationToken: ct);
        Assert.True(build.Success, build.Output);
        ViceSymbols.WriteLabelsOnly(project.ViceSymbolsPath, project.DebugLabelsPath);
        var info = project.Language.LoadDebugInfo(project);

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var process = ViceLauncher.Start(vice!, project.ProgramPath, project.DebugLabelsPath, port, ["-default", "-warp", "-sounddev", "dummy"]);
        try
        {
            var pauses = System.Threading.Channels.Channel.CreateUnbounded<PauseInfo>();
            await using var session = await DebugSession.AttachAsync(port, info, [new SourceLocation(project.EntryPath, 14)], process, cancellationToken: ct);
            session.Paused += p => pauses.Writer.TryWrite(p);

            foreach (var line in new[] { 14, 15, 16, 14, 15 })
            {
                var pause = await pauses.Reader.ReadAsync(ct).AsTask().WaitAsync(TimeSpan.FromSeconds(30), ct);
                Assert.Equal((project.EntryPath, line), (pause.Location?.File, pause.Location?.Line));
                if (line == 15)
                {
                    async Task<int> Word(string name)
                    {
                        var address = info.Labels.First(l => l.Name == name).Address;
                        var bytes = await session.ReadMemoryAsync(address, (ushort)(address + 1), ct);
                        return (short)(bytes[0] | (bytes[1] << 8));
                    }

                    Assert.Equal((-1, 0, -1), (await Word("var_h"), await Word("var_g"), await Word("var_b")));
                    Assert.Equal(0, await Word("var_bad") & 0xff);
                    Assert.True(await Word("var_f") > 0);
                }

                await session.StepOverAsync(ct);
            }

            await session.StopAsync();
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
    }
}
