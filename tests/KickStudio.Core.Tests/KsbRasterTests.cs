using System.Net;
using System.Net.Sockets;
using KickStudio.Core.Assets;
using KickStudio.Core.Basic;
using KickStudio.Core.Build;
using KickStudio.Core.Debugging;
using KickStudio.Core.Languages;
using KickStudio.Core.Projects;
using KickStudio.Core.Tools;

namespace KickStudio.Core.Tests;

/// <summary>ON RASTER, alone and with everything else that uses raster interrupts.</summary>
public sealed class KsbRasterTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kickstudio-raster-").FullName;
    private readonly KickProject _project;

    public KsbRasterTests()
    {
        _project = KickProject.Create(_dir, "raster", ProjectLanguage.KickStudioBasic);
        ExampleProjectTests.Copy(Path.Combine(ExampleProjectTests.FindExample("alien-dodge"), "assets"), Path.Combine(_dir, "assets"));
        var map = TileMap.CreateDefault("font.charset.json");
        map.ResizeTiles(4);
        map.ResizeTileShape(2, 2);
        map.ResizeMap(60, 10);
        map.Save(Path.Combine(_dir, "assets", "level.map.json"));
    }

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

    private KsbConverter.Result Convert(string text) => KsbConverter.Convert(text, _project.EntryPath, KsbAssets.Read(_project));

    [Fact]
    public void ASubroutineKeepsWhatItChanges()
    {
        var result = Convert("""
            DIM X AS BYTE, W AS WORD
            ON RASTER 100 GOSUB bars
            ON RASTER X GOSUB sums
            ON RASTER OFF bars
            ON RASTER OFF
            loop: GOTO loop
            bars: BORDER 2 : GOSUB more : RETURN
            more: BACKGROUND X : RETURN
            sums: W = W * X / 3 : RETURN
            """);
        Assert.Empty(result.Diagnostics);
        var text = result.Output!.Text;
        Assert.Contains("lda #100\n        ldx #0\n        jsr rt_raster_set", text);
        Assert.Contains("lda var_x\n        ldx #1\n        jsr rt_raster_set", text);
        Assert.Contains("lda #0\n        ldx #0\n        jsr rt_raster_set", text);
        Assert.Contains("jsr rt_raster_off", text);

        // Setting colors needs no zero page, and the math does.
        Assert.Contains("rt_raster_0:\n        jsr rt_raster_wait\n        jsr lbl_bars\n        jmp rt_next_line", text);
        Assert.Contains("rt_raster_1:\n        lda rt_a\n        pha\n        lda rt_a + 1\n        pha", text);
        Assert.Contains("rt_raster_list_line: .fill 4, 0", text);
    }

    // The interrupt at the end of a frame can come late while the disk drive works. The next one then comes while the player
    // still runs, and starting it again in the middle of its work made it write to other memory.
    [Theory]
    [InlineData("ON RASTER 100 GOSUB bars", true)]
    [InlineData("DRAW LEVEL : SCROLL 8", true)]
    [InlineData("DIM SPRITE(15) : SPRITE 9, SPRITES.SHIP_BODY, 100, 100 : VSYNC", true)]
    [InlineData("VSYNC", false)]
    public void MusicDoesNotInterruptItself(string command, bool guarded)
    {
        var result = Convert($"MUSIC GAME\n{command}\nEND\nbars: BORDER 2 : RETURN");
        Assert.Empty(result.Diagnostics);
        var text = result.Output!.Text;
        const string Guard = "inc rt_playing\n        jsr sound_play\n        dec rt_playing\n!:      rts";
        Assert.Equal(guarded, text.Contains(Guard, StringComparison.Ordinal));
        Assert.Equal(guarded, text.Contains("rt_playing: .fill 1, 0", StringComparison.Ordinal));
        Assert.Contains("jsr sound_play", text);
    }

    [Fact]
    public void OtherProgramsDoWithoutIt()
    {
        var text = Convert("VSYNC : MUSIC GAME").Output!.Text;
        Assert.DoesNotContain("rt_raster", text);
        Assert.DoesNotContain("rt_next_line", text);
    }

    [Theory]
    [InlineData("ON RASTER 100 GOTO a\na: RETURN", "ON RASTER needs GOSUB after the line, such as ON RASTER 100 GOSUB BARS.")]
    [InlineData("ON RASTER 100 GOSUB b\nEND", "There is no label B. Write b: at the start of a line to make one.")]
    [InlineData("ON RASTER 260 GOSUB a\nEND\na: RETURN", "The line for ON RASTER goes from 16 to 249. The first row of text begins at 51, and each row has 8 lines.")]
    [InlineData("ON RASTER 100 GOSUB a\nEND\na: PRINT \"HI\"\nRETURN", "This can't be in A, which ON RASTER runs while the program is somewhere else. It can use POKE, BORDER, BACKGROUND, IF, SELECT CASE, loops, GOSUB and variables.")]
    [InlineData("ON RASTER 100 GOSUB a\nEND\na: GOSUB b : RETURN\nb: IF 1 THEN VSYNC\nRETURN", "This can't be in A, which ON RASTER runs while the program is somewhere else. It can use POKE, BORDER, BACKGROUND, IF, SELECT CASE, loops, GOSUB and variables.")]
    [InlineData("ON RASTER 100 GOSUB a\nEND\na: X = X + 1\nRETURN", "A runs while the program is somewhere else, so it can't use decimal numbers, text or functions that look at the map. Give its variables a type, such as DIM X AS BYTE.")]
    [InlineData("ON RASTER 100 GOSUB a\nEND\na: MOUSE ON 1\nRETURN", "This can't be in A, which ON RASTER runs while the program is somewhere else. It can use POKE, BORDER, BACKGROUND, IF, SELECT CASE, loops, GOSUB and variables.")]
    [InlineData("ON RASTER 100 GOSUB a\nEND\na: BORDER 1", "A needs a RETURN at its end.")]
    public void MistakesAreExplained(string text, string message) =>
        Assert.Equal(message, Assert.Single(Convert(text).Diagnostics, d => d.Severity == DiagnosticSeverity.Error).Message);

    [Fact]
    public void TheSubroutineCanUseThePlaceOfTheMouse() =>
        Assert.Empty(Convert("DIM X AS WORD\nMOUSE ON 1\nON RASTER 100 GOSUB a\nEND\na: X = MOUSEX : BORDER MOUSEY / 16\nRETURN").Diagnostics);

    [Fact]
    public void TheSubroutineHasToBeInMemoryAlways() =>
        Assert.Contains(Convert("PART P = TITLE\nON RASTER 100 GOSUB a\nSHOW TITLE\nEND\nPART P\na: RETURN\nEND PART").Diagnostics,
            d => d.Message == "A is in a part, which isn't always in memory. ON RASTER needs code outside the parts.");

    /// <summary>Counts how often each subroutine runs, and when one is late or the program's own math goes wrong.</summary>
    [Theory]
    [InlineData("", "")]
    [InlineData("MUSIC GAME : SPRITE 0, SPRITES.SHIP_BODY, 100, 70 : SPRITE 7, SPRITES.SHIP_BODY, 200, 236", "")]
    [InlineData("MUSIC GAME", "FOR I = 0 TO 23 : SPRITE I, SPRITES.ALIEN_FLY(0), 30 + I * 12, 40 + I * 8 : NEXT")]
    [InlineData("DRAW LEVEL, 2 : MUSIC GAME : SPRITE 0, SPRITES.SHIP_BODY, 100, 100", "S = (S + 1) AND 127 : SCROLL S")]
    [InlineData("DRAW LEVEL, 2 : MUSIC GAME", "S = (S + 1) AND 127 : SCROLL S : FOR I = 0 TO 11 : SPRITE I, SPRITES.ALIEN_FLY(0), 30 + I * 12, 40 + I * 16 : NEXT")]
    [InlineData("SPRITE COLORS 2, 7 : FOR I = 0 TO 5 : SPRITE I * 2 SIZE 2, 2 : SPRITE I COLOR I : SPRITE I * 3 BEHIND ON : NEXT : DRAW LEVEL, 2 : MUSIC GAME", "S = (S + 1) AND 127 : SCROLL S : FOR I = 0 TO 11 : SPRITE I, SPRITES.ALIEN_FLY(0), 30 + I * 12, 40 + I * 16 : NEXT")]
    [InlineData("MOUSE ON 2 : DRAW LEVEL, 2 : MUSIC GAME", "S = (S + 1) AND 127 : SCROLL S : SPRITE 23, SPRITES.ALIEN_FLY(0), MOUSEX, MOUSEY : FOR I = 0 TO 11 : SPRITE I, SPRITES.ALIEN_FLY(0), 30 + I * 12, 40 + I * 16 : NEXT")]
    public async Task EachRunsOnceAFrameAtItsLine(string first, string each)
    {
        var jar = Environment.GetEnvironmentVariable("KICKASS_JAR");
        var vice = Environment.GetEnvironmentVariable("VICE_PATH");
        var java = JavaLocator.Find();
        Assert.SkipWhen(string.IsNullOrEmpty(jar) || java is null || string.IsNullOrEmpty(vice), "Set KICKASS_JAR and VICE_PATH to run this test.");
        var ct = TestContext.Current.CancellationToken;
        File.WriteAllText(_project.EntryPath, $$"""
            {{(each.Contains("FOR I", StringComparison.Ordinal) ? "DIM SPRITE(23)" : "' Up to 8 sprites")}}
            DIM F AS WORD, I AS BYTE, S AS BYTE, W AS WORD, BAD AS BYTE, L AS BYTE
            DIM NA AS WORD, NB AS WORD, NC AS WORD, LATE AS BYTE, P AS BYTE, Q AS BYTE, R AS BYTE, V AS WORD
            L = 100
            {{first}}
            ON RASTER 170 GOSUB middle
            ON RASTER 240 GOSUB low
            ON RASTER L GOSUB top
            VSYNC : VSYNC
            F = 0 : NA = 0 : NB = 0 : NC = 0
            again:
            VSYNC
            F = F + 1
            {{each}}
            IF (F AND 7) = 0 THEN L = 201 - L : ON RASTER L GOSUB top
            FOR W = 1000 TO 1010
              IF (W * 37 + S) / 37 <> W + S / 37 THEN BAD = BAD + 1
            NEXT
            IF (F AND 63) = 0 THEN GOSUB check
            GOTO again
            check: RETURN
            top:
              P = PEEK(53266) - 98
              IF P > 5 THEN LATE = LATE + 1
              NA = NA + 1
              RETURN
            middle:
              Q = PEEK(53266) - 169
              IF Q > 2 THEN LATE = LATE + 1
              V = V * 3 / (NB AND 7) + RANDOM(9)
              NB = NB + 1
              RETURN
            low:
              R = PEEK(53266) - 239
              IF R > 2 THEN LATE = LATE + 1
              NC = NC + 1
              RETURN
            """);
        var build = await new KsbBuilder(new KickAssemblerRunner(java!, jar!)).BuildAsync(_project, cancellationToken: ct);
        Assert.True(build.Success, string.Join('\n', build.Diagnostics) + build.Output);
        Assert.Empty(build.Diagnostics);
        ViceSymbols.WriteLabelsOnly(_project.ViceSymbolsPath, _project.DebugLabelsPath);
        var info = _project.Language.LoadDebugInfo(_project);
        var line = File.ReadLines(_project.EntryPath).TakeWhile(l => !l.StartsWith("check:", StringComparison.Ordinal)).Count() + 1;

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var process = ViceLauncher.Start(vice!, _project.RunImagePath, _project.DebugLabelsPath, port, ["-default", "-warp", "-sounddev", "dummy"]);
        try
        {
            var pauses = System.Threading.Channels.Channel.CreateUnbounded<PauseInfo>();
            await using var session = await DebugSession.AttachAsync(port, info, [new SourceLocation(_project.EntryPath, line)], process, cancellationToken: ct);
            session.Paused += p => pauses.Writer.TryWrite(p);
            var before = new Dictionary<string, int>();
            for (var i = 0; i < 8; i++)
            {
                await pauses.Reader.ReadAsync(ct).AsTask().WaitAsync(TimeSpan.FromSeconds(60), ct);
                async Task<int> Read(string name)
                {
                    var address = info.Labels.First(l => l.Name == name).Address;
                    var bytes = await session.ReadMemoryAsync(address, (ushort)(address + 1), ct);
                    return bytes[0] | (bytes[1] << 8);
                }

                Assert.Equal((0, 0), (await Read("var_bad") & 0xff, await Read("var_late") & 0xff));

                // Slow programs take several frames for each round, but every subroutine runs in every frame.
                var counts = new[] { await Read("var_na"), await Read("var_nb"), await Read("var_nc") };
                Assert.True(counts.Max() - counts.Min() <= 1, string.Join(", ", counts));
                var frame = await Read("rt_frame") & 0xff;
                if (before.TryGetValue("frame", out var last))
                {
                    Assert.InRange((byte)(counts[0] - before["count"] - (frame - last) + 1), 0, 2);
                }

                (before["frame"], before["count"]) = (frame, counts[0]);
                await session.ContinueAsync(ct);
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
