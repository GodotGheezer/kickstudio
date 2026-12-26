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

/// <summary>DIM SPRITE for more than 8 sprites, and HIT for two of them.</summary>
public sealed class KsbSpritesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kickstudio-sprites-").FullName;
    private readonly KickProject _project;

    public KsbSpritesTests()
    {
        _project = KickProject.Create(_dir, "swarm", ProjectLanguage.KickStudioBasic);
        ExampleProjectTests.Copy(Path.Combine(ExampleProjectTests.FindExample("alien-dodge"), "assets"), Path.Combine(_dir, "assets"));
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
    public void DimSpriteMakesTheSpritesShare()
    {
        var result = Convert("DIM I AS BYTE, SPRITE(19), W AS WORD\nVSYNC\nSPRITE 19, SPRITES.SHIP_BODY, 50, 60\nSPRITE I, SPRITES.SHIP_BODY, 50, 60\nSPRITE 12 OFF : SPRITE OFF");
        Assert.Empty(result.Diagnostics);
        var text = result.Output!.Text;
        Assert.Contains("ldx #19", text);
        Assert.Contains("rt_sprite_y: .fill 20, 0", text);
        Assert.Contains("var_w: .word 0", text);
        Assert.Contains("jsr rt_sprites_sort", text);
        Assert.Contains("jsr rt_sprite_off", text);
        Assert.Contains("jsr rt_sprites_off", text);
        Assert.DoesNotContain("rt_box", text);
    }

    [Fact]
    public void EightSpritesNeedNoSorting()
    {
        var text = Convert("DIM SPRITE(5)\nVSYNC\nSPRITE 7, SPRITES.SHIP_BODY, 50, 60").Output!.Text;
        Assert.DoesNotContain("rt_sprites_sort", text);
        Assert.DoesNotContain("rt_between", text);
    }

    [Theory]
    [InlineData("SPRITE 8, SPRITES.SHIP_BODY, 50, 60", "The C64 has sprites 0 to 7. For more, begin the program with DIM SPRITE(23).")]
    [InlineData("DIM SPRITE(15)\nVSYNC : SPRITE 16, SPRITES.SHIP_BODY, 50, 60", "The program has sprites 0 to 15, from DIM SPRITE(15).")]
    [InlineData("DIM SPRITE(24)\nVSYNC", "DIM SPRITE goes up to 23, which is 24 sprites.")]
    [InlineData("DIM N AS BYTE, SPRITE(N)\nVSYNC", "The number of the last sprite has to be fixed.")]
    [InlineData("DIM SPRITE(15), A AS BYTE\nVSYNC : A = HITBG(1)", "HITBG only works with 8 sprites, because more of them share the C64's own. FLAGS tells what is on the map at a place.")]
    [InlineData("DIM A AS BYTE\nA = HIT(1, 8)", "The C64 has sprites 0 to 7. For more, begin the program with DIM SPRITE(23).")]
    [InlineData("DIM SPRITE(15)\nSPRITE 9, SPRITES.SHIP_BODY, 50, 60", "With more than 8 sprites, they show and move at VSYNC, and the program has none.")]
    public void MistakesAreExplained(string text, string message) => Assert.Equal(message, Assert.Single(Convert(text).Diagnostics).Message);

    /// <summary>The box around the pixels of a sprite, found pixel by pixel.</summary>
    private static (int Left, int Top, int Right, int Bottom) Box(Sprite sprite)
    {
        var width = sprite.Multicolor ? 2 : 1;
        var pixels = Enumerable.Range(0, 24 * 21).Where(p =>
        {
            var x = p % 24 / width * width;
            var bits = sprite.Data[(p / 24 * 3) + (x / 8)] >> (8 - width - (x % 8));
            return (bits & ((1 << width) - 1)) != 0;
        }).ToList();
        return (pixels.Min(p => p % 24), pixels.Min(p => p / 24), pixels.Max(p => p % 24) + 1, pixels.Max(p => p / 24) + 1);
    }

    [Theory]
    [InlineData(23, false)]
    [InlineData(7, false)]
    [InlineData(23, true)]
    [InlineData(7, true)]
    public async Task TouchingAndSortingWork(int last, bool looks)
    {
        var jar = Environment.GetEnvironmentVariable("KICKASS_JAR");
        var vice = Environment.GetEnvironmentVariable("VICE_PATH");
        var java = JavaLocator.Find();
        Assert.SkipWhen(string.IsNullOrEmpty(jar) || java is null || string.IsNullOrEmpty(vice), "Set KICKASS_JAR and VICE_PATH to run this test.");
        var ct = TestContext.Current.CancellationToken;
        File.WriteAllText(_project.EntryPath, $$"""
            DIM SPRITE({{last}})
            DIM I AS BYTE, X({{last}}) AS WORD, Y({{last}}) AS BYTE, F({{last}}) AS BYTE, H({{last}}) AS BYTE, A AS BYTE, S({{last}}) AS BYTE
            again:
            FOR I = 0 TO {{last}}
              X(I) = 200 + RANDOM(120) : Y(I) = 40 + RANDOM(215) : F(I) = RANDOM(2)
              SPRITE I, SPRITES.ALIEN_FLY(F(I)), X(I), Y(I){{(looks ? " : S(I) = RANDOM(8) : SPRITE I SIZE 1 + (S(I) AND 1), 1 + (S(I) AND 2) / 2 : IF S(I) > 3 THEN SPRITE I BEHIND ON ELSE SPRITE I BEHIND OFF" : string.Empty)}}
            NEXT
            SPRITE 5 OFF
            SPRITE 2, SPRITES.SHIP_BODY, X(2), Y(2)
            FOR I = 0 TO {{last}} : H(I) = HIT(I, 2) : NEXT
            {{(last > 7 ? "A = HIT(2)" : "A = 0")}}
            VSYNC : VSYNC
            GOTO again
            """);
        var build = await new KsbBuilder(new KickAssemblerRunner(java!, jar!)).BuildAsync(_project, cancellationToken: ct);
        Assert.True(build.Success, string.Join('\n', build.Diagnostics) + build.Output);
        Assert.Empty(build.Diagnostics);
        ViceSymbols.WriteLabelsOnly(_project.ViceSymbolsPath, _project.DebugLabelsPath);
        var info = _project.Language.LoadDebugInfo(_project);
        var sheet = SpriteSheet.Load(Path.Combine(_dir, "assets", "sprites.sprites.json"));
        var fly = sheet.Animations.First(a => a.Name == "alien_fly").Frames.Select(f => Box(sheet.Sprites[f])).ToList();
        var ship = Box(sheet.Sprites.First(s => s.Name == "ship_body"));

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
            async Task<byte[]> Read(string name, int size = 1)
            {
                var address = info.Labels.First(l => l.Name == name).Address;
                return await session.ReadMemoryAsync(address, (ushort)(address + size - 1), ct);
            }

            for (var round = 0; round < 25; round++)
            {
                await pauses.Reader.ReadAsync(ct).AsTask().WaitAsync(TimeSpan.FromSeconds(60), ct);
                var count = last + 1;
                var (low, high) = (await Read("var_x_lo", count), await Read("var_x_hi", count));
                var x = low.Zip(high).Select(b => b.First | (b.Second << 8)).ToList();
                var y = await Read("var_y", count);
                var frames = await Read("var_f", count);
                var look = await Read("var_s", count);
                var hits = await Read("var_h", count);
                var expected = Enumerable.Range(0, count).Select(i =>
                {
                    var one = Place(i == 2 ? ship : fly[frames[i] % fly.Count], i);
                    var two = Place(ship, 2);
                    return i != 5 && one.Left < two.Right && two.Left < one.Right && one.Top < two.Bottom && two.Top < one.Bottom;
                }).ToList();
                (int Left, int Top, int Right, int Bottom) Place((int Left, int Top, int Right, int Bottom) box, int i)
                {
                    var (wide, tall) = (1 + (look[i] & 1), 1 + ((look[i] >> 1) & 1));
                    return (x[i] + (box.Left * wide), y[i] + (box.Top * tall), x[i] + (box.Right * wide), y[i] + (box.Bottom * tall));
                }

                Assert.Equal(expected, hits.Select(h => h != 0));
                if (looks && last == 7)
                {
                    // The registers of the VIC-II, in the order of the bits in S.
                    foreach (var (register, bit) in new[] { ((ushort)0xd01d, 1), ((ushort)0xd017, 2), ((ushort)0xd01b, 4) })
                    {
                        Assert.Equal(Enumerable.Range(0, 8).Sum(i => (look[i] & bit) != 0 ? 1 << i : 0), (await session.ReadMemoryAsync(register, register, ct))[0]);
                    }
                }

                if (last > 7)
                {
                    Assert.Equal(expected.Where((_, i) => i != 2).Any(e => e), (await Read("var_a"))[0] != 0);

                    // The list that shows has every sprite that can be seen, from top to bottom.
                    var from = (await Read("rt_sprites_shown"))[0];
                    var to = (await Read("rt_sprites_end"))[0];
                    Assert.Equal(y.Where((v, i) => i != 5 && v < 250).Order(), (await Read("rt_list_y", 32 + count))[from..to]);
                    if (looks)
                    {
                        var shown = Enumerable.Range(0, count).Where(i => i != 5 && y[i] < 250).Select(i => (y[i], (look[i] & 2) != 0 ? 42 : 21)).Order();
                        Assert.Equal(shown, (await Read("rt_list_y", 32 + count))[from..to].Zip(await Read("rt_list_height", 32 + count) is var heights ? heights[from..to] : []).Select(p => (p.First, (int)p.Second)).Order());
                    }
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
