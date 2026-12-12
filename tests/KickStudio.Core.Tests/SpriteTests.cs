using KickStudio.Core.Assets;
using KickStudio.Core.Build;
using KickStudio.Core.Projects;
using KickStudio.Core.Tools;

namespace KickStudio.Core.Tests;

public sealed class SpriteTests
{
    [Fact]
    public void HiresPixelsUseOneBitEach()
    {
        var s = new Sprite();
        s.SetPixel(0, 0, 1);
        s.SetPixel(23, 20, 1);
        Assert.Equal(0x80, s.Data[0]);
        Assert.Equal(0x01, s.Data[62]);
        Assert.Equal(1, s.GetPixel(23, 20));
        s.SetPixel(0, 0, 0);
        Assert.Equal(0, s.Data[0]);
    }

    [Fact]
    public void MulticolourPixelsUseBitPairs()
    {
        var s = new Sprite { Multicolor = true };
        Assert.Equal(12, s.PixelWidth);
        s.SetPixel(0, 0, 1);
        s.SetPixel(1, 0, 2);
        s.SetPixel(2, 0, 3);
        Assert.Equal(0b01_10_11_00, s.Data[0]);
        Assert.Equal(3, s.GetPixel(2, 0));
    }

    [Fact]
    public void FlipAndShiftKeepPixels()
    {
        var s = new Sprite();
        s.SetPixel(0, 0, 1);
        s.FlipHorizontal();
        Assert.Equal(1, s.GetPixel(23, 0));
        s.FlipVertical();
        Assert.Equal(1, s.GetPixel(23, 20));
        s.Shift(1, 1);
        Assert.Equal(1, s.GetPixel(0, 0));
    }

    [Fact]
    public void JsonRoundTripsWithBase64Data()
    {
        var sheet = SpriteSheet.CreateDefault();
        sheet.Sprites[0].SetPixel(5, 5, 1);
        sheet.Animations.Add(new SpriteAnimation { Name = "walk", Frames = [0, 0] });
        var json = sheet.ToJson();
        Assert.Contains("\"data\": \"", json);
        var back = SpriteSheet.FromJson(json);
        Assert.Equal(sheet.Sprites[0].Data, back.Sprites[0].Data);
        Assert.Equal([0, 0], back.Animations[0].Frames);
    }

    [Fact]
    public void BinaryIsSixtyFourBytesPerSpriteWithAttributeByte()
    {
        var sheet = new SpriteSheet { Sprites = [new Sprite { Color = 7 }, new Sprite { Color = 2, Multicolor = true }] };
        var bin = SpriteExporter.ToBinary(sheet);
        Assert.Equal(128, bin.Length);
        Assert.Equal(0x07, bin[63]);
        Assert.Equal(0x82, bin[127]);
    }

    [Fact]
    public void IncludeHasLabelsPointersAndAnimations()
    {
        var sheet = new SpriteSheet
        {
            Address = "$2000",
            Sprites = [new Sprite { Name = "Walk 1" }, new Sprite { Name = "Walk 1" }],
            Animations = [new SpriteAnimation { Name = "walk", Frames = [0, 1, 9] }],
        };
        var asm = SpriteExporter.ToAssembly(sheet, "hero", "hero.sprites.bin", "assets/hero.sprites.json");
        Assert.Contains(".label HERO_COUNT = 2", asm);
        Assert.Contains("* = $2000 \"hero sprites\"", asm);
        Assert.Contains("hero_walk_1: .import binary \"hero.sprites.bin\", 0, 64", asm);
        Assert.Contains("hero_walk_1_2: .import binary \"hero.sprites.bin\", 64, 64", asm);
        Assert.Contains(".label HERO_WALK_LENGTH = 2", asm);
        Assert.Contains("hero_walk_frames: .byte HERO_POINTER + 0, HERO_POINTER + 1", asm);
    }

    [Theory]
    [InlineData("hero", "hero")]
    [InlineData("Big Boss!", "big_boss")]
    [InlineData("1up", "_1up")]
    public void Identifiers(string name, string expected) => Assert.Equal(expected, AssetNames.Identifier(name));
}

public sealed class AssetPipelineTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kickstudio-assets-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void WritesIncludesForEveryAssetAndOnlyRewritesChanges()
    {
        var project = KickProject.Create(_dir, "demo");
        Directory.CreateDirectory(Path.Combine(_dir, "assets", "enemies"));
        SpriteSheet.CreateDefault().Save(Path.Combine(_dir, "assets", "hero.sprites.json"));
        SpriteSheet.CreateDefault().Save(Path.Combine(_dir, "assets", "enemies", "bat.sprites.json"));

        Assert.Empty(AssetPipeline.Run(project));
        var include = File.ReadAllText(Path.Combine(project.GeneratedDirectory, "assets.asm"));
        Assert.Contains("#import \"enemies_bat.sprites.asm\"", include);
        Assert.Contains("#import \"hero.sprites.asm\"", include);

        var bin = Path.Combine(project.GeneratedDirectory, "hero.sprites.bin");
        var stamp = File.GetLastWriteTimeUtc(bin);
        File.SetLastWriteTimeUtc(bin, stamp.AddMinutes(-5));
        AssetPipeline.Run(project);
        Assert.Equal(stamp.AddMinutes(-5), File.GetLastWriteTimeUtc(bin));
    }

    [Fact]
    public void BrokenAssetBecomesAnError()
    {
        var project = KickProject.Create(_dir, "demo");
        File.WriteAllText(Path.Combine(_dir, "assets", "bad.sprites.json"), "{ not json");
        var problem = Assert.Single(AssetPipeline.Run(project));
        Assert.Equal(DiagnosticSeverity.Error, problem.Severity);
        Assert.EndsWith("bad.sprites.json", problem.FilePath);
    }

    [Fact]
    public async Task SpritesAssembleWithKickAssembler()
    {
        var jar = Environment.GetEnvironmentVariable("KICKASS_JAR");
        var java = JavaLocator.Find();
        Assert.SkipWhen(string.IsNullOrEmpty(jar) || java is null, "Set KICKASS_JAR to run Kick Assembler integration tests.");

        var project = KickProject.Create(_dir, "demo");
        var sheet = new SpriteSheet
        {
            Address = "$2000",
            Sprites = [new Sprite { Name = "a" }, new Sprite { Name = "b", Multicolor = true }],
            Animations = [new SpriteAnimation { Name = "spin", Frames = [0, 1] }],
        };
        sheet.Sprites[0].SetPixel(0, 0, 1);
        sheet.Save(Path.Combine(_dir, "assets", "hero.sprites.json"));
        File.WriteAllText(project.EntryPath, File.ReadAllText(project.EntryPath).Replace("sei", "sei\n        lda #HERO_B_POINTER\n        sta $07f8"));

        var result = await new KickAssemblerRunner(java!, jar!).BuildAsync(project, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Output);
        Assert.Contains(result.MemoryBlocks, b => b.Name == "hero sprites" && b.Start == 0x2000);
        var prg = File.ReadAllBytes(project.ProgramPath);
        var loadAddress = prg[0] | (prg[1] << 8);
        Assert.Equal(0x80, prg[2 + 0x2000 - loadAddress]);
    }
}
