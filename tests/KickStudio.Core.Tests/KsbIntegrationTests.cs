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

    /// <summary>SUB, SELECT CASE and ENUM, with every type and with values that have to be worked out.</summary>
    private const string LanguageChecks = """
        ENUM LOOK, TAKE, OPEN_IT, TALK
        ENUM TALK + 10, STICK, SOAP, CHEESE : ENUM LAST_ONE
        DIM OK AS BYTE, B AS BYTE, W AS WORD, N AS INTEGER, SUM AS WORD, T(3) AS BYTE, WHO AS BYTE
        IF LOOK = 0 AND TALK = 3 AND STICK = 13 AND CHEESE = 15 AND LAST_ONE = 0 THEN OK = OK + 1
        WHO = 77
        SAY SOAP, "AGAIN! " + "AGAIN!" : IF S$ = "14:AGAIN! AGAIN!" AND WHO = 77 THEN OK = OK + 1
        SAY (B + 2) * 3, LEFT$(S$, 2) : IF S$ = "6:14" THEN OK = OK + 1
        SAY(W + 5, "X") : IF S$ = "5:X" THEN OK = OK + 1
        ADD -3, 60000, 1.5 : IF X = -4.5 AND SUM = 60000 THEN OK = OK + 1
        IF OK = 5 THEN NOTHING ELSE OK = 100
        NOTHING : NOTHING() : IF B = 3 THEN OK = OK + 1
        FOR B = 0 TO 5 : EARLY B : NEXT : IF SUM = 60006 THEN OK = OK + 1
        FOR B = 0 TO 9 : PICK B : NEXT : IF R$ = "AB-CCCDD-E" THEN OK = OK + 1
        R$ = "" : FOR N = -3 TO 3 : SIGN N * 2 : NEXT : IF R$ = "MMM0PPP" THEN OK = OK + 1
        R$ = "" : FOR I = 0 TO 1 STEP 0.25 : SELECT CASE I * 2 : CASE 0.5, 1.5 : R$ = R$ + "H" : CASE 0 TO 1.2 : R$ = R$ + "L" : CASE ELSE : R$ = R$ + "G" : END SELECT : NEXT
        IF R$ = "LHLHG" THEN OK = OK + 1
        R$ = "" : FOR B = 1 TO 5 : WORDS$ = MID$("QNZYM", B, 1) : SELECT CASE WORDS$ + "!" : CASE "N!" : R$ = R$ + "1" : CASE "M!" TO "Y!" : R$ = R$ + "2" : END SELECT : NEXT
        IF R$ = "2122" THEN OK = OK + 1
        T(2) = 9 : B = 2 : SELECT CASE T(B) : CASE 9 : T(2) = 1 : CASE 1 : OK = 100 : END SELECT : IF T(2) = 1 THEN OK = OK + 1
        W = 50000 : SELECT CASE W + 1 : CASE 1 TO 50000 : OK = 100 : CASE 50001 : OK = OK + 1 : END SELECT
        NEST 1, 2 : NEST 2, 1 : NEST 2, 3 : IF R$ = "2122,12,21,2E" THEN OK = OK + 1
        done: GOTO done

        SUB SAY(WHO AS BYTE, TEXT$)
          S$ = MID$(STR$(WHO), 2) + ":" + TEXT$
        END SUB

        SUB ADD(B%, C AS WORD, A)
          X = A * (-B%) - 9
          SUM = C
        END SUB

        SUB NOTHING
          B = B + 1
        END SUB

        SUB EARLY(N AS BYTE)
          IF N = 1 THEN SUM = SUM + 1 : RETURN
          IF N > 4 THEN SUM = SUM + N
          GOSUB inside
          RETURN
          inside: RETURN
        END SUB

        SUB PICK(CODE AS BYTE)
          SELECT CASE CODE
            CASE 0 : R$ = "A"
            CASE 1
              R$ = R$ + "B"
            CASE 3 TO 5
              IF CODE = 4 THEN R$ = R$ + "C" ELSE R$ = R$ + "C"
            CASE 6, 7 : R$ = R$ + "D"
            CASE 9 : R$ = R$ + "E"
            CASE ELSE : R$ = R$ + "-"
          END SELECT
        END SUB

        SUB SIGN(OK AS INTEGER)
          SELECT CASE OK : CASE -100 TO -1 : R$ = R$ + "M" : CASE 0 : R$ = R$ + "0" : CASE ELSE : R$ = R$ + "P" : END SELECT
        END SUB

        SUB NEST(A AS BYTE, B AS BYTE)
          R$ = R$ + "," + CHR$(48 + A)
          SELECT CASE A
            CASE 1
              SELECT CASE B : CASE 2 : R$ = R$ + "2" : END SELECT
            CASE 2
              SELECT CASE B
                CASE 1 : R$ = R$ + "1"
                CASE ELSE : R$ = R$ + "E"
              END SELECT
          END SELECT
        END SUB
        """;

    [Fact]
    public async Task SubSelectAndEnumWork() => Assert.Equal(14, await CountInVice(LanguageChecks, Vice(), TestContext.Current.CancellationToken));

    /// <summary>A text that a part's code gives to a variable stays there when another part comes.</summary>
    [Theory]
    [InlineData(OutputFormat.D64, CartridgeType.Normal8K)]
    [InlineData(OutputFormat.Crt, CartridgeType.EasyFlash)]
    public async Task SubsAndTextsWorkInParts(OutputFormat format, CartridgeType cartridge) => Assert.Equal(6, await CountInVice("""
        DIM OK AS BYTE
        ONE "FIRST" : IF A$ = "FIRST IN ONE" THEN OK = OK + 1
        TWO "SECOND" : IF A$ = "SECOND IN TWO" AND B$ = "KEPT FROM ONE" THEN OK = OK + 1
        IF C$ = "BACK" THEN OK = OK + 1
        ONE "THIRD" : IF A$ = "THIRD IN ONE" AND C$ = "BACK" THEN OK = OK + 1
        IF FRE(0) > 10000 AND A$ = "THIRD IN ONE" AND B$ = "KEPT FROM ONE" THEN OK = OK + 1
        done: GOTO done
        SUB ADDED(TEXT$)
          A$ = A$ + TEXT$
        END SUB
        PART FIRST_PART
        SUB ONE(TEXT$)
          A$ = TEXT$ : ADDED " IN ONE"
          B$ = "KEPT FROM ONE"
          SELECT CASE TEXT$ : CASE "NEVER" : OK = 100 : CASE "FIRST" : C$ = "START" : END SELECT
        END SUB
        END PART
        PART SECOND_PART
        SUB TWO(TEXT$)
          ONE "BY TWO"
          IF A$ = "BY TWO IN ONE" THEN OK = OK + 1
          A$ = TEXT$ : ADDED " IN TWO"
          C$ = "BACK"
        END SUB
        END PART
        """, Vice(), TestContext.Current.CancellationToken, format, cartridge));

    /// <summary>Looks at the screen for what PRINT WRAP put there.</summary>
    [Fact]
    public async Task PrintWrapPutsWordsInTheirPlace() => Assert.Equal(13, await CountInVice("""
        DIM OK AS BYTE, N AS WORD, I AS BYTE, P AS WORD
        PRINT "{clr}";
        PRINT WRAP 1, 2, 10; "THE BRAKE OF THE MILL."
        HAS 1, 2, "THE BRAKE " : HAS 1, 3, "OF THE    " : HAS 1, 4, "MILL.     " : IF POS(0) = 1 AND PEEK(214) = 5 THEN OK = OK + 1
        N = 1200 : PRINT WRAP 0, 6, 11, CENTER; "YOU HAVE"; N; "COINS"; "{yellow} NOW";
        HAS 0, 6, " YOU HAVE  " : HAS 0, 7, "1200 COINS " : HAS 0, 8, "    NOW    "
        IF (PEEK($D800 + 324) AND 15) = 7 AND POS(0) = 7 AND PEEK(214) = 8 THEN OK = OK + 1
        PRINT WRAP 30, 10, 10; "0123456789 ABCDEFGHIJKLM N" + CHR$(13) + "NEXT"
        HAS 30, 10, "0123456789" : HAS 30, 11, "ABCDEFGHIJ" : HAS 30, 12, "KLM N     " : HAS 30, 13, "NEXT"
        PRINT WRAP 0, 24, 40; "1234567890123456789012345678901234567890 THIS ROW IS BELOW THE SCREEN"
        HAS 0, 24, "1234567890123456789012345678901234567890"
        done: GOTO done
        SUB HAS(C AS BYTE, R AS WORD, TEXT$)
          P = 1024 + R * 40 + C
          FOR I = 1 TO LEN(TEXT$)
            IF PEEK(P + I - 1) <> (ASC(MID$(TEXT$, I)) AND 63) THEN RETURN
          NEXT
          OK = OK + 1
        END SUB
        """, Vice(), TestContext.Current.CancellationToken));

    /// <summary>A joystick in port 1 is what the program itself puts on the wires.</summary>
    [Fact]
    public async Task ZonesPressesAndPausesWork() => Assert.Equal(17, await CountInVice("""
        DIM OK AS BYTE, I AS BYTE, N AS WORD, D AS INTEGER, T AS WORD
        ZONE 1, 100, 50, 300, 90 : ZONE 2, 90, 60, 310, 200 : N = 400 : ZONE I + 5, N, N + 10, N * 2, 500
        IF ZONE(100, 50) = 1 AND ZONE(300, 90) = 1 AND ZONE(99, 90) = 2 AND ZONE(301, 91) = 2 THEN OK = OK + 1
        IF ZONE(89, 90) = 0 AND ZONE(311, 90) = 0 AND ZONE(200, 49) = 0 AND ZONE(200, 201) = 0 AND ZONE(0, 0) = 0 THEN OK = OK + 1
        IF ZONE(N, 410) = 5 AND ZONE(800, 500) = 5 AND ZONE(801, 500) = 0 AND ZONE(500, 501) = 0 THEN OK = OK + 1
        ZONE 1 OFF : IF ZONE(200, 90) = 2 THEN OK = OK + 1
        ZONE OFF : IF ZONE(200, 90) = 0 AND ZONE(N, 410) = 0 THEN OK = OK + 1
        I = 200 : ZONE I, 0, 0, 500, 500 : ZONE I - 200, 0, 0, 500, 500 : IF ZONE(200, 90) = 0 THEN OK = OK + 1

        VSYNC : VSYNC : IF NOT PRESSED(1, FIRE) THEN OK = OK + 1
        POKE CIA1_DDR_B, 16 : POKE CIA1_PORT_B, 0 : VSYNC : VSYNC
        IF PRESSED(1, FIRE) THEN OK = OK + 1
        IF NOT PRESSED(1, FIRE) THEN OK = OK + 1
        VSYNC : VSYNC : VSYNC : IF NOT PRESSED(1, FIRE) AND JOY(1, FIRE) THEN OK = OK + 1
        IF NOT KEY("{space}") AND NOT KEY("{shift}") AND NOT KEY("R") THEN OK = OK + 1
        POKE CIA1_DDR_B, 0 : VSYNC : VSYNC : IF NOT PRESSED(1, FIRE) THEN OK = OK + 1
        POKE CIA1_DDR_B, 16 : VSYNC : VSYNC : POKE CIA1_DDR_B, 0 : IF PRESSED(1, FIRE) AND NOT PRESSED(1, UP) THEN OK = OK + 1
        POKE CIA1_DDR_B, 16 : PAUSE 2 : POKE CIA1_DDR_B, 0 : PAUSE 5 : IF NOT PRESSED(1, FIRE) THEN OK = OK + 1

        VSYNC : TI$ = "000000" : PAUSE 300 : T = TI : IF T > 290 AND T < 310 THEN OK = OK + 1
        D = -5 : VSYNC : TI$ = "000000" : PAUSE 0 : PAUSE D : IF TI < 3 THEN OK = OK + 1
        IF KEY("W") OR KEY("{up}") OR KEY("{f1}") OR KEY("{return}") THEN OK = 100 ELSE OK = OK + 1
        done: GOTO done
        """, Vice(), TestContext.Current.CancellationToken));

    private static string Vice()
    {
        var vice = Environment.GetEnvironmentVariable("VICE_PATH");
        Assert.SkipWhen(string.IsNullOrEmpty(vice), "Set VICE_PATH to run the VICE test.");
        return vice!;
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

    [Theory]
    [InlineData("", true)]
    [InlineData("ASM\n  nop\nEND ASM", false)]     // the size of macros in a block isn't known, so nothing from there on moves
    public async Task ABigProgramFillsTheMemoryBelowTheAssets(string first, bool fills)
    {
        // All of it is in one loop, so it has to be taken apart inside that.
        var (project, builder) = Create($$"""
            DIM S AS BYTE, W AS WORD
            {{first}}
            SPRITE 0, SPRITES.SHIP_BODY, 100, 100
            WHILE W < 1

            """ + string.Concat(Enumerable.Repeat("FOR S = 1 TO 3 : IF W > S THEN W = W * S + 7 ELSE W = W + S\nNEXT\n", 150)) + "WEND");
        ExampleProjectTests.Copy(Path.Combine(ExampleProjectTests.FindExample("alien-dodge"), "assets"), Path.Combine(_dir, "assets"));
        var result = await builder.BuildAsync(project, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(result.Success, string.Join('\n', result.Diagnostics) + result.Output);
        Assert.Empty(result.Diagnostics);
        var end = result.MemoryBlocks.Single(b => b.Name == "Program").End;
        Assert.InRange(end, fills ? 0x1e00 : 0x0810, fills ? 0x1fff : 0x1dff);
    }

    /// <summary>Routines may be far from each other in memory, so none may branch to another or run on into the next.</summary>
    [Fact]
    public void EachRoutineCanBeAnywhere()
    {
        var runtime = new KsbRuntime();
        foreach (var name in KsbRuntime.Names)
        {
            runtime.Use(name);
        }

        foreach (var routine in runtime.Source())
        {
            foreach (System.Text.RegularExpressions.Match branch in System.Text.RegularExpressions.Regex.Matches(routine, @"\bb(?:cc|cs|eq|ne|mi|pl|vc|vs)\s+([a-z_]\w*)"))
            {
                Assert.Contains(branch.Groups[1].Value + ":", routine, StringComparison.Ordinal);
            }

            var last = routine.Split('\n').Select(l => l.Split("//")[0].Trim()).Last(l => l.Length > 0 && l != "}" && !l.EndsWith(':'));
            Assert.Matches(@"(^|\s)(rts|rti|jmp .+|\.byte .+|\.word .+|\.fill .+)$", last);
        }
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
