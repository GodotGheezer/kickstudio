using System.Net;
using System.Net.Sockets;
using KickStudio.Core.Basic;
using KickStudio.Core.Build;
using KickStudio.Core.Debugging;
using KickStudio.Core.Languages;
using KickStudio.Core.Projects;
using KickStudio.Core.Tools;

namespace KickStudio.Core.Tests;

/// <summary>PART and LOAD PART, with a project that has the assets of Alien Dodge for two stories.</summary>
public sealed class KsbPartsTests : IDisposable
{
    private const string TwoParts = "PART WOLF = WOLF_*\nPART PIGS = PIGS_ROOM, PIGS_CAST, PIGS_BOOK\nPART PIGS = PIGS_SONG\n";

    private readonly string _dir = Directory.CreateTempSubdirectory("kickstudio-parts-").FullName;
    private readonly KickProject _project;

    public KsbPartsTests()
    {
        _project = KickProject.Create(_dir, "tales", ProjectLanguage.KickStudioBasic);
        var from = Path.Combine(ExampleProjectTests.FindExamples(), "alien-dodge", "assets");
        void Copy(string file, string to, Func<string, string>? change = null)
        {
            var text = File.ReadAllText(Path.Combine(from, file));
            File.WriteAllText(Path.Combine(_dir, "assets", to), change?.Invoke(text) ?? text);
        }

        Copy("sprites.sprites.json", "hero.sprites.json");
        Copy("music.song.json", "menu.song.json");
        foreach (var story in new[] { "wolf", "pigs" })
        {
            Copy("font.charset.json", $"{story}_font.charset.json", t => t.Replace("\"multiColor1\": 11", story == "wolf" ? "\"multiColor1\": 2" : "\"multiColor1\": 5", StringComparison.Ordinal));
            Copy("playfield.map.json", $"{story}_room.map.json", t => t.Replace("\"font.charset.json\"", $"\"{story}_font.charset.json\"", StringComparison.Ordinal));
            Copy("sprites.sprites.json", $"{story}_cast.sprites.json", t => story == "wolf" ? t : t.Replace("\"color\": 1,", "\"color\": 7,", StringComparison.Ordinal));
            Copy("title.bitmap.json", $"{story}_book.bitmap.json", t => story == "wolf" ? t : t.Replace("AAAoKiooKCg", "VVVoKiooKCg", StringComparison.Ordinal));
            Copy("music.song.json", $"{story}_song.song.json");
        }

        _project.Manifest.Target.Format = OutputFormat.D64;
        _project.Save();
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

    private string Error(string text)
    {
        var result = Convert(text);
        Assert.Null(result.Output);
        return Assert.Single(result.Diagnostics).Message;
    }

    [Fact]
    public void APartHasAFileForEachPlaceInMemory()
    {
        var result = Convert(TwoParts + """
            DRAW WOLF_ROOM : SPRITE 0, WOLF_CAST.SHIP_BODY, 100, 100 : MUSIC WOLF_SONG.GAME
            LOAD PART PIGS
            SHOW PIGS_BOOK : SPRITE 1, HERO.SHIP_BODY, 100, 100
            """);
        Assert.Empty(result.Diagnostics);
        Assert.Equal(["WOLF", "WOLF.2", "PIGS"], result.Output!.Parts.Select(p => p.DiskName));
        Assert.Equal("parts/wolf.2.prg", result.Output.Parts[1].FileName);

        // The charset goes with its map, and what the program doesn't use is left out.
        var text = result.Output.Text;
        var wolf = text[text.IndexOf(".segment Part_wolf_1", StringComparison.Ordinal)..text.IndexOf(".segment Part_wolf_2", StringComparison.Ordinal)];
        Assert.Contains("wolf_font.charset.asm", wolf);
        Assert.Contains("wolf_cast.sprites.asm", wolf);
        Assert.DoesNotContain("wolf_book", text);
        Assert.True(text.IndexOf("hero.sprites.asm", StringComparison.Ordinal) < text.IndexOf(".segment", StringComparison.Ordinal));
    }

    [Fact]
    public void ACharsetThatIsAlsoUsedOutsideThePartStaysInMemory()
    {
        var map = Path.Combine(_dir, "assets", "pigs_room.map.json");
        File.WriteAllText(map, File.ReadAllText(map).Replace("pigs_font", "wolf_font", StringComparison.Ordinal));
        var result = Convert("PART WOLF = WOLF_ROOM\nDRAW WOLF_ROOM : DRAW PIGS_ROOM");
        Assert.Empty(result.Diagnostics);
        var text = result.Output!.Text;
        Assert.True(text.IndexOf("wolf_font.charset.asm", StringComparison.Ordinal) < text.IndexOf(".segment", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("LOAD PART BEAR", "There is no part BEAR. Say what is in it first: PART BEAR = the names of its assets.")]
    [InlineData("PART WOLF = WOLF_ROOM\nDRAW WOLF_ROOM\nLOAD PART BEAR", "There is no part BEAR. The program has WOLF.")]
    [InlineData("PART WOLF = WOLF_ROOM\nPART PIGS = WOLF_ROOM, PIGS_ROOM\nDRAW WOLF_ROOM : DRAW PIGS_ROOM", "WOLF_ROOM is already in the part WOLF. What two parts need stays out of both, and is then always in memory.")]
    [InlineData("PART WOLF = BEAR_*, WOLF_ROOM\nDRAW WOLF_ROOM", "No asset's name begins with BEAR_.")]
    [InlineData("PART WOLF = WOLF_CAST.SHIP_BODY, WOLF_ROOM\nDRAW WOLF_ROOM", "A part takes a whole sheet or song: WOLF_CAST.")]
    [InlineData("PART TALES = WOLF_ROOM\nDRAW WOLF_ROOM", "The program is already called TALES on the disk. Give the part another name.")]
    [InlineData("PART A_VERY_LONG_NAME = WOLF_ROOM\nDRAW WOLF_ROOM", "The part is a file on the disk, so its name can have 14 characters.")]
    [InlineData("PART BOTH = WOLF_BOOK, PIGS_BOOK\nSHOW WOLF_BOOK : SHOW PIGS_BOOK", "WOLF_BOOK and PIGS_BOOK would be in the same memory at the same time. Give one of the bitmaps another address, or put them in different parts.")]
    public void MistakesAreExplained(string program, string message) => Assert.Equal(message, Error(program));

    [Theory]
    [InlineData(OutputFormat.Prg, CartridgeType.Normal8K, false)]
    [InlineData(OutputFormat.Crt, CartridgeType.Normal8K, false)]
    [InlineData(OutputFormat.Crt, CartridgeType.MagicDesk, true)]
    public void PartsNeedSomewhereToLoadFrom(OutputFormat format, CartridgeType cartridge, bool works)
    {
        _project.Manifest.Target.Format = format;
        _project.Manifest.Target.Cartridge = cartridge;
        const string Program = "PART WOLF = WOLF_ROOM\nDRAW WOLF_ROOM";
        if (works)
        {
            Assert.Empty(Convert(Program).Diagnostics);
        }
        else
        {
            Assert.Equal("Parts need somewhere to load from. In Build > Project Options, choose D64, or CRT with the type Magic Desk.", Error(Program));
        }
    }

    [Fact]
    public void AnEmptyPartIsNoted() =>
        Assert.Equal("The program doesn't use anything in the part WOLF, so it stays empty.", Assert.Single(Convert("PART WOLF = WOLF_*\nLOAD PART WOLF").Diagnostics).Message);

    [Fact]
    public void TheSizeOfTheSoundPlayerIsKnown() =>
        // The program steps around the bitmaps of its parts, so it has to know.
        Assert.InRange(KsbAssets.Read(_project).Sound!.Size, 1500, 4000);

    [Fact]
    public void ACartridgeHasAListOfTheFiles()
    {
        var rom = KsbCartridge.ToRom(CartridgeType.MagicDesk, [1, 8, .. new byte[0x3000]], [[0x00, 0x20, 1, 2, 3], [0x34, 0x60, .. Enumerable.Repeat((byte)7, 0x1234)]]);
        var list = rom.AsSpan(KsbCartridge.DirectoryOffset);
        Assert.Equal([0x00, 0x20, 3, 0], list[2..6].ToArray());
        Assert.Equal([0x34, 0x60, 0x34, 0x12], list[8..12].ToArray());
        var first = (list[0] * 0x2000) + ((list[1] - 0x80) * 0x100);
        var second = (list[6] * 0x2000) + ((list[7] - 0x80) * 0x100);
        Assert.Equal([1, 2, 3, 0], rom[first..(first + 4)]);
        Assert.Equal(7, rom[second]);
        Assert.Equal(second + 0x1234, rom.Length);
    }

    [Theory]
    [InlineData(OutputFormat.D64)]
    [InlineData(OutputFormat.Crt)]
    public async Task PartsTakeTurnsInMemory(OutputFormat format)
    {
        var jar = Environment.GetEnvironmentVariable("KICKASS_JAR");
        var vice = Environment.GetEnvironmentVariable("VICE_PATH");
        var java = JavaLocator.Find();
        Assert.SkipWhen(string.IsNullOrEmpty(jar) || java is null || string.IsNullOrEmpty(vice), "Set KICKASS_JAR and VICE_PATH to run this test.");
        var ct = TestContext.Current.CancellationToken;
        _project.Manifest.Target.Format = format;
        _project.Manifest.Target.Cartridge = CartridgeType.MagicDesk;
        _project.Save();
        File.WriteAllText(_project.EntryPath, TwoParts + """
            DIM N AS BYTE
            MUSIC MENU.TITLE : SPRITE 0, HERO.SHIP_BODY, 100, 100
            LOAD PART WOLF
            again:
              SHOW WOLF_BOOK : DRAW WOLF_ROOM : SPRITE 1, WOLF_CAST.SHIP_BODY, 50, 50 : MUSIC WOLF_SONG.GAME
              N = 1
              SHOW PIGS_BOOK : DRAW PIGS_ROOM : SPRITE 1, PIGS_CAST.SHIP_BODY, 50, 50 : MUSIC PIGS_SONG.GAME
              N = 2
              GOTO again
            """);
        var build = await new KsbBuilder(new KickAssemblerRunner(java!, jar!)).BuildAsync(_project, cancellationToken: ct);
        Assert.True(build.Success, string.Join('\n', build.Diagnostics) + build.Output);
        Assert.Empty(build.Diagnostics);
        ViceSymbols.WriteLabelsOnly(_project.ViceSymbolsPath, _project.DebugLabelsPath);
        var info = _project.Language.LoadDebugInfo(_project);

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var process = ViceLauncher.Start(vice!, _project.RunImagePath, _project.DebugLabelsPath, port, ["-default", "-warp", "-sounddev", "dummy"]);
        try
        {
            var pauses = System.Threading.Channels.Channel.CreateUnbounded<PauseInfo>();
            await using var session = await DebugSession.AttachAsync(port, info, [new SourceLocation(_project.EntryPath, 9), new SourceLocation(_project.EntryPath, 11)], process, cancellationToken: ct);
            session.Paused += p => pauses.Writer.TryWrite(p);
            foreach (var part in new[] { "wolf", "pigs", "wolf" })
            {
                var pause = await pauses.Reader.ReadAsync(ct).AsTask().WaitAsync(TimeSpan.FromSeconds(60), ct);
                Assert.Equal(part == "wolf" ? 9 : 11, pause.Location?.Line);
                foreach (var file in new[] { $"{part}.prg", $"{part}.2.prg", $"{part}.3.prg" })
                {
                    var prg = await File.ReadAllBytesAsync(Path.Combine(_project.OutputDirectory, "parts", file), ct);
                    var start = prg[0] | (prg[1] << 8);
                    Assert.Equal(prg[2..], await session.ReadMemoryAsync((ushort)start, (ushort)(start + prg.Length - 3), ct));
                }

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
