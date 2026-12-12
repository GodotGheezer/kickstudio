using KickStudio.Core.Assets;
using KickStudio.Core.Build;
using KickStudio.Core.Projects;
using KickStudio.Core.Tools;

namespace KickStudio.Core.Tests;

public sealed class CharSetTests
{
    [Fact]
    public void HiresPixels()
    {
        var set = new CharSet();
        set.SetPixel(1, 0, 0, 1);
        set.SetPixel(1, 7, 7, 1);
        Assert.Equal(0x80, set.Data[8]);
        Assert.Equal(0x01, set.Data[15]);
        Assert.Equal(1, set.GetPixel(1, 7, 7));
    }

    [Fact]
    public void MulticolourOnlyForCharsWithColourBit3()
    {
        var set = new CharSet { Mode = CharSetMode.Multicolor };
        set.Colors[0] = 5;
        set.Colors[1] = 8 + 5;
        Assert.False(set.IsMulticolorChar(0));
        Assert.True(set.IsMulticolorChar(1));
        Assert.Equal(4, set.PixelWidth(1));
        set.SetPixel(1, 0, 0, 3);
        set.SetPixel(1, 1, 0, 1);
        Assert.Equal(0b11_01_00_00, set.Data[8]);
        Assert.Equal((byte)5, set.ColourOf(1, 3));
        Assert.Equal(set.MultiColor1, set.ColourOf(1, 1));
    }

    [Fact]
    public void EcmBackgrounds()
    {
        var set = new CharSet { Mode = CharSetMode.Ecm, BackgroundColor = 0, MultiColor1 = 1, MultiColor2 = 2, Background3 = 3 };
        Assert.Equal(64, set.MaxChars);
        Assert.Equal((byte)3, set.ColourOf(0, 0, ecmBackground: 3));
    }

    [Fact]
    public void TransformsKeepPixels()
    {
        var set = new CharSet();
        set.SetPixel(0, 0, 0, 1);
        set.FlipHorizontal(0);
        Assert.Equal(1, set.GetPixel(0, 7, 0));
        set.FlipVertical(0);
        Assert.Equal(1, set.GetPixel(0, 7, 7));
        set.RotateClockwise(0);
        Assert.Equal(1, set.GetPixel(0, 0, 7));
        set.Shift(0, 1, 1);
        Assert.Equal(1, set.GetPixel(0, 1, 0));
        set.InvertChar(0);
        Assert.Equal(0, set.GetPixel(0, 1, 0));
    }

    [Fact]
    public void JsonRoundTripAndResize()
    {
        var set = new CharSet { Mode = CharSetMode.Multicolor };
        set.SetPixel(3, 2, 2, 1);
        set.Resize(64);
        var back = CharSet.FromJson(set.ToJson());
        Assert.Equal(64, back.Count);
        Assert.Equal(CharSetMode.Multicolor, back.Mode);
        Assert.Equal(1, back.GetPixel(3, 2, 2));
        Assert.Contains("\"mode\": \"multicolor\"", set.ToJson());
    }

    [Fact]
    public void ImportsRawBinary()
    {
        var set = new CharSet();
        var rom = new byte[CharRom.Size];
        rom[8] = 0xaa;
        Assert.Equal(256, set.ImportBinary(rom));
        Assert.Equal(0xaa, set.Data[8]);
    }

    [Fact]
    public void IncludeHasLabelsAndD018()
    {
        var asm = CharSetExporter.ToAssembly(new CharSet { Address = "$3000" }, "font", "font.charset.bin", "font.charset.colors.bin", "assets/font.charset.json");
        Assert.Contains("* = $3000 \"font charset\"", asm);
        Assert.Contains("font: .import binary \"font.charset.bin\"", asm);
        Assert.Contains(".label FONT_D018 = ((font & $3fff) / $0800) * 2", asm);
        Assert.Contains(".label FONT_COUNT = 256", asm);
    }

