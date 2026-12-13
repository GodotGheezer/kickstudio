using System.Diagnostics;
using KickStudio.Core.Assets;
using KickStudio.Core.Build;
using KickStudio.Core.Projects;
using KickStudio.Core.Tools;

namespace KickStudio.Core.Tests;

public sealed class BitmapTests
{
    private static int Rgb(int colour) => (int)C64Palette.Rgb[colour];

    [Fact]
    public void HiresPixelsUseScreenRamNibbles()
    {
        var bitmap = C64Bitmap.CreateDefault(BitmapMode.Hires); // white on black
        Assert.Equal(0, bitmap.GetColor(9, 0));
        bitmap.Paint(9, 0, 1, out var changed);
        Assert.True(changed);
        Assert.Equal(0b0100_0000, bitmap.Bitmap[8]); // cell 1, row 0, second pixel
        Assert.Equal(1, bitmap.GetColor(9, 0));
    }

    [Fact]
    public void MulticolourPixelsUseBitPairs()
    {
        var bitmap = C64Bitmap.CreateDefault(); // background black, then white, light grey, grey
        bitmap.Paint(1, 0, 15, out _);
        Assert.Equal(0b0010_0000, bitmap.Bitmap[0]); // pixel 1 = bit pair 10 (screen low nibble)
        bitmap.Paint(2, 0, 12, out _);
        Assert.Equal(0b0010_1100, bitmap.Bitmap[0]); // pixel 2 = 11 (colour RAM)
        Assert.Equal(12, bitmap.GetColor(2, 0));
    }

    [Fact]
    public void AFourthColourReplacesTheLeastUsed()
    {
        var bitmap = C64Bitmap.CreateDefault(BitmapMode.Hires);
        bitmap.Paint(0, 0, 2, out _); // no pixel uses slot 1 (white) yet, so red claims it
        Assert.Equal(2, bitmap.GetColor(0, 0));
        Assert.Equal(0, bitmap.GetColor(1, 0));
        bitmap.Paint(1, 0, 2, out _);
        var clash = bitmap.Paint(2, 0, 5, out _); // green: 2 red pixels vs 62 black, so red's slot becomes green
        Assert.True(clash);
        Assert.Equal(5, bitmap.GetColor(0, 0));
        Assert.Equal(5, bitmap.GetColor(2, 0));
        Assert.Equal(0, bitmap.GetColor(3, 0));
    }

    [Fact]
    public void MulticolourNeverRecoloursTheBackground()
    {
        var bitmap = C64Bitmap.CreateDefault();
        for (var i = 0; i < 3; i++)
        {
            bitmap.Paint(i, 0, (byte)(2 + i), out _);
        }

        bitmap.Paint(3, 0, 7, out _);
        Assert.Equal(0, bitmap.BackgroundColor);
        Assert.Equal(0, bitmap.SlotColor(0, 0));
        Assert.Equal(7, bitmap.GetColor(3, 0));
    }

    [Fact]
    public void FillPaintsTheConnectedArea()
    {
        var bitmap = C64Bitmap.CreateDefault(BitmapMode.Hires);
        for (var y = 0; y < 200; y++)
        {
            bitmap.Paint(10, y, 1, out _);
        }

        var filled = bitmap.Fill(0, 0, 2);
        Assert.Equal(10 * 200, filled);
        Assert.Equal(2, bitmap.GetColor(9, 199));
        Assert.Equal(0, bitmap.GetColor(11, 0));
    }

    [Fact]
    public void KoalaAndArtStudioRoundTrip()
    {
        var bitmap = C64Bitmap.CreateDefault();
        bitmap.BackgroundColor = 6;
        bitmap.Paint(5, 5, 2, out _);
        var koala = bitmap.ToKoala();
        Assert.Equal(C64Bitmap.KoalaSize, koala.Length);
        Assert.Equal(0x60, koala[1]);
        var back = C64Bitmap.FromC64File(koala);
        Assert.Equal(BitmapMode.Multicolor, back.Mode);
        Assert.Equal(6, back.BackgroundColor);
        Assert.Equal(2, back.GetColor(5, 5));

        var hires = C64Bitmap.CreateDefault(BitmapMode.Hires);
        hires.BorderColor = 14;
        hires.Paint(100, 100, 7, out _);
        var art = C64Bitmap.FromC64File(hires.ToArtStudio());
        Assert.Equal(BitmapMode.Hires, art.Mode);
        Assert.Equal(14, art.BorderColor);
        Assert.Equal(7, art.GetColor(100, 100));
        Assert.Throws<InvalidDataException>(() => C64Bitmap.FromC64File(new byte[100]));
    }

