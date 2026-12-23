using KickStudio.Core.Assets;
using KickStudio.Core.Projects;
using KickStudio.Core.Sound;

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

    [Fact]
    public void RenamingOneOfSeveralSongsUpdatesItsNamesInCode()
    {
        var project = KickProject.Create(_dir, "demo");
        var boss = Song.CreateDefault();
        boss.Address = "$8000";
        boss.Save(Assets("boss.song.json"));
        Song.CreateDefault().Save(Assets("boss_fight.song.json"));
        project.Manifest.Target.DiskFiles = ["build/gen/boss.prg", "build/gen/boss_fight.prg"];
        project.Save();
        File.WriteAllText(project.EntryPath, """
            lda #SUBTUNE_BOSS_MAIN
            lda #<SONG_BOSS_ADDRESS
            ldx #>song_boss
            lda #SUBTUNE_BOSS_FIGHT_MAIN
            ldx #>song_boss_fight
            song_boss_timer: .byte 0
            my_song_boss: .byte 0
            #import "boss.song.asm"
            #import "build/gen/boss_fight.song.asm"
            """);

        var path = Assets("boss.song.json");
        var refs = ProjectFiles.FindReferences(project, path);
        Assert.Equal(["build/gen/boss.prg"], refs.DiskFiles);
        Assert.Equal(1, Assert.Single(refs.Imports).Count);
        var change = Assert.Single(ProjectFiles.LabelChanges(project, path, Assets("dragon.song.json")));
        Assert.Equal(3, Assert.Single(change.Uses).Count);

        var changed = ProjectFiles.Rename(project, path, Assets("dragon.song.json"), updateReferences: true);
        Assert.Equal([project.ManifestPath, project.EntryPath], changed);
        Assert.Equal("""
            lda #SUBTUNE_DRAGON_MAIN
            lda #<SONG_DRAGON_ADDRESS
            ldx #>song_dragon
            lda #SUBTUNE_BOSS_FIGHT_MAIN
            ldx #>song_boss_fight
            song_boss_timer: .byte 0
            my_song_boss: .byte 0
            #import "dragon.song.asm"
            #import "build/gen/boss_fight.song.asm"
            """, File.ReadAllText(project.EntryPath));
        Assert.Equal(["build/gen/dragon.prg", "build/gen/boss_fight.prg"], KickProject.Load(_dir).Manifest.Target.DiskFiles);

        // Every name now in the code is one the build makes.
        AssetPipeline.Run(project);
        var generated = File.ReadAllText(Path.Combine(project.GeneratedDirectory, "sound.asm"));
        Assert.Contains(".label SUBTUNE_DRAGON_MAIN ", generated);
        Assert.Contains(".label SONG_DRAGON_ADDRESS ", generated);
        Assert.True(File.Exists(Path.Combine(project.GeneratedDirectory, "dragon.song.asm")));
    }

    [Fact]
    public void RenamingASongCanEndAClashWithAnother()
    {
        var project = KickProject.Create(_dir, "demo");
        Directory.CreateDirectory(Assets("a"));
        Song.CreateDefault().Save(Assets(Path.Combine("a", "boss.song.json")));
        Song.CreateDefault().Save(Assets("boss.song.json"));
        File.WriteAllText(project.EntryPath, "lda #SUBTUNE_BOSS_MAIN\nlda #SUBTUNE_BOSS_2_MAIN\n");

        // The song in the folder comes first, so it was boss and the other one boss_2.
        ProjectFiles.Rename(project, Assets(Path.Combine("a", "boss.song.json")), Assets(Path.Combine("a", "dragon.song.json")), updateReferences: true);
        Assert.Equal("lda #SUBTUNE_DRAGON_MAIN\nlda #SUBTUNE_BOSS_MAIN\n", File.ReadAllText(project.EntryPath));
    }

    [Fact]
    public void RenamingTheOnlySongLeavesCodeAlone()
    {
        var project = KickProject.Create(_dir, "demo");
        Song.CreateDefault().Save(Assets("music.song.json"));
        File.WriteAllText(project.EntryPath, "lda #SUBTUNE_MAIN\nmusic: .byte 0\n");
        Assert.Empty(ProjectFiles.LabelChanges(project, Assets("music.song.json"), Assets("theme.song.json")));
        Assert.Empty(ProjectFiles.Rename(project, Assets("music.song.json"), Assets("theme.song.json"), updateReferences: true));
        Assert.Equal("lda #SUBTUNE_MAIN\nmusic: .byte 0\n", File.ReadAllText(project.EntryPath));
    }
}
