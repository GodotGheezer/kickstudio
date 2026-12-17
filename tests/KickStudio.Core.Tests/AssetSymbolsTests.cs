using KickStudio.Core.Assets;
using KickStudio.Core.Language;
using KickStudio.Core.Projects;

namespace KickStudio.Core.Tests;

// Completion knows the names the assets generate, from includes made in memory.
public sealed class AssetSymbolsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kickstudio-symbols-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void SampleGameNamesComeWithValuesCommentsAndTheirAsset()
    {
        ExampleProjectTests.Copy(Path.Combine(ExampleProjectTests.FindExamples(), "sample-game"), _dir);
        var project = KickProject.Load(_dir);

        var symbols = AssetSymbols.For(project).ToDictionary(s => s.Name);

        // Nothing is written: completion works before the first build.
        Assert.False(Directory.Exists(project.GeneratedDirectory));

        var pointer = symbols["SPRITES_SHIP_BODY_POINTER"];
        Assert.Equal(AssetSymbolKind.Value, pointer.Kind);
        Assert.Equal("= SPRITES_POINTER + 1", pointer.Detail);
        Assert.Equal("assets/sprites.sprites.json", pointer.Source);

        Assert.Equal("$d021", symbols["FONT_BG"].Comment);
        Assert.Equal(AssetSymbolKind.Value, symbols["SFX_SHOOT"].Kind);
        Assert.Equal(AssetSymbolKind.Value, symbols["SUBTUNE_GAME"].Kind);

        var draw = symbols["playfield_draw"];
        Assert.Equal(AssetSymbolKind.Macro, draw.Kind);
        Assert.Equal("(screen, colors)", draw.Detail);
        Assert.Equal("playfield_draw(", draw.InsertText);
        Assert.StartsWith("playfield_draw(screen, colors) draws", draw.Comment);
        Assert.Equal(string.Empty, symbols["playfield_draw_index"].Comment);
        Assert.Equal("title_show()", symbols["title_show"].InsertText);

        Assert.Equal(AssetSymbolKind.Label, symbols["sound_init"].Kind);
        Assert.StartsWith("sound_init: silence the SID", symbols["sound_init"].Comment);
        Assert.Equal("binary \"font.charset.bin\"", symbols["font"].Detail);
        Assert.Contains("mpx_start", symbols.Keys);

        // The player's own labels and anything inside a macro stay out.
        Assert.DoesNotContain(symbols.Keys, n => n.StartsWith("kp_", StringComparison.Ordinal));
        Assert.DoesNotContain("!", string.Concat(symbols.Keys));
    }

    [Fact]
    public void GeneratedIncludesMatchWhatTheBuildWrites()
    {
        ExampleProjectTests.Copy(Path.Combine(ExampleProjectTests.FindExamples(), "scroll-sample"), _dir);
        var project = KickProject.Load(_dir);

        var inMemory = AssetPipeline.GenerateIncludes(project);
        AssetPipeline.Run(project);

        var written = Directory.GetFiles(project.GeneratedDirectory, "*.asm");
        Assert.Equal(written.Length, inMemory.Count);
        foreach (var path in written)
        {
            Assert.Equal(File.ReadAllText(path), inMemory[Path.GetFileName(path)]);
        }
    }
}
