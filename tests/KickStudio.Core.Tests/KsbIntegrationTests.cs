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
            SYS 65490 : SYS KERNAL_CHROUT : POKE CPU_PORT, PEEK(CPU_PORT) : SYS S : WAIT 53265, 128 : WAIT S, 1, 1
            S = PEEK(S) + PEEK(S + B) : POKE S, B : POKE S + D, L(S)
            END
            more: DATA 1, 2, 3, -4, $FF, %101
            RETURN
            """);
        var result = await builder.BuildAsync(project, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(result.Success, string.Join('\n', result.Diagnostics) + result.Output);
    }

    [Fact]
    public async Task EveryRoutineForDecimalsTextAndFilesAssembles()
    {
        var (project, builder) = Create("""
            CONST NAME$ = "DATA,S,W", HALF = 0.5
            DIM W AS WORD, D AS INTEGER, M(3, 3)
            DEF FN A(X) = X ^ HALF + M(W, 1)
            READ M(W, D), A$, W : INPUT "HOW MANY"; X, B$(W), D : GET K$, W
            FOR X = W TO D STEP X : PRINT -X; ABS(X); SGN(X); FN A(X), : NEXT
            PRINT RND(0) - LOG(X) * EXP(X) / SIN(X) + COS(X) - TAN(X) + ATN(X), SQR(X); INT(X); TI; TI$; ST; POS(0); FRE(0); D * 0.1
            B$(W) = LEFT$(A$, W) + RIGHT$(A$, W) + MID$(A$, W) + MID$(A$, 2, X) + STR$(D) + CHR$(W) + K$
            IF A$ >= B$(W) OR X < M(2, W) THEN PRINT LEN(A$ + B$(1)); ASC(A$); VAL(A$)
            TI$ = "000000" : M(1, W) = X
            OPEN W, 8, 2, NAME$ : PRINT#W, A$, X; W; SPC(3); 5 : CMD W : PRINT X; 5 : INPUT#W, A$, X : GET#W, A$, D : CLOSE W
            SAVE A$ + ",P", 8, 1024, W : LOAD A$, 8, 1 : IF X = 5 THEN LOAD "NEXT", 8
            IF X THEN CLR ELSE RUN
            DATA 1, A WORD, 1E5
            """);
        var result = await builder.BuildAsync(project, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(result.Success, string.Join('\n', result.Diagnostics) + result.Output);
        Assert.Empty(result.Diagnostics);
    }

    /// <summary>Counts in OK how many of its lines work as they should.</summary>
    private const string Checks = """
        DIM OK AS BYTE, B AS BYTE, W AS WORD, N$(3), Q(20)
        DEF FNA(X) = X * X + 0.5
        X = 1.5 : IF X * 2 = 3 AND STR$(X / 3) = " .5" THEN OK = OK + 1
        IF ABS(SIN(X) - 0.997494987) < 1E-7 AND ABS(SQR(X) ^ 2 - X) < 1E-7 THEN OK = OK + 1
        IF INT(-1.5) = -2 AND ABS(EXP(LOG(X)) - X) < 1E-7 AND ABS(TAN(ATN(X)) - X) < 1E-7 AND COS(0) = 1 THEN OK = OK + 1
        IF RND(1) < 1 AND FNA(X) = 2.75 AND SGN(-X) = -1 THEN OK = OK + 1
        FOR I = 1 TO 2 STEP 0.25 : Q(I * 8) = I : NEXT : IF I = 2.25 AND Q(14) = 1.75 THEN OK = OK + 1
        FOR B = 0 TO 3 : N$(B) = "N" + STR$(B) + CHR$(65 + B) : NEXT
        IF N$(2) = "N 2C" AND LEN(N$(1)) = 4 AND ASC(N$(3)) = 78 THEN OK = OK + 1
        FOR W = 1 TO 2000 : A$ = LEFT$(N$(W AND 3) + "ABCDEFGHIJKLMNOPQRSTUVWXYZ", 30) + RIGHT$(A$, 9) : NEXT
        IF MID$(A$, 5, 3) = "ABC" AND LEN(A$) = 39 AND N$(0) = "N 0A" AND FRE(0) > 20000 THEN OK = OK + 1
        READ A$, X, C$ : IF A$ = "BLUE" AND X = -2.5 AND VAL(C$ + "0") = 120 THEN OK = OK + 1
        DATA BLUE, -2.5, 12
        TI$ = "101500" : IF LEFT$(TI$, 4) = "1015" AND TI > 2200000 THEN OK = OK + 1

        """;

    /// <summary>Gives the routine that moves the pointer what the SID would say for a mouse, and looks where the pointer goes.</summary>
    [Fact]
    public async Task TheMousePointerFollowsAndStaysInsideItsLimits()
    {
        var vice = Environment.GetEnvironmentVariable("VICE_PATH");
        Assert.SkipWhen(string.IsNullOrEmpty(vice), "Set VICE_PATH to run the VICE test.");
        var ct = TestContext.Current.CancellationToken;
        const string Program = """
            DIM OK AS BYTE, H AS BYTE, V AS BYTE, I AS BYTE
            MOUSE ON 2 : VSYNC : VSYNC : VSYNC : VSYNC : MOUSE OFF
            IF MOUSEX = 184 AND MOUSEY = 150 THEN OK = OK + 1
            GOSUB start : H = 20 : V = 20 : GOSUB move : IF MOUSEX = 194 AND MOUSEY = 140 THEN OK = OK + 1
            H = 0 : V = 0 : GOSUB move : IF MOUSEX = 184 AND MOUSEY = 150 THEN OK = OK + 1
            H = 126 : V = 126 : GOSUB move : IF MOUSEX = 183 AND MOUSEY = 151 THEN OK = OK + 1
            H = 4 : V = 132 : GOSUB move : IF MOUSEX = 186 AND MOUSEY = 148 THEN OK = OK + 1
            H = 5 : V = 5 : GOSUB move : H = 3 : V = 131 : GOSUB move : IF MOUSEX = 186 AND MOUSEY = 148 THEN OK = OK + 1
            FOR I = 1 TO 20 : H = H + 60 : V = V - 60 : GOSUB move : NEXT : IF MOUSEX = 343 AND MOUSEY = 249 THEN OK = OK + 1
            FOR I = 1 TO 20 : H = H - 60 : V = V + 60 : GOSUB move : NEXT : IF MOUSEX = 24 AND MOUSEY = 50 THEN OK = OK + 1
            MOUSE LIMIT 0, 0, 511, 255 : IF MOUSEX = 24 AND MOUSEY = 50 THEN OK = OK + 1
            FOR I = 1 TO 20 : H = H - 60 : V = V + 60 : GOSUB move : NEXT : IF MOUSEX = 0 AND MOUSEY = 0 THEN OK = OK + 1
            FOR I = 1 TO 20 : H = H + 60 : V = V - 60 : GOSUB move : NEXT : IF MOUSEX = 511 AND MOUSEY = 255 THEN OK = OK + 1
            H = 100 : MOUSE LIMIT H, H + 1, H * 3, H + 20 : IF MOUSEX = 300 AND MOUSEY = 120 THEN OK = OK + 1
            MOUSE LIMIT 310, 130, 320, 140 : IF MOUSEX = 310 AND MOUSEY = 130 THEN OK = OK + 1
            MOUSE AT 315, 135 : IF MOUSEX = 315 AND MOUSEY = 135 THEN OK = OK + 1
            MOUSE AT MOUSEX - 2, MOUSEY + 2 : IF MOUSEX = 313 AND MOUSEY = 137 THEN OK = OK + 1
            MOUSE AT 0, 255 : IF MOUSEX = 310 AND MOUSEY = 140 THEN OK = OK + 1
            MOUSE LIMIT 0, 0, 511, 255 : MOUSE AT 1, 1 : MOUSE AT MOUSEX - 2, MOUSEY - 2 : IF MOUSEX = 0 AND MOUSEY = 0 THEN OK = OK + 1
            MOUSE AT 510, 254 : MOUSE AT MOUSEX + 2, MOUSEY + 2 : IF MOUSEX = 511 AND MOUSEY = 255 THEN OK = OK + 1
            H = 100 : V = 100 : GOSUB move : MOUSE AT 172, 120 : H = 110 : V = 110 : GOSUB move : IF MOUSEX = 177 AND MOUSEY = 115 THEN OK = OK + 1
            done: GOTO done
            start:
            ASM
                lda #0
                sta rt_mouse_pot
                sta rt_mouse_pot + 2
            END ASM
            RETURN
            move:
            ASM
                ldx #0
                lda var_h
                jsr rt_mouse_axis
                ldx #2
                lda var_v
                jsr rt_mouse_axis
            END ASM
            RETURN
            """;
        Assert.Equal(19, await CountInVice(Program, vice!, ct));
    }

    [Theory]
    [InlineData(OutputFormat.D64, CartridgeType.Normal8K)]
    [InlineData(OutputFormat.Crt, CartridgeType.Normal8K)]
    [InlineData(OutputFormat.Crt, CartridgeType.MagicDesk)]
    [InlineData(OutputFormat.Crt, CartridgeType.EasyFlash)]
    public async Task DecimalsTextAndFilesWork(OutputFormat format, CartridgeType cartridge)
    {
        var vice = Environment.GetEnvironmentVariable("VICE_PATH");
        Assert.SkipWhen(string.IsNullOrEmpty(vice), "Set VICE_PATH to run the VICE test.");
        var ct = TestContext.Current.CancellationToken;
        var isDisk = format == OutputFormat.D64;
        var program = Checks + (isDisk ? """
            OPEN 1, 8, 2, "DATA,S,W" : PRINT#1, "HELLO"; X : PRINT#1, "A,B" : CLOSE 1
            OPEN 1, 8, 2, "DATA" : INPUT#1, A$ : INPUT#1, B$, C$ : IF A$ = "HELLO-2.5 " AND B$ + C$ = "AB" AND ST = 64 THEN OK = OK + 1
            CLOSE 1 : POKE 49152, 7 : SAVE "MEM", 8, 49152, 49153 : POKE 49152, 0 : LOAD "MEM", 8, 1 : IF PEEK(49152) = 7 THEN OK = OK + 1

            """ : string.Empty);
        Assert.Equal(isDisk ? 11 : 9, await CountInVice(program + "done: GOTO done\n", vice!, ct, format, cartridge));
    }

    /// <summary>Runs a program up to its line DONE, and gives what is in OK then.</summary>
    private async Task<int> CountInVice(string program, string vice, CancellationToken ct, OutputFormat format = OutputFormat.Prg, CartridgeType cartridge = CartridgeType.Normal8K)
    {
        var lastLine = Array.FindIndex(program.Split('\n'), l => l.StartsWith("done:", StringComparison.Ordinal)) + 1;
        var (project, builder) = Create(program);
        project.Manifest.Target.Format = format;
        project.Manifest.Target.Cartridge = cartridge;
        var build = await builder.BuildAsync(project, cancellationToken: ct);
        Assert.True(build.Success, string.Join('\n', build.Diagnostics) + build.Output);
        ViceSymbols.WriteLabelsOnly(project.ViceSymbolsPath, project.DebugLabelsPath);
        var info = project.Language.LoadDebugInfo(project);

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var process = ViceLauncher.Start(vice, project.RunImagePath, project.DebugLabelsPath, port, ["-default", "-warp", "-sounddev", "dummy"]);
        try
        {
            var pauses = System.Threading.Channels.Channel.CreateUnbounded<PauseInfo>();
            await using var session = await DebugSession.AttachAsync(port, info, [new SourceLocation(project.EntryPath, lastLine)], process, cancellationToken: ct);
            session.Paused += p => pauses.Writer.TryWrite(p);
            var pause = await pauses.Reader.ReadAsync(ct).AsTask().WaitAsync(TimeSpan.FromSeconds(60), ct);
            Assert.Equal((project.EntryPath, lastLine), (pause.Location?.File, pause.Location?.Line));
            var ok = info.Labels.First(l => l.Name == "var_ok").Address;
            var count = await session.ReadMemoryAsync(ok, ok, ct);
            await session.StopAsync();
            return count[0];
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
    }

    [Theory]
    [InlineData(CartridgeType.Normal8K, "Choose Magic Desk")]
    [InlineData(CartridgeType.Ocean, "can't be a cartridge of the type Ocean")]
    [InlineData(CartridgeType.MagicDesk, null)]
    public async Task BigProgramsNeedAMagicDeskCartridge(CartridgeType type, string? message)
    {
        var (project, builder) = Create(string.Concat(Enumerable.Repeat("PRINT X * 1.5, A$ + \"ABC\"\n", 400)) + "X = 1 : A$ = \"\"");
        project.Manifest.Target.Format = OutputFormat.Crt;
        project.Manifest.Target.Cartridge = type;
        var result = await builder.BuildAsync(project, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(message is null, result.Success);
        if (message is null)
        {
            Assert.Equal(0x50 + (4 * 0x2010) - 0x10, (int)new FileInfo(project.CartridgePath).Length);
        }
        else
        {
            Assert.Contains(message, Assert.Single(result.Diagnostics).Message);
        }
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
        ExampleProjectTests.Copy(Path.Combine(ExampleProjectTests.FindExample("alien-dodge"), "assets"), Path.Combine(_dir, "assets"));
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
        ExampleProjectTests.Copy(Path.Combine(ExampleProjectTests.FindExample("alien-dodge"), "assets"), Path.Combine(_dir, "assets"));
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
