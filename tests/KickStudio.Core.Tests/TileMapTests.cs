using KickStudio.Core.Assets;
using KickStudio.Core.Build;
using KickStudio.Core.Projects;
using KickStudio.Core.Tools;

namespace KickStudio.Core.Tests;

public sealed class TileMapTests
{
    private static TileMap TwoTiles()
    {
        var map = new TileMap { MapWidth = 3, MapHeight = 2 };
        map = TileMap.FromJson(map.ToJson());
        map.ResizeTiles(2);
        map.Tiles[0].Chars = [1, 2, 3, 4];
        map.Tiles[1].Chars = [5, 6, 7, 8];
        map.Tiles[1].Flags = 0x81;
        return map;
    }

    [Fact]
    public void CellMajorTableKeepsEachCellPositionTogether()
    {
        var map = TwoTiles();
        Assert.Equal(new byte[] { 1, 5, 2, 6, 3, 7, 4, 8 }, map.TileCharBytes());
        map.Layout = TileLayout.TileMajor;
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }, map.TileCharBytes());
        Assert.Equal(new byte[] { 0, 0x81 }, map.TileFlagBytes());
    }

    [Fact]
    public void ColumnMajorMapIsTransposed()
    {
        var map = TwoTiles();
        map.SetCell(1, 0, 1);
        map.SetCell(2, 1, 1);
        Assert.Equal(new byte[] { 0, 1, 0, 0, 0, 1 }, map.MapBytes());
        map.Order = MapOrder.ColumnMajor;
        Assert.Equal(new byte[] { 0, 0, 1, 0, 0, 1 }, map.MapBytes());
    }

    [Fact]
    public void ColoursComeFromTheCharsetOrTheCell()
    {
        var map = TwoTiles();
        var set = new CharSet();
        set.Colors[5] = 2;
        Assert.Equal(2, map.TileColorBytes(set)[1]);
        map.ColorMode = TileColorMode.Cell;
        map.Tiles[1].Colors[0] = 7;
        Assert.Equal(7, map.TileColorBytes(set)[1]);
    }

    [Fact]
    public void ResizingKeepsTheTopLeft()
    {
        var map = TwoTiles();
        map.SetCell(2, 1, 1);
        map.ResizeMap(4, 3);
        Assert.Equal(1, map.GetCell(2, 1));
        Assert.Equal(0, map.GetCell(3, 2));
        map.ResizeTileShape(3, 1);
        Assert.Equal(new byte[] { 5, 6, 32 }, map.Tiles[1].Chars);
        map.ResizeTiles(1);
        Assert.Equal(0, map.GetCell(2, 1));
        Assert.Throws<InvalidDataException>(() => map.ResizeMap(1024, 1024));
    }

    [Fact]
    public void FillReplacesTheConnectedArea()
    {
        var map = TwoTiles();
        map.SetCell(1, 0, 1);
        map.SetCell(1, 1, 1);
        Assert.Equal(2, map.Fill(0, 0, 1));
        Assert.Equal(0, map.GetCell(2, 0));
    }

    [Fact]
    public void CharFlagsCombineTheFlagsOfTheTilesThatUseEachChar()
    {
        var map = TwoTiles();
        map.Tiles[1].Flags = 0;
        var files = new TileMapExporter.Files("t.bin", "c.bin", "f.bin", "m.bin");
        Assert.DoesNotContain("level_char_flags", TileMapExporter.ToAssembly(map, "level", files, "x"));

        map.Tiles[0].Chars = [32, 32, 32, 32];
        map.Tiles[1].Chars = [32, 65, 65, 65];
        map.Tiles[1].Flags = 3;
        var flags = TileMapExporter.CharFlags(map, out var mixed);

        Assert.Equal(3, flags[65]);
        Assert.Equal(3, flags[32]);                 // in both tiles: gets the flags of both
        Assert.Equal(0, flags[66]);
        Assert.Equal([32], mixed);
        var asm = TileMapExporter.ToAssembly(map, "level", files, "x");
        Assert.Contains("level_char_flags:", asm);
        Assert.Contains("different flags, so they get all of them: 32.", asm);
        Assert.Contains("        .byte $00, $03, $00", asm);   // chars 64-66
    }

    [Fact]
    public void DrawMacroDrawsWhatFitsOnTheScreen()
    {
        var map = TwoTiles();
        var files = new TileMapExporter.Files("t.bin", "c.bin", "f.bin", "m.bin");
        var asm = TileMapExporter.ToAssembly(map, "level", files, "assets/level.map.json");
        Assert.Contains(".macro level_draw(screen, colors) {", asm);
        Assert.Contains("level_draw_index: .byte 0, 0, 1, 1, 2, 2", asm);
        Assert.Contains("lda level_map + 3, y", asm);              // second map row
        Assert.Contains("lda level_tiles + 3 * LEVEL_TILE_COUNT, y", asm);
        Assert.Contains("sta screen + 121, x", asm);                // row 3, column 1
        Assert.Contains("cpx #6", asm);

        // 30 tiles of 2 chars is wider than the screen: it clips to 20. Stored by columns, the index steps by the map height.
        map.ResizeMap(30, 20);
        map.Order = MapOrder.ColumnMajor;
        Assert.Equal((20, 13), TileMapExporter.DrawSize(map));
        Assert.False(TileMapExporter.CanDraw(map));
        asm = TileMapExporter.ToAssembly(map, "level", files, "x");
        Assert.DoesNotContain(".macro level_draw", asm);
        map.ResizeMap(30, 12);
        Assert.True(TileMapExporter.CanDraw(map));
        asm = TileMapExporter.ToAssembly(map, "level", files, "x");
        Assert.Contains("level_draw_index: .byte 0, 0, 12, 12, 24, 24", asm);
        Assert.DoesNotContain("sta screen + 1000", asm);           // never past row 24

        // Tile by tile, a table turns tile numbers into offsets.
        map.Layout = TileLayout.TileMajor;
        asm = TileMapExporter.ToAssembly(map, "level", files, "x");
        Assert.Contains("level_draw_cells: .byte 0, 4", asm);
        Assert.Contains("lda level_tiles + 3, y", asm);
    }

    [Fact]
    public void AutoPlacedMapsSkipBitmapMemory()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-map-").FullName;
        try
        {
            var project = KickProject.Create(dir, "demo");
            new C64Bitmap().Save(Path.Combine(dir, "assets", "pic.bitmap.json"));
            TwoTiles().Save(Path.Combine(dir, "assets", "level.map.json"));

            Assert.Empty(AssetPipeline.Run(project));
            var asm = File.ReadAllText(Path.Combine(project.GeneratedDirectory, "level.map.asm"));
            Assert.Contains(">= $4400) {", asm);
            Assert.Contains(">= $6000) {", asm);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void LoadRepairsBadSizes()
    {
        var map = TileMap.FromJson("""{ "tileWidth": 2, "tileHeight": 1, "mapWidth": 2, "mapHeight": 2, "tiles": [ { "chars": [1] } ], "map": [0, 5] }""");
        Assert.Equal(new byte[] { 1, 32 }, map.Tiles[0].Chars);
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, map.Map);
    }

    [Fact]
    public void ScreenPixelFollowsTheVicModes()
    {
        var set = new CharSet { BackgroundColor = 0, MultiColor1 = 1, MultiColor2 = 2, Background3 = 3 };
        set.Data[8] = 0b1000_0001; // char 1, top row
        Assert.Equal(5, set.ScreenPixel(1, 5, 0, 0));
        Assert.Equal(0, set.ScreenPixel(1, 5, 1, 0));
        set.Mode = CharSetMode.Ecm;
        Assert.Equal(3, set.ScreenPixel(1 + 192, 5, 1, 0));
        Assert.Equal(5, set.ScreenPixel(1 + 192, 5, 0, 0));
        set.Mode = CharSetMode.Multicolor;
        Assert.Equal(1, set.ScreenPixel(1, 8 + 5, 7, 0)); // bit pair 01 = $d022
        Assert.Equal(2, set.ScreenPixel(1, 8 + 5, 0, 0)); // bit pair 10 = $d023
        Assert.Equal(0, set.ScreenPixel(1, 5, 1, 0));     // colour RAM < 8 stays hires
    }

    [Fact]
    public async Task MapAssemblesWithKickAssembler()
    {
        var jar = Environment.GetEnvironmentVariable("KICKASS_JAR");
        var java = JavaLocator.Find();
        Assert.SkipWhen(string.IsNullOrEmpty(jar) || java is null, "Set KICKASS_JAR to run Kick Assembler integration tests.");
        var dir = Directory.CreateTempSubdirectory("kickstudio-map-").FullName;
        try
        {
            var project = KickProject.Create(dir, "demo");
            var map = TwoTiles();
            map.Address = "$4000";
            map.SetCell(2, 1, 1);
            map.Save(Path.Combine(dir, "assets", "level.map.json"));
            File.WriteAllText(project.EntryPath, File.ReadAllText(project.EntryPath).Replace("sei", "sei\n        lda #LEVEL_MAP_W * LEVEL_TILE_W\n        ldx level_tiles + 3 * LEVEL_TILE_COUNT + 1"));

            var result = await new KickAssemblerRunner(java!, jar!).BuildAsync(project, cancellationToken: TestContext.Current.CancellationToken);

            Assert.True(result.Success, result.Output);
            var prg = File.ReadAllBytes(project.ProgramPath);
            var load = prg[0] | (prg[1] << 8);
            Assert.Equal(new byte[] { 1, 5, 2, 6, 3, 7, 4, 8 }, prg.AsSpan(2 + 0x4000 - load, 8).ToArray());
            Assert.Equal(1, prg[2 + 0x4000 - load + 8 + 8 + 2 + 5]); // tiles, colours, flags, then map cell (2, 1)
            Assert.True(prg.AsSpan().IndexOf(new byte[] { 0xa9, 6, 0xae, 0x07, 0x40 }) >= 0, "lda #6 / ldx $4007 not found");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
