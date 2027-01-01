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
    public void MulticolorPixelsUseBitPairs()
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

    [Fact]
    public void ObjectsAddPanelsAndLayers()
    {
        var sheet = SpriteSheet.CreateDefault();
        var obj = sheet.AddObject("ship", 2, 2, [false, true], [0, 1]);
        Assert.Equal(1 + 8, sheet.Sprites.Count);
        Assert.Equal(8, obj.SpriteCount);
        Assert.Equal((48, 42), obj.Size);
        Assert.Equal([1, 2, 3, 4], obj.Layers[0].Sprites);
        Assert.False(sheet.Sprites[1].Multicolor);
        Assert.True(sheet.Sprites[5].Multicolor);
        Assert.Equal("ship_l1_0_1", sheet.Sprites[2].Name);
        Assert.Equal("ship_l2_1_0", sheet.Sprites[7].Name);

        // Bottom-right panel of the multicolor layer, pixel 30,25 is double-wide column (30-24)/2 = 3, row 4.
        Assert.Equal((8, 3, 4), obj.Locate(sheet, 1, 30, 25));
        Assert.Equal((4, 6, 4), obj.Locate(sheet, 0, 30, 25));
        Assert.Null(obj.Locate(sheet, 0, 48, 0));

        sheet.Sprites[8].SetPixel(3, 4, 3);
        Assert.Equal(sheet.MultiColor2, obj.ColorAt(sheet, 30, 25));
        sheet.Sprites[4].SetPixel(6, 4, 1);
        Assert.Equal(sheet.Sprites[4].Color, obj.ColorAt(sheet, 30, 25));
    }

    [Fact]
    public void LayerOffsetsGrowTheObject()
    {
        var sheet = SpriteSheet.CreateDefault();
        var obj = sheet.AddObject("o", 1, 1, [false, true], [0, 1]);
        obj.Layers[0].OffsetX = -2;
        obj.Layers[1].OffsetY = 3;
        Assert.Equal((26, 24), obj.Size);
        Assert.Equal((-2, 0), obj.Origin);
        var parts = SpriteExporter.ObjectParts(sheet, obj);
        Assert.Equal([(1, 0, 0), (2, 2, 3)], parts);
    }

    [Fact]
    public void RemovingSpritesRemapsObjects()
    {
        var sheet = SpriteSheet.CreateDefault();
        sheet.Sprites.Add(new Sprite { Name = "extra" });
        var obj = sheet.AddObject("o", 2, 1, [false], [1]);
        Assert.Equal([2, 3], obj.Layers[0].Sprites);
        sheet.RemoveSprites([1]);
        Assert.Equal([1, 2], obj.Layers[0].Sprites);
        sheet.RemoveSprites([1]);
        Assert.Equal([-1, 1], obj.Layers[0].Sprites);
        sheet.SwapSprites(0, 1);
        Assert.Equal([-1, 0], obj.Layers[0].Sprites);
    }

    [Fact]
    public void CopiedObjectsGetTheirOwnSprites()
    {
        var sheet = SpriteSheet.CreateDefault();
        var obj = sheet.AddObject("ship", 1, 1, [true], [5]);
        sheet.Sprites[1].SetPixel(0, 0, 2);
        var copy = sheet.CopyObject(obj, "ship2");
        Assert.Equal([2], copy.Layers[0].Sprites);
        Assert.Equal("ship2_0_0", sheet.Sprites[2].Name);
        Assert.Equal(sheet.Sprites[1].Data, sheet.Sprites[2].Data);
        sheet.Sprites[2].Clear();
        Assert.Equal(2, sheet.Sprites[1].GetPixel(0, 0));
    }

    [Fact]
    public void AnimationsOfObjectsFollowTheObjects()
    {
        var sheet = SpriteSheet.CreateDefault();
        foreach (var name in new[] { "a", "b", "c" })
        {
            sheet.AddObject(name, 2, 1, [false], [1]);
        }

        sheet.Animations = [new() { Name = "walk", Frames = [0, 1, 2, 1], OfObjects = true }, new() { Name = "one", Frames = [3, 5] }];
        Assert.Contains("hero_walk_frames: .word hero_a_pointers, hero_b_pointers, hero_c_pointers, hero_b_pointers", SpriteExporter.ToAssembly(sheet, "hero", "hero.sprites.bin", "assets/hero.sprites.json"));
        sheet.SwapSprites(0, 1);
        Assert.Equal([0, 1, 2, 1], sheet.Animations[0].Frames);

        sheet.RemoveObject(1);
        Assert.Equal([0, 1], sheet.Animations[0].Frames);
        Assert.Equal([3], sheet.Animations[1].Frames);
        Assert.Equal(["a", "c"], sheet.Objects.Select(o => o.Name));
        Assert.Equal([3, 4], sheet.Objects[1].Layers[0].Sprites);

        var back = SpriteSheet.FromJson(sheet.ToJson());
        Assert.Equal([true, false], back.Animations.Select(a => a.OfObjects));
        Assert.DoesNotContain("ofObjects\": false", sheet.ToJson());
    }

    [Fact]
    public void ObjectsRoundTripAndExport()
    {
        var sheet = SpriteSheet.CreateDefault();
        var obj = sheet.AddObject("big ship", 2, 1, [false, true], [1, 2]);
        obj.Layers[0].OffsetX = 1;
        var back = SpriteSheet.FromJson(sheet.ToJson());
        Assert.Single(back.Objects);
        Assert.Equal(obj.Layers[1].Sprites, back.Objects[0].Layers[1].Sprites);
        Assert.Equal(1, back.Objects[0].Layers[0].OffsetX);

        var asm = SpriteExporter.ToAssembly(sheet, "hero", "hero.sprites.bin", "assets/hero.sprites.json");
        Assert.Contains(".label HERO_BIG_SHIP_SPRITES = 4", asm);
        Assert.Contains(".label HERO_BIG_SHIP_WIDTH = 49", asm);
        Assert.Contains(".label HERO_BIG_SHIP_MULTICOLOR = %00001100", asm);
        Assert.Contains("hero_big_ship_pointers: .byte HERO_POINTER + 1, HERO_POINTER + 2, HERO_POINTER + 3, HERO_POINTER + 4", asm);
        Assert.Contains("hero_big_ship_x: .byte 1, 25, 0, 24", asm);
        Assert.Contains("hero_big_ship_colors: .byte 1, 1, 2, 2", asm);
    }

    [Fact]
    public void BadObjectsInJsonAreTidied()
    {
        var json = SpriteSheet.CreateDefault().ToJson().TrimEnd().TrimEnd('}') +
            ", \"objects\": [{ \"name\": \"x\", \"columns\": 9, \"rows\": 0, \"layers\": [{ \"sprites\": [0, 7], \"offsetX\": 99 }] }] }";
        var sheet = SpriteSheet.FromJson(json);
        var obj = Assert.Single(sheet.Objects);
        Assert.Equal(4, obj.Columns);
        Assert.Equal(1, obj.Rows);
        Assert.Equal([0, -1, -1, -1], obj.Layers[0].Sprites);
        Assert.Equal(24, obj.Layers[0].OffsetX);
    }

    [Fact]
    public void LayersCanBeAddedUpToFourAndRemoved()
    {
        var sheet = SpriteSheet.CreateDefault();
        var obj = sheet.AddObject("ship", 1, 2, [false, true], [0, 1]);
        Assert.True(sheet.AddLayer(obj, multicolor: true, 5));
        Assert.True(sheet.AddLayer(obj, multicolor: false, 7));
        Assert.False(sheet.AddLayer(obj, multicolor: false, 7));
        Assert.Equal(4, obj.Layers.Count);
        Assert.Equal(1 + 8, sheet.Sprites.Count);
        Assert.Equal("ship_l3_1_0", sheet.Sprites[6].Name);
        Assert.True(sheet.Sprites[6].Multicolor);
        Assert.Equal(5, sheet.Sprites[6].Color);

        Assert.True(sheet.RemoveLayer(obj, 1));
        Assert.Equal(3, obj.Layers.Count);
        Assert.Equal(1 + 6, sheet.Sprites.Count);
        Assert.Equal([3, 4], obj.Layers[1].Sprites);
        Assert.Equal("ship_l3_0_0", sheet.Sprites[3].Name);
        Assert.Equal(8, SpriteExporter.ObjectParts(sheet, obj).Count + 2);
    }
}
