using KickStudio.Core.Assets;
using KickStudio.Core.Projects;

namespace KickStudio.Core.Tests;

public sealed class ProjectFilesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kickstudio-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private string Assets(string name)
    {
        var folder = Path.Combine(_dir, "assets");
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, name);
    }

    [Theory]
    [InlineData("hero.sprites.json", "player", "player.sprites.json")]
    [InlineData("hero.sprites.json", "player.json", "player.sprites.json")]
    [InlineData("hero.sprites.json", " player.sprites.json ", "player.sprites.json")]
    [InlineData("font.charset.json", "rock", "rock.charset.json")]
    [InlineData("main.asm", "game", "game.asm")]
    [InlineData("main.asm", "game.inc", "game.inc")]
    public void RenameTargetKeepsTheKindOfFile(string file, string typed, string expected)
    {
        Assert.Equal(Path.Combine(_dir, expected), ProjectFiles.RenameTarget(Path.Combine(_dir, file), typed));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("sub/name")]
    [InlineData("a:b")]
    [InlineData(".sprites.json")]
    public void RenameTargetRefusesNamesThatAreNotFileNames(string typed)
    {
        Assert.Null(ProjectFiles.RenameTarget(Path.Combine(_dir, "hero.sprites.json"), typed));
    }

    [Fact]
    public void RenamingASpriteSheetRenamesItsLabelsInCode()
    {
        var project = KickProject.Create(_dir, "demo");
        var sheet = Assets("hero.sprites.json");
        SpriteSheet.CreateDefault().Save(sheet);
        File.WriteAllText(project.EntryPath, """
            lda #HERO_POINTER
            sta $07f8
            lda hero_walk_frames,x
            jsr superhero      // not ours
            lda my_hero        // not ours either
            // hero sprite
            #import "assets.asm"
            """);

        var refs = ProjectFiles.FindReferences(project, sheet);
        Assert.Equal("hero", refs.Label);
        Assert.Equal(3, Assert.Single(refs.LabelUses).Count);

        var changed = ProjectFiles.Rename(project, sheet, Assets("player.sprites.json"), updateReferences: true);

        Assert.True(File.Exists(Assets("player.sprites.json")));
        Assert.False(File.Exists(sheet));
        Assert.Equal([project.EntryPath], changed);
        var code = File.ReadAllText(project.EntryPath);
        Assert.Contains("lda #PLAYER_POINTER", code);
        Assert.Contains("lda player_walk_frames,x", code);
        Assert.Contains("jsr superhero", code);
        Assert.Contains("lda my_hero", code);
        Assert.Contains("// player sprite", code);
    }

    [Fact]
    public void RenamingAnAssetOutOfAndIntoAClashUpdatesBothAssetsLabels()
    {
        var project = KickProject.Create(_dir, "demo");
        var charset = Assets("medusa.charset.json");
        SpriteSheet.CreateDefault().Save(Assets("medusa.sprites.json"));
        new CharSet().Save(charset);
        const string Clashing = "lda #MEDUSA_SPRITES_COUNT\nldx #MEDUSA_CHARSET_COUNT\nldy medusa_charset_colors\n";
        File.WriteAllText(project.EntryPath, Clashing);

        Assert.Equal("medusa_charset", ProjectFiles.FindReferences(project, charset).Label);
        var font = Assets("font.charset.json");
        var changes = ProjectFiles.LabelChanges(project, charset, font);
        Assert.Equal([("medusa_charset", "font", 2), ("medusa_sprites", "medusa", 1)],
            changes.Select(c => (c.OldLabel, c.NewLabel, Assert.Single(c.Uses).Count)));
        Assert.Equal("medusa_sprites", Assert.Single(ProjectFiles.LabelChanges(project, charset, null)).OldLabel);

        ProjectFiles.Rename(project, charset, font, updateReferences: true);
        Assert.Equal("lda #MEDUSA_COUNT\nldx #FONT_COUNT\nldy font_colors\n", File.ReadAllText(project.EntryPath));

        ProjectFiles.Rename(project, font, charset, updateReferences: true);
        Assert.Equal(Clashing, File.ReadAllText(project.EntryPath));
    }

    [Fact]
    public void JustRenameLeavesCodeAlone()
    {
        var project = KickProject.Create(_dir, "demo");
        var sheet = Assets("hero.sprites.json");
        SpriteSheet.CreateDefault().Save(sheet);
        File.WriteAllText(project.EntryPath, "lda #HERO_POINTER\n");

        var changed = ProjectFiles.Rename(project, sheet, Assets("player.sprites.json"), updateReferences: false);

        Assert.Empty(changed);
        Assert.Equal("lda #HERO_POINTER\n", File.ReadAllText(project.EntryPath));
    }

    [Fact]
    public void RenamingACharsetRetargetsMapsAndScreens()
    {
        var project = KickProject.Create(_dir, "demo");
        var font = Assets("font.charset.json");
        new CharSet().Save(font);
        TileMap.CreateDefault("font.charset.json").Save(Assets("level.map.json"));
        Directory.CreateDirectory(Path.Combine(_dir, "assets", "screens"));
        PetsciiScreen.CreateDefault("../font.charset.json").Save(Assets(Path.Combine("screens", "title.screen.json")));
        PetsciiScreen.CreateDefault().Save(Assets("rom.screen.json"));

        var refs = ProjectFiles.FindReferences(project, font);
        Assert.Equal(2, refs.CharsetUsers.Count);

        ProjectFiles.Rename(project, font, Assets("rock.charset.json"), updateReferences: true);

        Assert.Equal("rock.charset.json", TileMap.Load(Assets("level.map.json")).Charset);
        Assert.Equal("../rock.charset.json", PetsciiScreen.Load(Assets(Path.Combine("screens", "title.screen.json"))).Charset);
        Assert.Null(PetsciiScreen.Load(Assets("rom.screen.json")).Charset);
    }

    [Fact]
    public void RenamingASourceFileFixesImportsAndTheEntry()
    {
        var project = KickProject.Create(_dir, "demo");
        var macros = Path.Combine(_dir, "src", "macros.inc");
        File.WriteAllText(macros, "// macros\n");
        File.WriteAllText(project.EntryPath, """
            #import "macros.inc"
            #importif DEBUG "macros.inc"
            #import "assets.asm"
            """);

        Assert.Equal(2, Assert.Single(ProjectFiles.FindReferences(project, macros).Imports).Count);
        ProjectFiles.Rename(project, macros, Path.Combine(_dir, "src", "util.inc"), updateReferences: true);
        var code = File.ReadAllText(project.EntryPath);
        Assert.Contains("#import \"util.inc\"", code);
        Assert.Contains("#importif DEBUG \"util.inc\"", code);
        Assert.Contains("#import \"assets.asm\"", code);

        var entry = project.EntryPath;
        Assert.True(ProjectFiles.FindReferences(project, entry).IsEntry);
        ProjectFiles.Rename(project, entry, Path.Combine(_dir, "src", "game.asm"), updateReferences: false);
        Assert.Equal("src/game.asm", project.Manifest.Entry);
        Assert.Equal("src/game.asm", KickProject.Load(_dir).Manifest.Entry);
    }

    [Fact]
    public void RenameRefusesAnExistingNameButAllowsACaseChange()
    {
        var project = KickProject.Create(_dir, "demo");
        SpriteSheet.CreateDefault().Save(Assets("a.sprites.json"));
        SpriteSheet.CreateDefault().Save(Assets("b.sprites.json"));

        Assert.Throws<IOException>(() => ProjectFiles.Rename(project, Assets("a.sprites.json"), Assets("b.sprites.json"), true));

        ProjectFiles.Rename(project, Assets("a.sprites.json"), Assets("A.sprites.json"), true);
        Assert.Contains("A.sprites.json", Directory.GetFiles(Path.Combine(_dir, "assets")).Select(Path.GetFileName));
    }
}
