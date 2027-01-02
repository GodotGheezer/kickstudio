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
        var from = Path.Combine(ExampleProjectTests.FindExample("alien-dodge"), "assets");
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
    [InlineData(OutputFormat.Crt, CartridgeType.EasyFlash, true)]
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
            Assert.Equal("Parts need somewhere to load from. In Build > Project Options, choose D64, or CRT with the type Magic Desk or EasyFlash.", Error(Program));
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
        var list = rom.AsSpan(KsbCartridge.DirectoryOffset(CartridgeType.MagicDesk));
        Assert.Equal([0x00, 0x20, 3, 0], list[2..6].ToArray());
        Assert.Equal([0x34, 0x60, 0x34, 0x12], list[8..12].ToArray());
        var first = (list[0] * 0x2000) + ((list[1] - 0x80) * 0x100);
        var second = (list[6] * 0x2000) + ((list[7] - 0x80) * 0x100);
        Assert.Equal([1, 2, 3, 0], rom[first..(first + 4)]);
        Assert.Equal(7, rom[second]);
        Assert.Equal(second + 0x1234, rom.Length);
    }

    [Fact]
    public void AnEasyFlashStartsInItsFirstBank()
    {
        var rom = KsbCartridge.ToRom(CartridgeType.EasyFlash, [1, 8, .. Enumerable.Repeat((byte)9, 0x5000)], [[0x00, 0x20, 1, 2, 3], [0x34, 0x60, .. Enumerable.Repeat((byte)7, 0x4234)]]);

        // Where the processor starts, and the end of the program. Its first byte goes to $0801, and the loader copies whole pages.
        Assert.Equal([0x44, 0xff, 0x00, 0xff, 0x44, 0xff], rom[0x3ffa..0x4000]);
        Assert.Equal(0x40, rom[0x3f44]);
        Assert.Equal((0x51, 0x01, 0x58), (rom[0x3f90], rom[0x3fcc], rom[0x3fd0]));
        Assert.Equal(0, rom[0x4000]);
        Assert.All(rom[0x4001..0x9001], b => Assert.Equal(9, b));

        // Bank, page, address and length of each part's file.
        Assert.Equal([2, 0x91, 0x00, 0x20, 3, 0, 2, 0x92, 0x34, 0x60, 0x34, 0x42], rom[..12]);
        Assert.Equal([1, 2, 3, 0], rom[0x9100..0x9104]);
        Assert.Equal(7, rom[0x9200]);
        Assert.Equal(0x9200 + 0x4234, rom.Length);
    }

    [Theory]
    [InlineData(OutputFormat.D64, CartridgeType.MagicDesk)]
    [InlineData(OutputFormat.Crt, CartridgeType.MagicDesk)]
    [InlineData(OutputFormat.Crt, CartridgeType.EasyFlash)]
    public async Task PartsTakeTurnsInMemory(OutputFormat format, CartridgeType cartridge)
    {
        var jar = Environment.GetEnvironmentVariable("KICKASS_JAR");
        var vice = Environment.GetEnvironmentVariable("VICE_PATH");
        var java = JavaLocator.Find();
        Assert.SkipWhen(string.IsNullOrEmpty(jar) || java is null || string.IsNullOrEmpty(vice), "Set KICKASS_JAR and VICE_PATH to run this test.");
        var ct = TestContext.Current.CancellationToken;
        _project.Manifest.Target.Format = format;
        _project.Manifest.Target.Cartridge = cartridge;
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

    [Fact]
    public void CodeAndItsTextsGoWithThePart()
    {
        var result = Convert("""
            PRINT "BOTH"
            GOSUB HOWL
            END
            PART WOLF
            HOWL:
              PRINT "BOTH" : PRINT "HOWL"
              RETURN
            END PART
            """);
        Assert.Empty(result.Diagnostics);
        Assert.Equal("parts/wolf.prg", Assert.Single(result.Output!.Parts).FileName);
        var text = result.Output.Text;
        var part = text[text.IndexOf(".segment Part_wolf_1", StringComparison.Ordinal)..];
        Assert.Contains("lbl_howl:", part);
        Assert.Contains("text_2:", part);
        Assert.DoesNotContain("text_1:", part);
        Assert.Contains("lda #1\n        jsr rt_part_load\n        jsr lbl_howl", text);
    }

    [Theory]
    [InlineData("GOSUB SAFE", "jsr lbl_safe")]
    [InlineData("GOSUB MAPS", "jsr rt_part_call")]
    [InlineData("GOSUB FAR", "jsr rt_part_call")]
    [InlineData("GOSUB OINK", "jsr rt_part_call")]
    [InlineData("GOSUB NEAR", "jsr lbl_near")]
    [InlineData("GOTO OINK", "jmp rt_part_load")]
    [InlineData("GOTO MAPS", "jmp lbl_maps")]
    [InlineData("ON N GOTO OINK, NEAR", "jmp rt_part_load")]
    public void APartIsOnlyLoadedAgainWhenItMayBeGone(string jump, string code)
    {
        var result = Convert($"""
            DIM N AS BYTE : N = 1
            END
            SAFE: PRINT N : RETURN
            MAPS: IF N = 1 THEN LOAD PART PIGS
            RETURN
            FAR: GOSUB MAPS : RETURN
            PART WOLF
              {jump}
              END
              NEAR: RETURN
            END PART
            PART PIGS
              OINK: RETURN
            END PART
            """);
        Assert.Empty(result.Diagnostics);
        var text = result.Output!.Text;
        Assert.Contains(code, text[text.IndexOf(".segment Part_wolf_1", StringComparison.Ordinal)..text.IndexOf(".segment Part_pigs_1", StringComparison.Ordinal)]);
    }

    [Theory]
    [InlineData("PART WOLF\nDRAW PIGS_ROOM\nEND PART\nPART PIGS = PIGS_ROOM", "This would load the part PIGS in place of WOLF, with the code that is running. Go there with GOTO or GOSUB, to code in the part PIGS or outside the parts.")]
    [InlineData("PART WOLF\nPRINT 1", "This PART has no END PART.")]
    [InlineData("END PART", "END PART without PART.")]
    [InlineData("PART WOLF\nIF 1 = 1 THEN\nEND PART\nEND IF", "The IF on line 2 needs its END IF before this END PART.")]
    [InlineData("PART WOLF\nPART PIGS\nEND PART", "The PART on line 1 needs its END PART first.")]
    [InlineData("WHILE 1 = 1\nPART PIGS\nWEND", "The code of a part can't be inside a WHILE.")]
    public void MistakesWithCodeAreExplained(string program, string message) => Assert.Equal(message, Error(program));

    [Theory]
    [InlineData(OutputFormat.D64)]
    [InlineData(OutputFormat.Crt)]
    public async Task CodeTakesTurnsInMemory(OutputFormat format)
    {
        // Each stop is a BASIC line that changes N, with what N is before it.
        const string Program = """
            DIM N AS BYTE, T AS BYTE
            GOSUB HOWL
            N = N + 1
            PART WOLF
              N = N + 10
              GOSUB SHOW_PIGS
              N = N + 10
              GOSUB OINK
              N = N + 10
              FOR T = 1 TO 2 : ON T GOSUB HOWL, OINK : NEXT
              N = N + 10
              ON 2 GOTO HOWL, TROT
              HOWL:
              PRINT "HOWL" : N = N + 1
              RETURN
            END PART
            SHOW_PIGS:
              DRAW PIGS_ROOM
              N = N + 1
              RETURN
            PART PIGS
              OINK:
              PRINT "OINK" : N = N + 1
              RETURN
              TROT:
              N = N + 100
            END PART
            N = N + 1
            END
            """;
        (int Line, int Before)[] stops = [(14, 0), (3, 1), (5, 2), (19, 12), (7, 13), (23, 23), (9, 24), (14, 34), (23, 35), (11, 36), (26, 46), (28, 146)];
        await Debug("PART PIGS = PIGS_ROOM\n" + Program, format, stops.Select(s => s.Line + 1).Distinct(), async (session, next, ct) =>
        {
            var n = session.DebugInfo.Labels.Single(l => l.Name == "var_n").Address;
            foreach (var (line, before) in stops)
            {
                var pause = await next();
                Assert.Equal((line + 1, before), (pause.Location?.Line ?? 0, (int)(await session.ReadMemoryAsync(n, n, ct))[0]));
                await session.ContinueAsync(ct);
            }
        });

        // Step Into follows the program from one part to another.
        await Debug("PART PIGS = PIGS_ROOM\n" + Program, format, [13], async (session, next, ct) =>
        {
            Assert.Equal(13, (await next()).Location?.Line);
            await session.StepIntoAsync(ct);
            Assert.Equal(27, (await next()).Location?.Line);
            await session.StepOverAsync(ct);
            Assert.Equal(29, (await next()).Location?.Line);
        });
    }

    private void MoveBook(string story, string address)
    {
        var path = Path.Combine(_dir, "assets", $"{story}_book.bitmap.json");
        var bitmap = Assets.C64Bitmap.Load(path);
        bitmap.Address = address;
        bitmap.Save(path);
    }

    [Fact]
    public void TwoBitmapsBelowTheKernalNeedParts()
    {
        MoveBook("wolf", "$e000");
        MoveBook("pigs", "$e000");
        Assert.Equal("WOLF_BOOK and PIGS_BOOK are both at $e000. Give one of them another address, or put them in different parts.", Error("SHOW WOLF_BOOK\nSHOW PIGS_BOOK").Replace("PIGS_BOOK and WOLF_BOOK", "WOLF_BOOK and PIGS_BOOK", StringComparison.Ordinal));
        Assert.Empty(Convert("PART WOLF = WOLF_BOOK\nPART PIGS = PIGS_BOOK\nSHOW WOLF_BOOK\nSHOW PIGS_BOOK").Diagnostics);
    }

    [Theory]
    [InlineData(OutputFormat.Prg, "")]
    [InlineData(OutputFormat.D64, "PART PIGS = PIGS_ROOM : PART WOLF = WOLF_BOOK")]
    [InlineData(OutputFormat.Crt, "PART PIGS = PIGS_ROOM : PART WOLF = WOLF_BOOK")]
    public async Task ABitmapCanBeBelowTheKernal(OutputFormat format, string parts)
    {
        MoveBook("wolf", "$e000");
        var bitmap = Assets.C64Bitmap.Load(Path.Combine(_dir, "assets", "wolf_book.bitmap.json"));
        var pixels = bitmap.Bitmap.Sum(b => b);
        var screen = bitmap.Screen.Sum(b => b);
        Assert.NotEqual(0, pixels * screen);
        await Debug($$"""
            {{parts}}
            DIM P AS WORD, S AS WORD, BIG(4000) AS BYTE
            DRAW PIGS_ROOM : SHOW WOLF_BOOK
            ASM
                sei
                lda #$34
                sta $01
                .for (var page = 0; page < 32; page++) {
                    ldx #0
                !:  lda $e000 + page * $100, x
                    clc
                    adc var_p
                    sta var_p
                    bcc !+
                    inc var_p + 1
                !:  inx
                    .if (page == 31) { cpx #$40 }
                    bne !--
                }
                .for (var page = 0; page < 4; page++) {
                    ldx #0
                !:  lda $d000 + page * $100, x
                    clc
                    adc var_s
                    sta var_s
                    bcc !+
                    inc var_s + 1
                !:  inx
                    .if (page == 3) { cpx #$e8 }
                    bne !--
                }
                lda #$36
                sta $01
                cli
            END ASM
            P = P + 0
            """, format, [36], async (session, next, ct) =>
        {
            await next();
            async Task<int> Word(string name)
            {
                var at = session.DebugInfo.Labels.Single(l => l.Name == name).Address;
                var bytes = await session.ReadMemoryAsync(at, (ushort)(at + 1), ct);
                return bytes[0] | (bytes[1] << 8);
            }

            Assert.Equal((pixels & 0xffff, screen & 0xffff), (await Word("var_p"), await Word("var_s")));
            Assert.Equal(bitmap.ColorRam.Select(c => c & 15), (await session.ReadMemoryAsync(0xd800, 0xdbe7, ct)).Select(c => c & 15));
            Assert.Equal(0, (await session.ReadMemoryAsync(0xdd00, 0xdd00, ct))[0] & 3);
        });
    }

    [Fact]
    public async Task AMapThatLoadsAgainHasItsOwnTiles() => await Debug("""
        PART WOLF = WOLF_ROOM : PART PIGS = PIGS_ROOM
        DIM A AS BYTE, B AS BYTE, C AS BYTE, D AS BYTE, E AS BYTE
        DRAW WOLF_ROOM
        A = TILE(4, 4) : B = 1 : IF A = 1 THEN B = 2
        TILE(4, 4) = B
        DRAW WOLF_ROOM : C = TILE(4, 4)
        LOAD PART PIGS
        TILE(4, 4) = B : D = TILE(4, 4)
        DRAW WOLF_ROOM : E = TILE(4, 4)
        BORDER 0
        DRAW PIGS_ROOM
        """, OutputFormat.D64, [10], async (session, next, ct) =>
    {
        await next();
        async Task<int> Byte(string name)
        {
            var address = _project.Language.LoadDebugInfo(_project).Labels.First(l => l.Name == name).Address;
            return (await session.ReadMemoryAsync(address, address, ct))[0];
        }

        var (a, b) = (await Byte("var_a"), await Byte("var_b"));
        Assert.NotEqual(a, b);
        Assert.Equal((b, 0, a), (await Byte("var_c"), await Byte("var_d"), await Byte("var_e")));
    });

    [Fact]
    public async Task ASoundCanBeHeld()
    {
        File.Copy(Path.Combine(ExampleProjectTests.FindExample("alien-dodge"), "assets", "effects.sound.json"), Path.Combine(_dir, "assets", "effects.sound.json"));
        await Debug("""
            DIM I AS BYTE
            SOUND SHOOT ON : GOSUB later
            I = I
            SOUND SHOOT ON : GOSUB later
            I = I
            SOUND SHOOT OFF : GOSUB later
            I = I
            END
            later:
            FOR I = 1 TO 150 : VSYNC : NEXT
            RETURN
            """, OutputFormat.Prg, [3, 5, 7], async (session, next, ct) =>
        {
            var held = _project.Language.LoadDebugInfo(_project).Labels.First(l => l.Name == "kp_held").Address;
            foreach (var expected in new[] { true, true, false })
            {
                await next();
                Assert.Equal(expected, (await session.ReadMemoryAsync(held, (ushort)(held + 2), ct)).Any(b => b != 0));
                await session.ContinueAsync(ct);
            }
        });
    }

    /// <summary>While a part loads, the cartridge covers memory that interrupts use.</summary>
    [Theory]
    [InlineData(CartridgeType.MagicDesk)]
    [InlineData(CartridgeType.EasyFlash)]
    public async Task InterruptsRunWhileAPartLoads(CartridgeType cartridge) => await Debug("""
        PART WOLF = WOLF_ROOM : PART PIGS = PIGS_ROOM
        DIM Z(35000) AS BYTE, N AS WORD, I AS WORD, BAD AS BYTE, SEEN AS BYTE, LOADS AS BYTE
        FOR I = 34000 TO 34255 : Z(I) = 85 : NEXT
        ON RASTER 60 GOSUB look
        ON RASTER 140 GOSUB look
        ON RASTER 220 GOSUB look
        FOR I = 1 TO 300
          LOAD PART WOLF
          LOAD PART PIGS
        NEXT
        BORDER 0 : IF N = 1 THEN DRAW WOLF_ROOM : DRAW PIGS_ROOM
        END
        look:
          N = N + 1
          IF Z(34000 + (N AND 255)) <> 85 THEN BAD = BAD + 1
          IF PEEK(1) <> 54 THEN SEEN = 1
          RETURN
        """, OutputFormat.Crt, [11], async (session, next, ct) =>
    {
        await next();
        var labels = _project.Language.LoadDebugInfo(_project).Labels;
        async Task<int> Byte(string name)
        {
            var address = labels.First(l => l.Name == name).Address;
            return (await session.ReadMemoryAsync(address, address, ct))[0];
        }

        Assert.InRange(labels.First(l => l.Name == "var_z").Address + 34000, 0xa000, 0xbf00);
        Assert.Equal((0, 0), (await Byte("var_bad"), await Byte("var_seen")));
        Assert.True(await Byte("var_n") + (await Byte("var_n") << 8) > 0);
    }, cartridge);

    [Theory]
    [InlineData("SAVE GAME A$", "A saved game can't have text. Put the characters of A$ in an array of BYTE with ASC, and save that.")]
    [InlineData("DIM A(5) AS BYTE\nSAVE GAME A", "A is an array. Write A() to save all of it.")]
    [InlineData("DIM A AS BYTE\nSAVE GAME A()", "A is not an array. Leave out the parentheses.")]
    [InlineData("SAVE GAME A()", "A() needs a DIM that says how big it is.")]
    [InlineData("DIM A(5) AS BYTE\nSAVE GAME A(1)", "A saved game has whole arrays. Write A().")]
    [InlineData("CONST A = 1\nSAVE GAME A", "A is a constant, so there is nothing to save.")]
    [InlineData("SAVE GAME ST", "ST belongs to the C64. Put it in a variable, and save that.")]
    [InlineData("X = 1 : SAVE GAME X, X", "X is in the list twice.")]
    [InlineData("DIM A(8185) AS BYTE, B AS BYTE\nSAVE GAME A(), B", "This saves 8,187 bytes, and a saved game can have 8,186.")]
    [InlineData("X = 1 : Y = 1 : SAVE GAME X, Y\nLOAD GAME Y, X", "Every SAVE GAME and LOAD GAME needs the same variables in the same order. Line 1 has X, Y.")]
    public void MistakesInSavedGamesAreExplained(string program, string message)
    {
        _project.Manifest.Target.Format = OutputFormat.Crt;
        _project.Manifest.Target.Cartridge = CartridgeType.EasyFlash;
        Assert.Equal(message, Error(program));
    }

    [Theory]
    [InlineData(OutputFormat.Prg, CartridgeType.EasyFlash, false)]
    [InlineData(OutputFormat.D64, CartridgeType.EasyFlash, false)]
    [InlineData(OutputFormat.Crt, CartridgeType.MagicDesk, false)]
    [InlineData(OutputFormat.Crt, CartridgeType.EasyFlash, true)]
    public void SavedGamesGoToADiskWithoutAnEasyFlash(OutputFormat format, CartridgeType cartridge, bool flash)
    {
        _project.Manifest.Target.Format = format;
        _project.Manifest.Target.Cartridge = cartridge;
        var result = Convert("X = 1 : SAVE GAME X");
        Assert.Empty(result.Diagnostics);
        Assert.Equal(flash, result.Output!.SavesGames);
        Assert.Equal(flash, result.Output.Text.Contains("SAVE_BANK", StringComparison.Ordinal));
        Assert.Equal(!flash, result.Output.Text.Contains("SAVE_FILE", StringComparison.Ordinal));
        Assert.Empty(KsbConverter.Convert("X = 1 : SAVE GAME X", _project.EntryPath, KsbAssets.Read(_project), forExport: true).Diagnostics);
    }

    [Fact]
    public void SavedGamesHaveTheLastBanksOfTheCartridge()
    {
        byte[] program = [1, 8, 9];
        var part = new byte[0x6000 + 2];
        Assert.Equal("eapi"u8.ToArray(), KsbCartridge.ToRom(CartridgeType.EasyFlash, program, [], savesGames: true)[0x3800..0x3804]);
        Assert.Equal(0xff, KsbCartridge.ToRom(CartridgeType.EasyFlash, program)[0x3800]);
        var many = Enumerable.Repeat(part, 37).ToList();
        Assert.True(KsbCartridge.ToRom(CartridgeType.EasyFlash, program, many).Length > 56 * 0x4000);
        Assert.Contains("With SAVE GAME, an EasyFlash has room for 917,504.", Assert.Throws<InvalidDataException>(() => KsbCartridge.ToRom(CartridgeType.EasyFlash, program, many, savesGames: true)).Message);
    }

    /// <summary>
    /// 40 saves of 4 KB fill both halves of the memory for them and need two or three erases. The variables are where the
    /// cartridge shows up, and an interrupt looks at them all the time.
    /// </summary>
    /// <param name="ownDriver">True to use KickStudio's driver for the flash. VICE has its own, and puts that in its place.</param>
    /// <param name="used">True when the memory for the saves still has something of another game.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task GamesCanBeSavedOnAnEasyFlash(bool ownDriver, bool used) => await Debug("""
        DIM GAP(2000) AS BYTE, Z(35000) AS BYTE, N AS WORD, I AS WORD, J AS WORD, BAD AS WORD, SEEN AS BYTE, FIRST AS BYTE, T AS BYTE
        DIM LEVEL AS BYTE, SCORES(9) AS WORD, MAP(1500) AS WORD, LIVES AS INTEGER
        FOR I = 34000 TO 34255 : Z(I) = 85 : NEXT
        ON RASTER 60 GOSUB look
        ON RASTER 140 GOSUB look
        LEVEL = 77 : LOAD GAME LEVEL, SCORES(), MAP(), SPEED, LIVES
        FIRST = ST : IF LEVEL <> 77 THEN BAD = 1000
        FOR I = 1 TO 40
          LEVEL = I : LIVES = -I : SPEED = I + 0.5 : SCORES(9) = I * 1000 : MAP(0) = I : MAP(1500) = I * 7
          SAVE GAME LEVEL, SCORES(), MAP(), SPEED, LIVES
          IF ST <> 0 THEN BAD = BAD OR 1
          LEVEL = 0 : LIVES = 0 : SPEED = 0 : SCORES(9) = 0 : MAP(0) = 0 : MAP(1500) = 0
          LOAD GAME LEVEL, SCORES(), MAP(), SPEED, LIVES
          IF ST <> 0 THEN BAD = BAD OR 2
          IF LEVEL <> I THEN BAD = BAD OR 4
          IF LIVES + I <> 0 THEN BAD = BAD OR 8
          IF SPEED <> I + 0.5 THEN BAD = BAD OR 16
          IF SCORES(9) <> I * 1000 THEN BAD = BAD OR 32
          IF MAP(0) <> I OR MAP(1500) <> I * 7 THEN BAD = BAD OR 64
        NEXT
        BORDER 0
        END
        look:
          N = N + 1
          IF Z(34000 + (N AND 255)) <> 85 THEN SEEN = SEEN + 1
          IF PEEK(1) <> 54 THEN SEEN = SEEN + 1
          RETURN
        """, OutputFormat.Crt, [21], async (session, next, ct) =>
    {
        await next();
        var labels = _project.Language.LoadDebugInfo(_project).Labels;
        async Task<int> Word(string name, int offset = 0)
        {
            var address = labels.First(l => l.Name == name).Address + offset;
            var bytes = await session.ReadMemoryAsync((ushort)address, (ushort)(address + 1), ct);
            return bytes[0] | bytes[1] << 8;
        }

        Assert.InRange(labels.First(l => l.Name == "var_z").Address + 34000, 0xa000, 0xbf00);
        Assert.Equal((0, 0, 64), (await Word("var_bad"), await Word("var_seen") & 0xff, await Word("var_first") & 0xff));
        Assert.True(await Word("var_n") > 0);
    }, CartridgeType.EasyFlash, image =>
    {
        var crt = File.ReadAllBytes(image).ToList();
        if (ownDriver)
        {
            crt[crt.ToArray().AsSpan().IndexOf("\u0065apiKICK"u8)] = 0;
        }

        for (var bank = 56; used && bank < 64; bank++)
        {
            crt.AddRange([.. "CHIP"u8, 0, 0, 0x40, 0x10, 0, 2, 0, (byte)bank, 0x80, 0, 0x40, 0, .. Enumerable.Repeat((byte)0x55, 0x4000)]);
        }

        File.WriteAllBytes(image, [.. crt]);
    }, seconds: 240);   // a save waits for the beam, so 40 of them take minutes on a C64

    /// <summary>With sprites, music and raster lines, which all want the time that the KERNAL needs for the drive.</summary>
    [Theory]
    [InlineData(8)]
    [InlineData(16)]
    public async Task GamesCanBeSavedOnADisk(int sprites) => await Debug($"""
        {(sprites > 8 ? $"DIM SPRITE({sprites - 1})" : "MUSIC MENU.GAME")}
        DIM LEVEL AS BYTE, SCORES(9) AS WORD, MAP(400) AS WORD, LIVES AS INTEGER, I AS BYTE, N AS WORD, BAD AS WORD, FIRST AS BYTE
        FOR I = 0 TO {sprites - 1} : SPRITE I, HERO.SHIP_BODY, 40 + (I AND 7) * 30, 90 + I * 6 : NEXT : VSYNC
        POKE $D017, 255
        DIM T AS BYTE, LAST AS BYTE, GAP AS BYTE, MOST AS BYTE, LINE AS BYTE, LATEST AS BYTE
        POKE $DD04, $C8 : POKE $DD05, $4C : POKE $DD06, 255 : POKE $DD07, 255 : POKE $DD0F, $51 : POKE $DD0E, $11
        LAST = PEEK($DD06)
        ON RASTER 60 GOSUB look
        ON RASTER 140 GOSUB look
        LEVEL = 77 : LOAD GAME LEVEL, SCORES(), MAP(), SPEED, LIVES
        FIRST = ST : IF LEVEL <> 77 THEN BAD = 1000
        FOR I = 1 TO 3
          LEVEL = I : LIVES = -I : SPEED = I + 0.5 : SCORES(9) = I * 1000 : MAP(0) = I : MAP(400) = I * 7
          SAVE GAME LEVEL, SCORES(), MAP(), SPEED, LIVES
          IF ST <> 0 THEN BAD = BAD OR 1
          LEVEL = 0 : LIVES = 0 : SPEED = 0 : SCORES(9) = 0 : MAP(0) = 0 : MAP(400) = 0
          LOAD GAME LEVEL, SCORES(), MAP(), SPEED, LIVES
          IF ST <> 0 THEN BAD = BAD OR 2
          IF LEVEL <> I OR LIVES + I <> 0 OR SPEED <> I + 0.5 THEN BAD = BAD OR 4
          IF SCORES(9) <> I * 1000 OR MAP(0) <> I OR MAP(400) <> I * 7 THEN BAD = BAD OR 8
        NEXT
        VSYNC : VSYNC
        BORDER 0
        END
        look:
          N = N + 1
          T = PEEK($DD06) : GAP = LAST - T : LAST = T
          IF GAP > MOST THEN MOST = GAP
          LINE = PEEK($D012) : IF LINE > LATEST THEN LATEST = LINE
          RETURN
        """, OutputFormat.D64, [23], async (session, next, ct) =>
    {
        await next();
        var labels = _project.Language.LoadDebugInfo(_project).Labels;
        async Task<int> Byte(string name) => (await session.ReadMemoryAsync((ushort)labels.First(l => l.Name == name).Address, (ushort)labels.First(l => l.Name == name).Address, ct))[0];
        Assert.Equal((0, 0, 64), (await Byte("var_bad"), await Byte("var_level") - 3, await Byte("var_first")));
        Assert.True(await Byte("var_n") > 0);

        // A timer counts the frames. The interrupts, and with them the music, never have to wait for the drive.
        Assert.InRange(await Byte("var_most"), 1, 2);

        // Neither does what ON RASTER does, so the picture doesn't flicker. A line or two are the time until LATEST is read.
        Assert.InRange(await Byte("var_latest"), 139, 143);

        // The sprites are back.
        Assert.Equal(255, (await session.ReadMemoryAsync(0xd015, 0xd015, ct))[0]);
    });

    [Fact]
    public async Task AFullDiskKeepsTheSaveBefore() => await Debug("""
        DIM LEVEL AS BYTE, MAP(1500) AS WORD, FIRST AS BYTE, SECOND AS BYTE, THIRD AS BYTE
        LEVEL = 1 : SAVE GAME LEVEL, MAP() : FIRST = ST
        LEVEL = 2 : SAVE GAME LEVEL, MAP() : SECOND = ST
        LOAD GAME LEVEL, MAP() : THIRD = ST
        BORDER 0
        """, OutputFormat.D64, [5], async (session, next, ct) =>
    {
        await next();
        var labels = _project.Language.LoadDebugInfo(_project).Labels;
        async Task<int> Byte(string name) => (await session.ReadMemoryAsync((ushort)labels.First(l => l.Name == name).Address, (ushort)labels.First(l => l.Name == name).Address, ct))[0];
        Assert.Equal((0, 128, 0, 1), (await Byte("var_first"), await Byte("var_second"), await Byte("var_third"), await Byte("var_level")));
    }, prepare: image =>
    {
        // Only track 1 has free blocks, enough for one save.
        var disk = File.ReadAllBytes(image);
        disk.AsSpan(0x16500 + 8, 34 * 4).Clear();
        File.WriteAllBytes(image, disk);
    });

    private async Task Debug(string program, OutputFormat format, IEnumerable<int> breakpoints, Func<DebugSession, Func<Task<PauseInfo>>, CancellationToken, Task> check, CartridgeType cartridge = CartridgeType.MagicDesk, Action<string>? prepare = null, int seconds = 60)
    {
        var jar = Environment.GetEnvironmentVariable("KICKASS_JAR");
        var vice = Environment.GetEnvironmentVariable("VICE_PATH");
        var java = JavaLocator.Find();
        Assert.SkipWhen(string.IsNullOrEmpty(jar) || java is null || string.IsNullOrEmpty(vice), "Set KICKASS_JAR and VICE_PATH to run this test.");
        var ct = TestContext.Current.CancellationToken;
        _project.Manifest.Target.Format = format;
        _project.Manifest.Target.Cartridge = cartridge;
        _project.Save();
        File.WriteAllText(_project.EntryPath, program);
        var build = await new KsbBuilder(new KickAssemblerRunner(java!, jar!)).BuildAsync(_project, cancellationToken: ct);
        Assert.True(build.Success, string.Join('\n', build.Diagnostics) + build.Output);
        Assert.Empty(build.Diagnostics);
        prepare?.Invoke(_project.RunImagePath);
        ViceSymbols.WriteLabelsOnly(_project.ViceSymbolsPath, _project.DebugLabelsPath);

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var process = ViceLauncher.Start(vice!, _project.RunImagePath, _project.DebugLabelsPath, port, ["-default", "-warp", "-sounddev", "dummy"]);
        try
        {
            var pauses = System.Threading.Channels.Channel.CreateUnbounded<PauseInfo>();
            await using var session = await DebugSession.AttachAsync(port, _project.Language.LoadDebugInfo(_project), breakpoints.Select(b => new SourceLocation(_project.EntryPath, b)), process, cancellationToken: ct);
            session.Paused += p => pauses.Writer.TryWrite(p);
            await check(session, () => pauses.Reader.ReadAsync(ct).AsTask().WaitAsync(TimeSpan.FromSeconds(seconds), ct), ct);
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
