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

/// <summary>SCROLL, with maps of random tiles that use the charset of Alien Dodge.</summary>
public sealed class KsbScrollTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kickstudio-scroll-").FullName;
    private readonly KickProject _project;

    public KsbScrollTests()
    {
        _project = KickProject.Create(_dir, "scroller", ProjectLanguage.KickStudioBasic);
        foreach (var file in new[] { "font.charset.json", "sprites.sprites.json", "playfield.map.json", "title.bitmap.json", "music.song.json" })
        {
            File.Copy(Path.Combine(ExampleProjectTests.FindExamples(), "alien-dodge", "assets", file), Path.Combine(_dir, "assets", file));
        }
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

    private TileMap Map(int width, int height, int tileWidth = 2, int tileHeight = 2, bool colors = false, TileLayout layout = TileLayout.CellMajor, MapOrder order = MapOrder.RowMajor)
    {
        var random = new Random(width);
        var map = TileMap.CreateDefault("font.charset.json");
        (map.ColorMode, map.Layout, map.Order) = (TileColorMode.Cell, layout, order);
        map.ResizeTiles(12);
        map.ResizeTileShape(tileWidth, tileHeight);
        map.ResizeMap(width, height);
        foreach (var tile in map.Tiles)
        {
            tile.Chars = [.. tile.Chars.Select(_ => (byte)random.Next(64))];
            tile.Colors = [.. tile.Colors.Select(_ => (byte)(colors ? random.Next(16) : 5))];
            tile.Flags = (byte)random.Next(1, 256);
        }

        map.Map = [.. map.Map.Select(_ => (byte)random.Next(12))];
        map.Save(Path.Combine(_dir, "assets", "level.map.json"));
        return map;
    }

    private KsbConverter.Result Convert(string text) => KsbConverter.Convert(text, _project.EntryPath, KsbAssets.Read(_project));

    [Fact]
    public void ScrollMovesTheMap()
    {
        Map(100, 10);
        var result = Convert("DIM X AS WORD, D AS INTEGER, F AS BYTE\nDRAW LEVEL, 2\nSCROLL X\nSCROLL D, 0\nF = FLAGS(X, 3)");
        Assert.Empty(result.Diagnostics);
        string Line(int line) => string.Join('|', result.Output!.Text.Split('\n').Zip(result.Output.Lines).Where(l => l.Second.Line == line).Select(l => l.First.Trim()).Where(l => l.Length > 0 && l[0] != '/'));
        Assert.EndsWith("jsr rt_scroll_to_place", Line(3));
        Assert.DoesNotContain("bpl", Line(3));

        // A number below zero is the left edge.
        Assert.Contains("lda rt_a + 1|bpl !+|lda #0|sta rt_a|sta rt_a + 1|", Line(4));
        Assert.Contains("lda #3|sta rt_b|lda #0|sta rt_b + 1|jsr rt_flags", Line(5));
        Assert.Contains("rt_scroll_screens", result.Output!.Text);
    }

    [Fact]
    public void OnlyScrollNeedsTheSecondScreen()
    {
        Map(100, 10);
        Assert.DoesNotContain("rt_scroll", Convert("DRAW LEVEL, 2").Output!.Text);

        // The map fits, so there is nothing to scroll.
        var result = Convert("DRAW PLAYFIELD\nSCROLL 5");
        Assert.Equal("SCROLL moves a map that is bigger than the screen, and the program draws none, so it does nothing.", Assert.Single(result.Diagnostics).Message);
        Assert.DoesNotContain("rt_scroll", result.Output!.Text);
        Assert.Contains("the program draws none", Assert.Single(Convert("SCROLL 5").Diagnostics).Message);
    }

    [Theory]
    [InlineData(40, 20, "DRAW LEVEL, 1", "LEVEL has 40 rows, so it scrolls up and down too and needs the whole screen. It has to start at row 0.")]
    [InlineData(40, 10, "DRAW LEVEL, 6", "LEVEL has 20 rows, so it can start at rows 0 to 5.")]
    public void MistakesAreExplained(int width, int height, string text, string message)
    {
        Map(width, height);
        Assert.Equal(message, Assert.Single(Convert(text + "\nSCROLL 1").Diagnostics).Message);
    }

    [Fact]
    public void TheSecondScreenHasToBeFree()
    {
        Map(100, 10);
        var path = Path.Combine(_dir, "assets", "title.bitmap.json");
        var bitmap = C64Bitmap.Load(path);
        bitmap.Address = "$2000";
        bitmap.Save(path);
        Assert.Equal("TITLE is where SCROLL has its second screen, $3c00 to $3fff. Give it the address $6000.", Assert.Single(Convert("SHOW TITLE\nDRAW LEVEL\nSCROLL 1").Diagnostics).Message);
    }

    [Theory]
    [InlineData(60, 10, 2, 2, 2, false, TileLayout.CellMajor, MapOrder.RowMajor)]
    [InlineData(30, 5, 4, 4, 1, true, TileLayout.TileMajor, MapOrder.ColumnMajor)]
    [InlineData(30, 25, 3, 3, 0, true, TileLayout.CellMajor, MapOrder.ColumnMajor)]
    [InlineData(20, 300, 2, 1, 0, false, TileLayout.CellMajor, MapOrder.RowMajor)]
    public async Task TheScreenShowsTheRightPartOfTheMap(int width, int height, int tileWidth, int tileHeight, int row, bool colors, TileLayout layout, MapOrder order)
    {
        var jar = Environment.GetEnvironmentVariable("KICKASS_JAR");
        var vice = Environment.GetEnvironmentVariable("VICE_PATH");
        var java = JavaLocator.Find();
        Assert.SkipWhen(string.IsNullOrEmpty(jar) || java is null || string.IsNullOrEmpty(vice), "Set KICKASS_JAR and VICE_PATH to run this test.");
        var ct = TestContext.Current.CancellationToken;
        var map = Map(width, height, tileWidth, tileHeight, colors, layout, order);
        File.WriteAllText(_project.EntryPath, $$"""
            DIM X AS INTEGER, Y AS INTEGER, I AS BYTE, N AS BYTE, F AS BYTE
            DATA 1, 0, 9, 3, 2, 9, 0, -4, 9, 90, 90, 1, -3, -2, 9, -1, 1, 9
            DRAW LEVEL, {{row}} : MUSIC GAME
            again:
            RESTORE
            FOR N = 1 TO 6
              READ A, B, C
              FOR I = 1 TO C
                X = X + A : Y = Y + B
                SCROLL X, Y
                VSYNC
                F = FLAGS(X / 8, Y / 8)
              NEXT
            NEXT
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
            await using var session = await DebugSession.AttachAsync(port, info, [new SourceLocation(_project.EntryPath, 13)], process, cancellationToken: ct);
            session.Paused += p => pauses.Writer.TryWrite(p);
            var (columns, rows) = (width * tileWidth, height * tileHeight);
            for (var i = 0; i < 90; i++)
            {
                await pauses.Reader.ReadAsync(ct).AsTask().WaitAsync(TimeSpan.FromSeconds(60), ct);
                async Task<int> Word(string name)
                {
                    var address = info.Labels.First(l => l.Name == name).Address;
                    var bytes = await session.ReadMemoryAsync(address, (ushort)(address + 1), ct);
                    return (short)(bytes[0] | (bytes[1] << 8));
                }

                var (atX, atY) = (await Word("var_x"), await Word("var_y"));
                var x = Math.Clamp(atX, 0, columns > 40 ? (columns * 8) - 304 : 0);
                var y = Math.Clamp(atY, 0, rows > 25 ? (rows * 8) - 192 : 0);
                var front = (await Word("rt_scroll_front") & 0xff) == 0 ? KsbGameScreen : KsbScrollScreen;
                var screen = await session.ReadMemoryAsync((ushort)front, (ushort)(front + 999), ct);
                var colorRam = await session.ReadMemoryAsync(0xd800, 0xdbe7, ct);
                for (var r = 0; r < Math.Min(rows, 25) && (y / 8) + r < rows; r++)
                {
                    for (var c = 0; c < Math.Min(columns, 39) && (x / 8) + c < columns; c++)
                    {
                        var (column, line) = ((x / 8) + c, (y / 8) + r);
                        var tile = map.Tiles[map.GetCell(column / tileWidth, line / tileHeight)];
                        var cell = (line % tileHeight * tileWidth) + (column % tileWidth);
                        var place = ((row + r) * 40) + c;
                        Assert.True(tile.Chars[cell] == screen[place] && tile.Colors[cell] == (colorRam[place] & 15), $"step {i}: column {c}, row {r} at {x}, {y}");
                    }
                }

                // Outside the map there are no flags. -1 / 8 is 0 here, as in all whole-number maths.
                var (flagColumn, flagRow) = (atX / 8, atY / 8);
                var flags = flagColumn < 0 || flagColumn >= columns || flagRow < 0 || flagRow >= rows ? 0 : map.Tiles[map.GetCell(flagColumn / tileWidth, flagRow / tileHeight)].Flags;
                Assert.Equal(flags, await Word("var_f") & 0xff);
                var controls = await Word("rt_scroll_shown");
                Assert.Equal((7 - (y & 7), columns > 40 ? 7 - (x & 7) : 0), (rows > 25 ? controls & 7 : 7 - (y & 7), (controls >> 8) & 7));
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
    public void TileReadsAndChangesTheMap()
    {
        Map(100, 10);
        var result = Convert("DIM X AS WORD, T AS BYTE\nDRAW LEVEL, 2\nTILE(X, 3) = T + 1\nT = TILE(X, 3)");
        Assert.Empty(result.Diagnostics);
        Assert.Contains("jsr rt_tile_set", result.Output!.Text);
        Assert.Contains("jsr rt_tile_get", result.Output.Text);
        Assert.DoesNotContain("rt_tile_scroll", result.Output.Text);
        Assert.Contains("rt_tile_scroll", Convert("DRAW LEVEL, 2\nSCROLL 4\nTILE(3, 3) = 1").Output!.Text);
        Assert.DoesNotContain("rt_tile", Convert("DRAW LEVEL, 2").Output!.Text);
        Assert.Equal("The tiles of a map have the numbers 0 to 255.", Assert.Single(Convert("DRAW LEVEL\nTILE(1, 1) = 256").Diagnostics).Message);
        Assert.Equal("TILE takes two values, a column and a row, not 1.", Assert.Single(Convert("TILE(1) = 2").Diagnostics).Message);
        Assert.Equal("TILE changes a map from DRAW, and the program draws none, so it does nothing.", Assert.Single(Convert("TILE(1, 1) = 2").Diagnostics).Message);
    }

    [Fact]
    public void TheColoursOfAllTilesCountForTile()
    {
        var map = Map(100, 10);
        map.Tiles[11].Colors[0] = 7;
        map.Map = [.. map.Map.Select(t => (byte)Math.Min((int)t, 10))];
        map.Save(Path.Combine(_dir, "assets", "level.map.json"));
        Assert.DoesNotContain("rt_scroll_shadow", Convert("DRAW LEVEL\nSCROLL 4").Output!.Text);
        Assert.Contains("rt_scroll_shadow", Convert("DRAW LEVEL\nSCROLL 4\nTILE(3, 3) = 11").Output!.Text);
    }

    /// <summary>Changes tiles all over the map while it moves, and compares the screen with what it has to show.</summary>
    [Theory]
    [InlineData(60, 10, 2, 2, 2, false, TileLayout.CellMajor, MapOrder.RowMajor, true)]
    [InlineData(30, 5, 4, 4, 1, true, TileLayout.TileMajor, MapOrder.ColumnMajor, true)]
    [InlineData(30, 25, 3, 3, 0, true, TileLayout.CellMajor, MapOrder.ColumnMajor, true)]
    [InlineData(20, 40, 2, 1, 0, false, TileLayout.CellMajor, MapOrder.RowMajor, true)]
    [InlineData(20, 9, 2, 2, 3, true, TileLayout.CellMajor, MapOrder.RowMajor, false)]
    [InlineData(13, 9, 3, 3, 0, true, TileLayout.TileMajor, MapOrder.ColumnMajor, false)]
    public async Task ChangedTilesShow(int width, int height, int tileWidth, int tileHeight, int row, bool colors, TileLayout layout, MapOrder order, bool scrolls)
    {
        var map = Map(width, height, tileWidth, tileHeight, colors, layout, order);
        var (columns, rows) = (width * tileWidth, height * tileHeight);

        // The places are around the picture, so many of them are on its edges, and some outside the map. Tile 12 isn't there.
        File.WriteAllText(_project.EntryPath, $$"""
            DIM X AS INTEGER, Y AS INTEGER, I AS BYTE, N AS BYTE, C AS WORD, R AS WORD, T AS BYTE, U AS BYTE
            DATA 1, 0, 9, 3, 2, 9, 0, -2, 9, -3, -2, 9, 2, 1, 14
            DRAW LEVEL, {{row}}
            again:
            RESTORE
            FOR N = 1 TO 5
              READ A, B, D
              FOR I = 1 TO D
                X = X + A : Y = Y + B
                IF X < 0 THEN X = 0
                IF Y < 0 THEN Y = 0
                C = X / 8 + RANDOM(42) : R = Y / 8 + RANDOM(28)
                {{(scrolls ? "IF I AND 1 THEN SCROLL X, Y" : "X = 0 : Y = 0")}}
                T = RANDOM(13)
                TILE(C, R) = T
                U = TILE(C, R)
                {{(scrolls ? "IF (I AND 1) = 0 THEN SCROLL X, Y" : "")}}
                VSYNC
                VSYNC
                N = N
              NEXT
            NEXT
            GOTO again
            """);
        await Play(20, 100, async (i, session, word) =>
        {
            var (x, y) = (await word("var_x"), await word("var_y"));
            var (c, r, t) = (await word("var_c"), await word("var_r") - (scrolls ? 0 : row), await word("var_t") & 0xff);
            var inside = c >= 0 && c < columns && r >= 0 && r < Math.Min(rows, scrolls ? rows : 25 - row);
            if (inside && t < 12)
            {
                map.SetCell(c / tileWidth, r / tileHeight, (byte)t);
            }

            Assert.Equal(inside ? map.GetCell(c / tileWidth, r / tileHeight) : 0, await word("var_u") & 0xff);
            x = Math.Clamp(x, 0, columns > 40 ? (columns * 8) - 304 : 0) / 8;
            y = Math.Clamp(y, 0, rows > 25 ? (rows * 8) - 192 : 0) / 8;
            var front = !scrolls || (await word("rt_scroll_front") & 0xff) == 0 ? KsbGameScreen : KsbScrollScreen;
            var screen = await session.ReadMemoryAsync((ushort)front, (ushort)(front + 999), TestContext.Current.CancellationToken);
            var colorRam = await session.ReadMemoryAsync(0xd800, 0xdbe7, TestContext.Current.CancellationToken);
            for (var line = 0; line < 25; line++)
            {
                for (var column = 0; column < 39; column++)
                {
                    var (atX, atY) = (x + column, y + line - row);
                    var place = (line * 40) + column;
                    if (atX >= columns || atY < 0 || atY >= rows)
                    {
                        Assert.True(line - row >= 0 && line - row < rows || screen[place] == 32, $"step {i}: something is at {column}, {line}");
                        continue;
                    }

                    var tile = map.Tiles[map.GetCell(atX / tileWidth, atY / tileHeight)];
                    var cell = (atY % tileHeight * tileWidth) + (atX % tileWidth);
                    Assert.True(tile.Chars[cell] == screen[place] && tile.Colors[cell] == (colorRam[place] & 15), $"step {i}: column {column}, line {line} at {x}, {y}, tile {t} at {c}, {r}");
                }
            }
        });
    }

    /// <summary>Runs the project, and checks it each time it gets to a line.</summary>
    private async Task Play(int line, int times, Func<int, DebugSession, Func<string, Task<int>>, Task> check)
    {
        var jar = Environment.GetEnvironmentVariable("KICKASS_JAR");
        var vice = Environment.GetEnvironmentVariable("VICE_PATH");
        var java = JavaLocator.Find();
        Assert.SkipWhen(string.IsNullOrEmpty(jar) || java is null || string.IsNullOrEmpty(vice), "Set KICKASS_JAR and VICE_PATH to run this test.");
        var ct = TestContext.Current.CancellationToken;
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
            await using var session = await DebugSession.AttachAsync(port, info, [new SourceLocation(_project.EntryPath, line)], process, cancellationToken: ct);
            session.Paused += p => pauses.Writer.TryWrite(p);
            for (var i = 0; i < times; i++)
            {
                await pauses.Reader.ReadAsync(ct).AsTask().WaitAsync(TimeSpan.FromSeconds(60), ct);
                await check(i, session, async name =>
                {
                    var address = info.Labels.First(l => l.Name == name).Address;
                    var bytes = await session.ReadMemoryAsync(address, (ushort)(address + 1), ct);
                    return (short)(bytes[0] | (bytes[1] << 8));
                });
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

    private const int KsbGameScreen = 0x0400;

    private const int KsbScrollScreen = 0x3c00;
}