    [Fact]
    public void ChangingModeKeepsThePicture()
    {
        var bitmap = C64Bitmap.CreateDefault();
        bitmap.Paint(10, 10, 2, out _);
        bitmap.ChangeMode(BitmapMode.Hires);
        Assert.Equal(2, bitmap.GetColor(20, 10));
        Assert.Equal(2, bitmap.GetColor(21, 10));
        Assert.Equal(0, bitmap.GetColor(22, 10));
    }

    [Fact]
    public void OnlyBankedEightKbAddressesWork()
    {
        Assert.True(C64Bitmap.TryParseBitmapAddress(null, out var a) && a == 0x6000);
        Assert.True(C64Bitmap.TryParseBitmapAddress("$6000", out _));
        Assert.False(C64Bitmap.TryParseBitmapAddress("$4000", out _));
        Assert.False(C64Bitmap.TryParseBitmapAddress("$3000", out _));
    }

    [Fact]
    public void ConverterMatchesExactC64Colours()
    {
        // Left half red, right half cyan, top band yellow on a 320x200 picture.
        var pixels = new int[320 * 200];
        for (var y = 0; y < 200; y++)
        {
            for (var x = 0; x < 320; x++)
            {
                pixels[(y * 320) + x] = y < 16 ? Rgb(7) : x < 160 ? Rgb(2) : Rgb(3);
            }
        }

        var hires = BitmapConverter.Convert(pixels, 320, 200, new ConvertOptions { Mode = BitmapMode.Hires, Dither = DitherMode.None, Fit = FitMode.Stretch });
        Assert.Equal(7, hires.GetColor(5, 5));
        Assert.Equal(2, hires.GetColor(5, 100));
        Assert.Equal(3, hires.GetColor(300, 100));

        var mc = BitmapConverter.Convert(pixels, 320, 200, new ConvertOptions { Dither = DitherMode.FloydSteinberg, Fit = FitMode.Stretch });
        Assert.Equal(7, mc.GetColor(2, 5));
        Assert.Equal(2, mc.GetColor(10, 100));
        Assert.Equal(3, mc.GetColor(150, 100));
    }

    [Fact]
    public void ConverterFitsAndDithersAGradientQuickly()
    {
        // A 640x480 grey ramp: fit leaves black bars at the sides of a 4:3 picture on the 8:5 screen.
        var pixels = new int[640 * 480];
        for (var y = 0; y < 480; y++)
        {
            for (var x = 0; x < 640; x++)
            {
                var v = x * 255 / 639;
                pixels[(y * 640) + x] = (v << 16) | (v << 8) | v;
            }
        }

        var timer = Stopwatch.StartNew();
        var mc = BitmapConverter.Convert(pixels, 640, 480, new ConvertOptions());
        timer.Stop();
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(20), $"Conversion took {timer.Elapsed}");
        Assert.Equal(0, mc.GetColor(0, 100));
        Assert.Equal(1, mc.GetColor(145, 100)); // the right end of the ramp is white