    [Fact]
    public async Task AutoPlacedCharsetSkipsTheCharacterRomShadow()
    {
        var jar = Environment.GetEnvironmentVariable("KICKASS_JAR");
        var java = JavaLocator.Find();
        Assert.SkipWhen(string.IsNullOrEmpty(jar) || java is null, "Set KICKASS_JAR to run Kick Assembler integration tests.");
        var dir = Directory.CreateTempSubdirectory("kickstudio-chars-").FullName;
        try
        {
            var project = KickProject.Create(dir, "demo");
            new CharSet().Save(Path.Combine(dir, "assets", "font.charset.json"));
            var sheet = SpriteSheet.CreateDefault();
            sheet.Save(Path.Combine(dir, "assets", "hero.sprites.json"));

            var result = await new KickAssemblerRunner(java!, jar!).BuildAsync(project, cancellationToken: TestContext.Current.CancellationToken);

            Assert.True(result.Success, result.Output);
            Assert.DoesNotContain(result.MemoryBlocks, b => !b.IsEmpty && b.End >= 0x1000 && b.Start <= 0x1fff);
            Assert.Contains(result.MemoryBlocks, b => b.Name == "font charset" && b.Start == 0x2000);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void FindsRomFromViceLayout()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-vice-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "bin"));
            Directory.CreateDirectory(Path.Combine(dir, "C64"));
            File.WriteAllBytes(Path.Combine(dir, "C64", "chargen-901225-01.bin"), new byte[CharRom.Size]);
            Assert.Equal(Path.Combine(dir, "C64", "chargen-901225-01.bin"), CharRom.Find(Path.Combine(dir, "bin", "x64sc.exe")));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task CharsetAssemblesWithKickAssembler()
    {
        var jar = Environment.GetEnvironmentVariable("KICKASS_JAR");
        var java = JavaLocator.Find();
        Assert.SkipWhen(string.IsNullOrEmpty(jar) || java is null, "Set KICKASS_JAR to run Kick Assembler integration tests.");
        var dir = Directory.CreateTempSubdirectory("kickstudio-chars-").FullName;
        try
        {
            var project = KickProject.Create(dir, "demo");
            var set = new CharSet { Address = "$3000" };
            set.SetPixel(1, 0, 0, 1);
            set.Save(Path.Combine(dir, "assets", "font.charset.json"));
            File.WriteAllText(project.EntryPath, File.ReadAllText(project.EntryPath).Replace("sei", "sei\n        lda #FONT_D018 | $10\n        sta $d018"));

            var result = await new KickAssemblerRunner(java!, jar!).BuildAsync(project, cancellationToken: TestContext.Current.CancellationToken);

            Assert.True(result.Success, result.Output);
            Assert.Contains(result.MemoryBlocks, b => b.Name == "font charset" && b.Start == 0x3000 && b.End == 0x3000 + 2048 + 256 - 1);
            var prg = File.ReadAllBytes(project.ProgramPath);
            var load = prg[0] | (prg[1] << 8);
            Assert.Equal(0x80, prg[2 + 0x3008 - load]);
            Assert.True(prg.AsSpan().IndexOf(new byte[] { 0xa9, 0x1c, 0x8d, 0x18, 0xd0 }) >= 0, "lda #$1c / sta $d018 not found");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

public sealed class CharSetJsonTests
{
    [Fact]
    public void ColoursAreReadableNumbersAndBase64StillLoads()
    {
        var set = new CharSet();
        set.Resize(2);
        set.Colors[1] = 9;
        Assert.Contains("\"colors\": [", set.ToJson());
        Assert.Equal(9, CharSet.FromJson(set.ToJson()).Colors[1]);
        var legacy = set.ToJson().Replace("[\n    14,\n    9\n  ]", "\"Dgk=\"");
        Assert.Equal(9, CharSet.FromJson(legacy).Colors[1]);
    }
}
