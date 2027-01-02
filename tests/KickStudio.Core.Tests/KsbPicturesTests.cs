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

/// <summary>Sprites over bitmaps, STREAM, PATCH, SHOW with rows and SPRITE with objects.</summary>
public sealed class KsbPicturesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kickstudio-pictures-").FullName;
    private readonly KickProject _project;

    public KsbPicturesTests()
    {
        _project = KickProject.Create(_dir, "pictures", ProjectLanguage.KickStudioBasic);
        _project.Manifest.Target.Format = OutputFormat.Crt;
        _project.Manifest.Target.Cartridge = CartridgeType.MagicDesk;
        _project.Save();
        Sheet(12, 2).Save(Asset("small.sprites.json"));
        Sheet(300, 3).Save(Asset("big.sprites.json"));
        foreach (var (name, address) in new[] { ("mid", "$6000"), ("up", "$a000"), ("high", "$e000"), ("other", "$e000") })
        {
            var bitmap = C64Bitmap.CreateDefault();
            bitmap.Address = address;
            for (var i = 0; i < bitmap.Bitmap.Length; i++)
            {
                bitmap.Bitmap[i] = (byte)((i * 7) + name.Length);
            }

            for (var i = 0; i < C64Bitmap.Cells; i++)
            {
                (bitmap.Screen[i], bitmap.ColorRam[i]) = ((byte)((i * 3) + name.Length), (byte)((i + name.Length) & 15));
            }

            bitmap.Save(Asset(name + ".bitmap.json"));
        }

        new CharSet { Mode = CharSetMode.Ecm }.Save(Asset("font.charset.json"));
        File.Copy(Path.Combine(ExampleProjectTests.FindExample("alien-dodge"), "assets", "gameover.screen.json"), Asset("words.screen.json"));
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

    private string Asset(string name) => Path.Combine(_dir, "assets", name);

    /// <summary>A sheet whose sprites all differ, with two objects side by side of some sprites, and animations of both.</summary>
    private static SpriteSheet Sheet(int count, int wide)
    {
        var sheet = new SpriteSheet();
        for (var i = 0; i < count; i++)
        {
            sheet.Sprites.Add(new Sprite { Name = $"s{i}", Color = (byte)(1 + (i % 15)), Multicolor = i % 2 == 1, Data = [.. Enumerable.Range(0, Sprite.DataSize).Select(b => (byte)((i * 31) + (b * 5) + (i >> 3)))] });
        }

        for (var o = 0; o < 3; o++)
        {
            sheet.Objects.Add(new SpriteObject { Name = $"o{o}", Columns = o == 2 ? 1 : wide, Rows = 1, Layers = { new SpriteLayer { Sprites = [.. Enumerable.Range(count - 9 + (o * 3), o == 2 ? 1 : wide)] } } });
        }

        sheet.Animations.Add(new SpriteAnimation { Name = "spin", Frames = [0, count - 1, 3] });
        sheet.Animations.Add(new SpriteAnimation { Name = "all", Frames = [.. Enumerable.Range(0, count)] });
        sheet.Animations.Add(new SpriteAnimation { Name = "walk", Frames = [0, 1, 2], OfObjects = true });
        return sheet;
    }

    private KsbConverter.Result Convert(string text) => KsbConverter.Convert(text, _project.EntryPath, KsbAssets.Read(_project));

    private string Code(string text)
    {
        var result = Convert(text);
        Assert.Empty(result.Diagnostics);
        return result.Output!.Text;
    }

    [Fact]
    public void ProgramsWithoutAnyOfThisStayAsTheyWere()
    {
        var text = Code("SHOW WORDS : SPRITE 0, SMALL.S1, 50, 60");
        Assert.DoesNotContain("rt_image", text);
        Assert.DoesNotContain("rt_picture", text);
        Assert.DoesNotContain("rt_text_row", text);
        Assert.Contains("rt_image_find:", Code("SHOW HIGH : SPRITE 0, SMALL.S1, 50, 60"));
        Assert.DoesNotContain("rt_image", Code("SHOW HIGH"));
    }

    [Fact]
    public void OnlyTheCellsOfAPatchAreInTheProgram()
    {
        var text = Code("SHOW HIGH\nPATCH OTHER, 30, 9, 3, 2\nPATCH OTHER, 30, 9, 3, 2");
        Assert.Contains("patch_other_30_9_3_2:\n        .byte 3, 2\n        .word 3120, 390\n", text);
        Assert.Single(text.Split('\n'), l => l.StartsWith("patch_other", StringComparison.Ordinal));
        Assert.DoesNotContain("other.bitmap.asm", Code("SHOW HIGH : PATCH OTHER, 30, 9, 3, 2"));
    }

    [Fact]
    public void AStreamedSheetIsNotInMemory()
    {
        var result = Convert("STREAM BIG\nSPRITE 1, BIG.S299, 50, 60");
        Assert.Empty(result.Diagnostics);
        Assert.DoesNotContain("big.sprites.asm", result.Output!.Text);
        Assert.Equal(["big.sprites.bin"], result.Output.Streams);
    }

    [Theory]
    [InlineData("PATCH = 1 : STREAM = 2 : PRINT PATCH + STREAM")]
    [InlineData("DIM PATCH(5) AS BYTE, STREAM$\nPATCH(1) = 2 : STREAM$ = \"A\" : PRINT PATCH(1); STREAM$")]
    public void TheNewWordsCanStillBeVariables(string program) => Code(program);

    [Theory]
    [InlineData("PATCH OTHER, 1, 2, 3, 4", "1:1", "the program shows none")]
    [InlineData("SHOW HIGH : PATCH OTHER, 38, 2, 3, 4", "1:26", "the columns are 0 to 39")]
    [InlineData("SHOW HIGH : PATCH OTHER, 1, 2, 3", "1:13", "PATCH")]
    [InlineData("A = 3 : SHOW HIGH : PATCH OTHER, A, 2, 3, 4", "1:34", "have to be fixed")]
    [InlineData("SHOW HIGH : PATCH WORDS, 1, 2, 3, 4", "1:19", "PETSCII screen")]
    [InlineData("SHOW HIGH : PATCH NONE, 1, 2, 3, 4", "1:19", "There is no bitmap NONE")]
    [InlineData("SHOW HIGH, 25", "1:12", "1 to 24 rows")]
    [InlineData("SHOW WORDS, 10", "1:13", "Only a bitmap")]
    [InlineData("A = 3 : SHOW HIGH, A", "1:20", "has to be fixed")]
    [InlineData("STREAM BIG\nPART P = BIG\nSPRITE 0, BIG.S1, 1, 2", "1:8", "is in the part P too")]
    [InlineData("STREAM NONE", "1:8", "There is no sprite sheet NONE")]
    [InlineData("SPRITE 7, SMALL.O0, 1, 2", "1:8", "is 2 sprites, from number 7 to 8, and the last one is 7. Begin with a number from 0 to 6, or begin the program with DIM SPRITE(23).")]
    [InlineData("SPRITE 0, SMALL.O0(1), 1, 2", "1:11", "single object")]
    [InlineData("SPRITE 0, SMALL.WALK, 1, 2", "1:11", "needs a frame: SMALL.WALK(0)")]
    public void MistakesShowWhereTheyAre(string program, string place, string message)
    {
        var error = Assert.Single(Convert(program).Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains(message, error.Message);
        Assert.Equal(place, $"{error.Line}:{error.Column}");
    }

    [Theory]
    [InlineData(OutputFormat.Prg, CartridgeType.Normal8K)]
    [InlineData(OutputFormat.D64, CartridgeType.Normal8K)]
    [InlineData(OutputFormat.Crt, CartridgeType.Normal16K)]
    public void StreamNeedsACartridgeWithRoom(OutputFormat format, CartridgeType cartridge)
    {
        _project.Manifest.Target.Format = format;
        _project.Manifest.Target.Cartridge = cartridge;
        Assert.Contains("Magic Desk or EasyFlash", Assert.Single(Convert("STREAM BIG\nSPRITE 0, BIG.S1, 1, 2").Diagnostics).Message);
    }

    [Theory]
    [InlineData("MID", 8)]
    [InlineData("UP", 8)]
    [InlineData("HIGH", 8)]
    [InlineData("MID", 24)]
    [InlineData("UP", 24)]
    [InlineData("HIGH", 24)]
    public async Task SpritesShowOverBitmaps(string picture, int sprites) => await Debug($"""
        DIM {(sprites == 8 ? "I AS BYTE" : "SPRITE(23), I AS BYTE")}
        SPRITE 0, SMALL.S5, 60, 60 : SHOW {picture}
        FOR I = 0 TO 30 : SPRITE 1, SMALL.SPIN(I), 90, 60 : SPRITE 2, SMALL.O0, 120, 60 : SPRITE 4, SMALL.WALK(I), 180, 60 : VSYNC : NEXT
        VSYNC : VSYNC
        done: GOTO done
        """, 5, CartridgeType.MagicDesk, async session =>
    {
        var sheet = SpriteSheet.Load(Asset("small.sprites.json"));
        int[] expected = [5, 0, 3, 4, 3, 4];
        await CheckSprites(session, sheet, expected, picture switch { "MID" => 0x4000, "UP" => 0x8000, _ => 0xc000 });
    });

    [Theory]
    [InlineData(CartridgeType.MagicDesk, "SHOW HIGH")]
    [InlineData(CartridgeType.EasyFlash, "SHOW HIGH")]
    [InlineData(CartridgeType.MagicDesk, "SHOW MID")]
    [InlineData(CartridgeType.EasyFlash, "BORDER 0")]
    public async Task SpritesComeFromTheCartridge(CartridgeType cartridge, string show) => await Debug($"""
        STREAM BIG
        DIM I AS WORD
        PART ONE = UP
        {show}
        FOR I = 0 TO 31 : SPRITE 0, BIG.SPIN(I), 60, 60 : SPRITE 1, BIG.WALK(I AND 1), 90, 60 : SPRITE 4, BIG.S257, 180, 60 : VSYNC : NEXT
        VSYNC : VSYNC
        done: GOTO done
        SHOW UP
        """, 7, cartridge, async session => await CheckSprites(session, SpriteSheet.Load(Asset("big.sprites.json")), [299, 294, 295, 296, 257], show switch { "SHOW HIGH" => 0xc000, "SHOW MID" => 0x4000, _ => 0 }));

    /// <summary>
    /// A bitmap at $e000 has its sprites below the I/O chips, which are off while one is copied. The KERNAL's interrupt then must not
    /// write its $7f for the keyboard to the sprite at $dc00, and still has to count the time and read the keys.
    /// </summary>
    [Theory]
    [InlineData(CartridgeType.MagicDesk, "")]
    [InlineData(CartridgeType.EasyFlash, "")]
    [InlineData(CartridgeType.MagicDesk, "MOUSE ON 2")]
    public async Task TheKeyboardLeavesSpritesBelowItAlone(CartridgeType cartridge, string mouse) => await Debug($"""
        STREAM BIG
        DIM I AS WORD, J AS BYTE
        {mouse}
        SHOW HIGH
        FOR I = 0 TO 34 : SPRITE I AND 7, BIG.ALL(I), 30 + I, 60 : NEXT
        VSYNC
        ASM
                lda rt_frame
                sta $a2
        END ASM
        FOR J = 1 TO 20 : FOR I = 40 TO 290 : SPRITE 3 + (I AND 3), BIG.ALL(I), 200, 100 : NEXT : NEXT
        done: GOTO done
        """, 12, cartridge, async session =>
    {
        var frame = (ushort)_project.Language.LoadDebugInfo(_project).Labels.First(l => l.Name == "rt_frame").Address;
        var frames = (await session.ReadMemoryAsync(frame, frame, Ct))[0];
        Assert.InRange((byte)(frames - (await session.ReadMemoryAsync(0xa2, 0xa2, Ct))[0]), 0, 1);
        await session.WriteMemoryAsync(1, [0x34], Ct);
        var pointers = (await session.ReadMemoryAsync(0xd3f8, 0xd3ff, Ct)).ToArray();
        Assert.Equal(0xdc00, 0xc000 + (pointers[7] * 64));
        var sheet = SpriteSheet.Load(Asset("big.sprites.json"));
        foreach (var (i, image) in new[] { (7, 31), (0, 32), (1, 33), (2, 34) })
        {
            Assert.Equal(sheet.Sprites[image].Data, (await session.ReadMemoryAsync((ushort)(0xc000 + (pointers[i] * 64)), (ushort)(0xc000 + (pointers[i] * 64) + 62), Ct)).ToArray());
        }
    });

    /// <summary>
    /// While a flash chip takes a command, the VIC-II sees the cartridge at $3000 of its memory. That must not happen while the beam
    /// is on the screen. Here are eight empty sprites in pairs, at $3000, which only touch when there is something else for a moment.
    /// </summary>
    [Fact]
    public async Task SavingOnAnEasyFlashDoesNotShow() => await Debug("""
        DIM I AS BYTE, A(200) AS BYTE, B(200) AS BYTE, TOUCHED AS BYTE
        FOR I = 0 TO 199 : A(I) = I : B(I) = I : NEXT
        FOR I = 0 TO 62 : POKE $3000 + I, 0 : NEXT
        FOR I = 0 TO 7
        POKE 2040 + I, 192 : POKE $D000 + I * 2, 100 : POKE $D001 + I * 2, 60 + (I AND 6) * 21
        NEXT
        POKE $D017, 255 : POKE $D01D, 255 : POKE $D015, 255
        VSYNC : VSYNC : TOUCHED = PEEK($D01E)
        SAVE GAME A()
        TOUCHED = PEEK($D01E)
        FOR I = 0 TO 199 : A(I) = 0 : NEXT
        LOAD GAME A()
        done: GOTO done
        """, 13, CartridgeType.EasyFlash, async session =>
    {
        var labels = _project.Language.LoadDebugInfo(_project).Labels;
        async Task<byte[]> Bytes(string name, int count)
        {
            var start = labels.First(l => l.Name == name).Address;
            return (await session.ReadMemoryAsync((ushort)start, (ushort)(start + count - 1), Ct)).ToArray();
        }

        Assert.Equal([0], await Bytes("var_touched", 1));
        Assert.Equal(await Bytes("var_b", 200), await Bytes("var_a", 200));
    });

    [Theory]
    [InlineData("MID")]
    [InlineData("HIGH")]
    public async Task PatchesChangeOnlyTheirCells(string picture) => await Debug($"""
        SHOW {picture}
        PATCH OTHER, 30, 9, 3, 2 : PATCH OTHER, 0, 24, 40, 1
        SHOW {picture}
        done: GOTO done
        """, 4, CartridgeType.MagicDesk, async session =>
    {
        var before = C64Bitmap.Load(Asset(picture.ToLowerInvariant() + ".bitmap.json"));
        var patch = C64Bitmap.Load(Asset("other.bitmap.json"));
        static bool In(int cell) => cell >= 24 * 40 || (cell / 40 is 9 or 10 && cell % 40 is >= 30 and < 33);
        var colors = await session.ReadMemoryAsync(0xd800, 0xd800 + C64Bitmap.Cells - 1, Ct);
        await session.WriteMemoryAsync(1, [0x34], Ct);
        var address = picture == "MID" ? 0x6000 : 0xe000;
        var screen = picture == "MID" ? 0x4400 : 0xd000;
        Assert.Equal(before.Bitmap.Select((b, i) => In(i / 8) ? patch.Bitmap[i] : b), (await session.ReadMemoryAsync((ushort)address, (ushort)(address + 7999), Ct)).ToArray());
        Assert.Equal(before.Screen.Select((b, i) => In(i) ? patch.Screen[i] : b), (await session.ReadMemoryAsync((ushort)screen, (ushort)(screen + 999), Ct)).ToArray());
        Assert.Equal(before.ColorRam.Select((b, i) => (byte)(In(i) ? patch.ColorRam[i] : b)), colors.ToArray().Select(c => (byte)(c & 15)));
    });

    /// <summary>A picture's colors can come with a part. Once another part is there, a patch must not write over that.</summary>
    [Fact]
    public async Task APatchLeavesTheNextPartAlone() => await Debug("""
        PART ONE = HIGH
        PART TWO = WORDS
        SHOW HIGH
        LOAD PART TWO
        PATCH OTHER, 0, 0, 40, 25
        done: GOTO done
        SHOW WORDS
        """, 6, CartridgeType.MagicDesk, async session =>
    {
        var words = PetsciiScreen.Load(Asset("words.screen.json"));
        var start = _project.Language.LoadDebugInfo(_project).Labels.First(l => l.Name == "words_screen").Address;
        Assert.Equal(words.Chars, (await session.ReadMemoryAsync((ushort)start, (ushort)(start + 999), Ct)).ToArray());
        Assert.Equal(C64Bitmap.Load(Asset("other.bitmap.json")).ColorRam, (await session.ReadMemoryAsync(0xd800, 0xd800 + 999, Ct)).ToArray().Select(c => (byte)(c & 15)));
    });

    /// <summary>A picture that is always in memory keeps its patch when a part loads, wherever its colors are. A part can also have nothing but sprites.</summary>
    [Theory]
    [InlineData("WORDS", "SHOW WORDS")]
    [InlineData("SMALL", "SPRITE 0, SMALL.S1, 1, 2")]
    public async Task APatchStaysWhenAPartLoads(string asset, string use)
    {
        // Assets in a part make room for every bitmap of the project.
        File.Delete(Asset("up.bitmap.json"));
        await Debug($"""
            PART ONE = {asset}
            SHOW MID
            LOAD PART ONE
            PATCH OTHER, 0, 0, 40, 25
            SHOW MID
            done: GOTO done
            {use}
            """, 6, CartridgeType.MagicDesk, async session =>
        {
            var patch = C64Bitmap.Load(Asset("other.bitmap.json"));
            Assert.Equal(patch.Screen, (await session.ReadMemoryAsync(0x4400, 0x4400 + 999, Ct)).ToArray());
            Assert.Equal(patch.ColorRam, (await session.ReadMemoryAsync(0xd800, 0xd800 + 999, Ct)).ToArray().Select(c => (byte)(c & 15)));
        });
    }

    /// <summary>The cartridge shows up at $8000, so nothing that is needed meanwhile can be there. Here the variables are.</summary>
    [Theory]
    [InlineData(CartridgeType.MagicDesk)]
    [InlineData(CartridgeType.EasyFlash)]
    public async Task SpritesComeFromTheCartridgeWithVariablesBelowIt(CartridgeType cartridge) => await Debug("""
        STREAM BIG
        DIM I AS BYTE, A$
        A$ = "A" + STR$(I)
        SHOW MID : SHOW HIGH
        FOR I = 0 TO 31 : SPRITE 0, BIG.SPIN(I), 60, 60 : SPRITE 1, BIG.WALK(I AND 1), 90, 60 : SPRITE 4, BIG.S257, 180, 60 : VSYNC : NEXT
        VSYNC : VSYNC
        done: GOTO done
        """, 7, cartridge, async session =>
    {
        var labels = _project.Language.LoadDebugInfo(_project).Labels;
        Assert.InRange(labels.First(l => l.Name == "rt_view").Address, 0x8000, 0xbfff);
        Assert.All(labels.Where(l => l.Name == "rt_cartridge"), l => Assert.InRange(l.Address, 0, 0x7fff));
        await CheckSprites(session, SpriteSheet.Load(Asset("big.sprites.json")), [299, 294, 295, 296, 257], 0xc000);
    });

    [Fact]
    public async Task TextScrollsBelowAPicture() => await Debug("""
        DIM I AS BYTE
        SHOW HIGH, 17
        FOR I = 1 TO 12 : PRINT "LINE"; I : NEXT
        PRINT AT 1, 19; "AT";
        done: GOTO done
        """, 5, CartridgeType.MagicDesk, async session =>
    {
        // The last line has a new one below it, so the first of eight rows has line 6.
        var screen = (await session.ReadMemoryAsync(0x0400, 0x07e7, Ct)).ToArray();
        static byte[] Codes(string text) => [.. text.Select(c => (byte)(c is >= 'A' and <= 'Z' ? c - 64 : c))];
        Assert.Equal(Codes("LINE 6  "), screen[(17 * 40)..][..8]);
        Assert.Equal(Codes("LINE 12 "), screen[(23 * 40)..][..8]);
        Assert.Equal(Codes("LATE 8  "), screen[(19 * 40)..][..8]);
        var picture = C64Bitmap.Load(Asset("high.bitmap.json"));
        Assert.Equal(picture.ColorRam[..(17 * 40)], (await session.ReadMemoryAsync(0xd800, 0xd800 + (17 * 40) - 1, Ct)).ToArray().Select(c => (byte)(c & 15)));
    });

    /// <summary>CHARSET and PRINT WRAP change the text, and the picture above it stays.</summary>
    [Theory]
    [InlineData("CHARSET FONT\nSHOW HIGH, 17", true)]
    [InlineData("SHOW HIGH, 17\nCHARSET FONT", true)]
    [InlineData("CHARSET FONT\nSHOW HIGH, 17\nCHARSET OFF", false)]
    public async Task TextBelowAPictureHasTheFontFromCharset(string commands, bool font) => await Debug($"""
        {commands}
        PRINT WRAP 2, 18, 10; "WRAPPED WORDS"
        done: GOTO done
        """, commands.Split('\n').Length + 2, CartridgeType.MagicDesk, async session =>
    {
        var labels = _project.Language.LoadDebugInfo(_project).Labels;
        async Task<int> Value(string name)
        {
            var address = (ushort)labels.First(l => l.Name == name).Address;
            return (await session.ReadMemoryAsync(address, address, Ct))[0];
        }

        var set = labels.First(l => l.Name == "font").Address;
        Assert.Equal((17, 0xe0), (await Value("rt_text_row"), await Value("rt_bitmap")));
        Assert.Equal(font ? 0x11 | ((set & 0x3fff) / 0x400) : 0x15, await Value("rt_text_memory"));
        Assert.Equal(font ? 0x5b : 0x1b, await Value("rt_text_control1"));
        var screen = (await session.ReadMemoryAsync(0x0400, 0x07e7, Ct)).ToArray();
        Assert.Equal("WRAPPED".Select(c => (byte)(c - 64)), screen[((18 * 40) + 2)..][..7]);
        Assert.Equal("WORDS".Select(c => (byte)(c - 64)), screen[((19 * 40) + 2)..][..5]);
        var picture = C64Bitmap.Load(Asset("high.bitmap.json"));
        Assert.Equal(picture.ColorRam[..(17 * 40)], (await session.ReadMemoryAsync(0xd800, 0xd800 + (17 * 40) - 1, Ct)).ToArray().Select(c => (byte)(c & 15)));
    });

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Checks what the VIC-II sees: the 64 bytes at the pointer of each sprite, in the 16 KB at an address.</summary>
    private async Task CheckSprites(DebugSession session, SpriteSheet sheet, int[] expected, int bank)
    {
        var labels = _project.Language.LoadDebugInfo(_project).Labels;
        var shared = labels.Any(l => l.Name == "rt_list_view");
        Assert.Equal(3 - (bank >> 14), (await session.ReadMemoryAsync(0xdd00, 0xdd00, Ct))[0] & 3);
        await session.WriteMemoryAsync(1, [0x34], Ct);
        var start = shared ? labels.First(l => l.Name == (bank == 0 ? "rt_sprite_pointer" : "rt_sprite_view")).Address : bank == 0xc000 ? 0xd3f8 : bank + 0x7f8;
        var pointers = (await session.ReadMemoryAsync((ushort)start, (ushort)(start + expected.Length - 1), Ct)).ToArray();
        for (var i = 0; i < expected.Length; i++)
        {
            var address = bank + (pointers[i] * 64);
            Assert.Equal(sheet.Sprites[expected[i]].Data, (await session.ReadMemoryAsync((ushort)address, (ushort)(address + Sprite.DataSize - 1), Ct)).ToArray());
        }
    }

    private async Task Debug(string program, int line, CartridgeType cartridge, Func<DebugSession, Task> check)
    {
        var jar = Environment.GetEnvironmentVariable("KICKASS_JAR");
        var vice = Environment.GetEnvironmentVariable("VICE_PATH");
        var java = JavaLocator.Find();
        Assert.SkipWhen(string.IsNullOrEmpty(jar) || java is null || string.IsNullOrEmpty(vice), "Set KICKASS_JAR and VICE_PATH to run this test.");
        _project.Manifest.Target.Cartridge = cartridge;
        File.WriteAllText(_project.EntryPath, program);
        var build = await new KsbBuilder(new KickAssemblerRunner(java!, jar!)).BuildAsync(_project, cancellationToken: Ct);
        Assert.True(build.Success, string.Join('\n', build.Diagnostics) + build.Output);
        ViceSymbols.WriteLabelsOnly(_project.ViceSymbolsPath, _project.DebugLabelsPath);

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var process = ViceLauncher.Start(vice!, _project.RunImagePath, _project.DebugLabelsPath, port, ["-default", "-warp", "-sounddev", "dummy"]);
        try
        {
            var paused = new TaskCompletionSource();
            await using var session = await DebugSession.AttachAsync(port, _project.Language.LoadDebugInfo(_project), [new SourceLocation(_project.EntryPath, line)], process, cancellationToken: Ct);
            session.Paused += _ => paused.TrySetResult();
            await paused.Task.WaitAsync(TimeSpan.FromSeconds(60), Ct);
            await check(session);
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