        // Ordered dithering mixes greys along the ramp, so a mid-ramp row has more than one colour.
        var row = Enumerable.Range(40, 80).Select(x => mc.GetColor(x, 100)).Distinct().Count();
        Assert.True(row >= 3, $"Only {row} colours along the ramp");
    }

    [Fact]
    public void ExportHasTheShowMacroAndBankLabels()
    {
        var bitmap = C64Bitmap.CreateDefault();
        bitmap.Address = "$6000";
        var asm = BitmapExporter.ToAssembly(bitmap, "pic", new BitmapExporter.Files("a.bin", "b.bin", "c.bin"), "assets/pic.bitmap.json");
        Assert.Contains("* = $6000 \"pic bitmap\"", asm);
        Assert.Contains(".label PIC_SCREEN_RAM = $4400", asm);
        Assert.Contains(".label PIC_DD00 = 2", asm);
        Assert.Contains(".label PIC_D016 = $18", asm);
        Assert.Contains(".macro pic_show()", asm);

        bitmap.Address = "$4000";
        Assert.Throws<InvalidDataException>(() => BitmapExporter.ToAssembly(bitmap, "pic", new BitmapExporter.Files("a", "b", "c"), "x"));
    }

    [Fact]
    public void AutoPlacedCharsetsSkipTheBitmap()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-bitmap-").FullName;
        try
        {
            var project = KickProject.Create(dir, "demo");
            new C64Bitmap { Address = "$2000" }.Save(Path.Combine(dir, "assets", "pic.bitmap.json"));
            new CharSet().Save(Path.Combine(dir, "assets", "font.charset.json"));

            Assert.Empty(AssetPipeline.Run(project));
            var charset = File.ReadAllText(Path.Combine(project.GeneratedDirectory, "font.charset.asm"));
            Assert.Contains(".if (* <= $470f && * + 2047 >= $2000) {", charset);
            Assert.Contains("* = $4800 \"font charset\"", charset);

            // The default address ($6000) also reserves the screen RAM its show macro fills at $4400.
            new C64Bitmap().Save(Path.Combine(dir, "assets", "pic.bitmap.json"));
            AssetPipeline.Run(project);
            charset = File.ReadAllText(Path.Combine(project.GeneratedDirectory, "font.charset.asm"));
            Assert.Contains(">= $4400", charset);
            Assert.Contains(">= $6000", charset);
            Assert.Empty(AssetNames.Reserved);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void KickErrorsWithoutAPositionStillShow()
    {
        const string Output = "parsing\nflex pass 1\nError: In segment 'Default' the memoryblock 'pic bitmap' ($2000-$470f) overlaps 'font charset' ($2000-$324f)\n";
        Assert.StartsWith("Error: In segment 'Default'", KickAssemblerRunner.KickErrorMessage(Output, 1));
        Assert.Equal("Kick Assembler stopped with exit code 3.", KickAssemblerRunner.KickErrorMessage(string.Empty, 3));
    }

    [Fact]
    public void FliColoursChangeEveryLine()
    {
        Assert.Equal(0, C64Bitmap.FliScreenOf(8));
        Assert.Equal(4, C64Bitmap.FliScreenOf(196));
        Assert.Equal(4, C64Bitmap.FliScreenOf(199)); // no badlines below raster $f7

        foreach (var mode in new[] { BitmapMode.Fli, BitmapMode.Afli })
        {
            var bitmap = C64Bitmap.CreateDefault(mode);
            for (var y = 0; y < 8; y++)
            {
                // A new colour on every line of one cell: no clash, because each line has its own screen.
                Assert.False(bitmap.Paint(40, y, (byte)(2 + y), out _));
            }

            for (var y = 0; y < 8; y++)
            {
                Assert.Equal(2 + y, bitmap.GetColor(40, y));
            }

            Assert.False(bitmap.Paint(0, 0, 2, out var changed)); // FLI bug column
            Assert.False(changed);
            Assert.Equal(mode == BitmapMode.Fli ? 0 : 15, bitmap.GetColor(0, 0)); // the bug shows light grey; multicolour background pixels survive

            var back = C64Bitmap.FromJson(bitmap.ToJson());
            Assert.Equal(5, back.GetColor(40, 3));
            Assert.Equal(0, back.GetColor(41, 3));
        }
    }

    [Fact]
    public void ConverterUsesEveryFliLine()
    {
        // A different colour on every line: FLI shows it exactly (past the bug columns); plain multicolour can't.
        var pixels = new int[320 * 200];
        for (var y = 0; y < 200; y++)
        {
            for (var x = 0; x < 320; x++)
            {
                pixels[(y * 320) + x] = Rgb(1 + (y % 15));
            }
        }

        var options = new ConvertOptions { Mode = BitmapMode.Fli, Dither = DitherMode.None, Fit = FitMode.Stretch, Background = 0 };
        var fli = BitmapConverter.Convert(pixels, 320, 200, options);
        // Lines 196-199 share one screen (no badlines below raster $f7), so the last cell row can't be exact.
        for (var y = 0; y < 192; y++)
        {
            Assert.Equal(1 + (y % 15), fli.GetColor(80, y));
        }

        Assert.Equal(0, fli.GetColor(2, 50)); // bug columns left as background

        var afli = BitmapConverter.Convert(pixels, 320, 200, options with { Mode = BitmapMode.Afli });
        Assert.Equal(1 + (100 % 15), afli.GetColor(200, 100));

        var mc = BitmapConverter.Convert(pixels, 320, 200, options with { Mode = BitmapMode.Multicolor });
        Assert.True(Enumerable.Range(0, 8).Count(y => mc.GetColor(80, y) != 1 + (y % 15)) > 0);
    }

    [Fact]
    public void FliExportHasTheDisplayInterrupt()
    {
        var bitmap = C64Bitmap.CreateDefault(BitmapMode.Fli);
        var asm = BitmapExporter.ToAssembly(bitmap, "pic", new BitmapExporter.Files("a.bin", "b.bin", "c.bin"), "x");
        Assert.Contains("* = $4000 \"pic FLI screens\"", asm);
        Assert.Contains("* = $6000 \"pic bitmap\"", asm);
        Assert.Contains("pic_fli_d018_pal: .fill 211, $08 | (((i + 3) & 7) << 4)", asm);
        Assert.Contains("pic_fli_d011_pal: .fill 211, $38 | ((i + 6) & 7)", asm);
        Assert.Contains("pic_fli_d018_ntsc: .fill 211, $08 | (((i + 6) & 7) << 4)", asm);
        Assert.Contains("pic_fli_d011_ntsc: .fill 211, $38 | ((i + 1) & 7)", asm);
        Assert.Contains("sta pic_fli_irq2_lo + 1", asm);
        Assert.Contains("cpx #211", asm);
        Assert.Contains("jsr pic_fli_init", asm);
        Assert.Contains("pic_colors:", asm);
        Assert.Equal([(0x4000, BitmapExporter.FliCodeEnd)], BitmapExporter.ReservedRanges(bitmap));

        bitmap.Timing = VideoTiming.Pal;
        asm = BitmapExporter.ToAssembly(bitmap, "pic", new BitmapExporter.Files("a.bin", "b.bin", "c.bin"), "x");
        Assert.Contains("pic_fli_irq2_pal:", asm);
        Assert.DoesNotContain("_ntsc", asm);
        bitmap.Timing = VideoTiming.Ntsc;
        asm = BitmapExporter.ToAssembly(bitmap, "pic", new BitmapExporter.Files("a.bin", "b.bin", "c.bin"), "x");
        Assert.Contains("lda #<pic_fli_irq2_ntsc", asm);
        Assert.DoesNotContain("_pal", asm);
        Assert.Equal(VideoTiming.Ntsc, C64Bitmap.FromJson(bitmap.ToJson()).Timing);

        bitmap.ChangeMode(BitmapMode.Afli);
        asm = BitmapExporter.ToAssembly(bitmap, "pic", new BitmapExporter.Files("a.bin", "b.bin", "c.bin"), "x");
        Assert.Contains(".label PIC_D016 = $08", asm);
        Assert.DoesNotContain("pic_colors:", asm);
    }

    [Fact]
    public void PipelineExportsBitmaps()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-bitmap-").FullName;
        try
        {
            var project = KickProject.Create(dir, "demo");
            var bitmap = C64Bitmap.CreateDefault();
            bitmap.Paint(0, 0, 2, out _);
            bitmap.Save(Path.Combine(dir, "assets", "pic.bitmap.json"));

            Assert.Empty(AssetPipeline.Run(project));
            Assert.Equal(8000, File.ReadAllBytes(Path.Combine(project.GeneratedDirectory, "pic.bitmap.bin")).Length);
            Assert.Equal(1000, File.ReadAllBytes(Path.Combine(project.GeneratedDirectory, "pic.bitmap.colors.bin")).Length);
            Assert.Contains("#import \"pic.bitmap.asm\"", File.ReadAllText(Path.Combine(project.GeneratedDirectory, AssetPipeline.AssetsInclude)));

            var fli = C64Bitmap.CreateDefault(BitmapMode.Fli);
            fli.Paint(40, 1, 2, out _);
            fli.Save(Path.Combine(dir, "assets", "pic.bitmap.json"));
            Assert.Empty(AssetPipeline.Run(project));
            var screens = File.ReadAllBytes(Path.Combine(project.GeneratedDirectory, "pic.bitmap.screen.bin"));
            Assert.Equal(8 * 1024, screens.Length);
            Assert.Equal(fli.FliScreens![C64Bitmap.Cells + 10], screens[1024 + 10]); // screen 1, cell 10
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task BitmapAssemblesWithKickAssembler()
    {
        var jar = Environment.GetEnvironmentVariable("KICKASS_JAR");
        var java = JavaLocator.Find();
        Assert.SkipWhen(string.IsNullOrEmpty(jar) || java is null, "Set KICKASS_JAR to run Kick Assembler integration tests.");
        var dir = Directory.CreateTempSubdirectory("kickstudio-bitmap-").FullName;
        try
        {
            var project = KickProject.Create(dir, "demo");
            var bitmap = C64Bitmap.CreateDefault();
            bitmap.Paint(0, 0, 2, out _);
            bitmap.Save(Path.Combine(dir, "assets", "pic.bitmap.json"));
            File.WriteAllText(project.EntryPath, File.ReadAllText(project.EntryPath).Replace("sei", "sei\n        pic_show()"));

            var result = await new KickAssemblerRunner(java!, jar!).BuildAsync(project, cancellationToken: TestContext.Current.CancellationToken);

            Assert.True(result.Success, result.Output);
            var prg = File.ReadAllBytes(project.ProgramPath);
            var load = prg[0] | (prg[1] << 8);
            Assert.Equal(bitmap.Bitmap[0], prg[2 + 0x6000 - load]);
            Assert.True(prg.AsSpan().IndexOf(new byte[] { 0xa9, 0x3b, 0x8d, 0x11, 0xd0 }) >= 0, "lda #$3b / sta $d011 not found");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
