using KickStudio.Core.Assets;
using KickStudio.Core.Build;
using KickStudio.Core.Language;
using KickStudio.Core.Projects;

namespace KickStudio.Core.Tests;

// Assets with the same name get separate labels, but only when the short ones would clash.
public sealed class AssetLabelsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kickstudio-labels-" + Guid.NewGuid().ToString("N"));
    private readonly KickProject _project;

    public AssetLabelsTests() => _project = KickProject.Create(_dir, "demo");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Asset(string name)
    {
        var path = Path.Combine(_dir, "assets", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }

    private string Label(string name) => AssetLabels.Resolve(_project).For(Asset(name))!;

    /// <summary>Exports the project and checks that no name is defined twice, which Kick Assembler refuses.</summary>
    private (IReadOnlyList<Diagnostic> Diagnostics, HashSet<string> Names) Export()
    {
        var diagnostics = AssetPipeline.Run(_project);
        var names = AssetPipeline.GenerateIncludes(_project)
            .SelectMany(f => AssetSymbols.Parse(f.Key, f.Value))
            .Select(s => s.Kind == AssetSymbolKind.Macro ? s.Name + "()" : s.Name)
            .ToList();
        Assert.Empty(names.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key));
        return (diagnostics, [.. names]);
    }

    [Fact]
    public void SpritesAndCharsetWithTheSameNameGetTheirTypeInTheLabels()
    {
        SpriteSheet.CreateDefault().Save(Asset("medusa.sprites.json"));
        new CharSet().Save(Asset("medusa.charset.json"));

        var (diagnostics, names) = Export();

        Assert.Superset(new HashSet<string> { "MEDUSA_SPRITES_COUNT", "MEDUSA_CHARSET_COUNT", "medusa_sprites", "medusa_charset" }, names);
        Assert.DoesNotContain("MEDUSA_COUNT", names);
        Assert.Equal(2, diagnostics.Count);
        Assert.All(diagnostics, d => Assert.Equal(DiagnosticSeverity.Info, d.Severity));
        Assert.Contains(diagnostics, d => d.Message.Contains("MEDUSA_COUNT") && d.Message.Contains("medusa_sprites"));
    }

    [Fact]
    public void EveryTypeCanHaveTheSameName()
    {
        SpriteSheet.CreateDefault().Save(Asset("title.sprites.json"));
        new CharSet().Save(Asset("title.charset.json"));
        TileMap.CreateDefault("title.charset.json").Save(Asset("title.map.json"));
        PetsciiScreen.CreateDefault("title.charset.json").Save(Asset("title.screen.json"));
        C64Bitmap.CreateDefault().Save(Asset("title.bitmap.json"));

        var (diagnostics, names) = Export();

        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains("title_screen_show()", names);
        Assert.Contains("title_bitmap_show()", names);

        // The screen follows its charset's label.
        Assert.Contains(".label TITLE_SCREEN_D018 = TITLE_CHARSET_D018 |",
            File.ReadAllText(Path.Combine(_project.GeneratedDirectory, "title.screen.asm")));
    }

    [Fact]
    public void SameNameWithoutAClashKeepsTheShortLabels()
    {
        new CharSet().Save(Asset("cave.charset.json"));
        TileMap.CreateDefault("cave.charset.json").Save(Asset("cave.map.json"));

        var (diagnostics, names) = Export();

        Assert.Empty(diagnostics);
        Assert.Contains("CAVE_COUNT", names);
        Assert.Contains("CAVE_MAP_W", names);
    }

    [Fact]
    public void SameTypeInAnotherFolderGetsTheFolder()
    {
        SpriteSheet.CreateDefault().Save(Asset(Path.Combine("enemies", "bat.sprites.json")));
        Assert.Equal("bat", Label(Path.Combine("enemies", "bat.sprites.json")));

        SpriteSheet.CreateDefault().Save(Asset("bat.sprites.json"));
        var (diagnostics, _) = Export();

        Assert.Equal("enemies_bat", Label(Path.Combine("enemies", "bat.sprites.json")));
        Assert.Equal("bat", Label("bat.sprites.json"));
        Assert.Equal(DiagnosticSeverity.Info, Assert.Single(diagnostics).Severity);
    }

    [Fact]
    public void ALongerFileNameCanClashWithANameInsideAnotherAsset()
    {
        var sheet = SpriteSheet.CreateDefault();
        sheet.Sprites[0].Name = "walk";
        sheet.Save(Asset("hero.sprites.json"));
        SpriteSheet.CreateDefault().Save(Asset("hero_walk.sprites.json"));

        var (diagnostics, _) = Export();

        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal("hero_sprites", Label("hero.sprites.json"));
    }

    [Fact]
    public void NamesThatStayTheSameAreAnErrorThatNamesBothFiles()
    {
        new CharSet().Save(Asset("a-b.charset.json"));
        new CharSet().Save(Asset("a b.charset.json"));

        var problem = Assert.Single(AssetPipeline.Run(_project));

        Assert.Equal(DiagnosticSeverity.Error, problem.Severity);
        Assert.Contains("a-b.charset.json", problem.Message);
        Assert.Contains("a b.charset.json", problem.Message);
    }

    [Fact]
    public void ABrokenAssetIsReportedOnceAndStopsNothing()
    {
        File.WriteAllText(Asset("medusa.sprites.json"), "{ broken");
        new CharSet().Save(Asset("medusa.charset.json"));

        Assert.Equal(DiagnosticSeverity.Error, Assert.Single(AssetPipeline.Run(_project)).Severity);
        Assert.Equal("medusa", Label("medusa.charset.json"));
    }
}
