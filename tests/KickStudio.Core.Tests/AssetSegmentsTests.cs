using KickStudio.Core.Assets;
using KickStudio.Core.Build;
using KickStudio.Core.Projects;

namespace KickStudio.Core.Tests;

/// <summary>Auto-placed assets skip the bitmaps in their own segment, and only those.</summary>
public sealed class AssetSegmentsTests : IDisposable
{
    private const string Skip = "// skip a bitmap";

    private readonly string _dir = Directory.CreateTempSubdirectory("kickstudio-segments-").FullName;
    private readonly KickProject _project;

    public AssetSegmentsTests()
    {
        _project = KickProject.Create(_dir, "demo");
        new C64Bitmap().Save(Path.Combine(_dir, "assets", "title.bitmap.json"));
        new TileMap().Save(Path.Combine(_dir, "assets", "rooms.map.json"));
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Generated(string name) => File.ReadAllText(Path.Combine(_project.GeneratedDirectory, name));

    private bool MapSkipsTheBitmap(string main)
    {
        File.WriteAllText(_project.EntryPath, main);
        Assert.Empty(AssetPipeline.Run(_project));
        return Generated("rooms.map.asm").Contains(Skip, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(".segment Title\n#import \"title.bitmap.asm\"\n.segment Story\n#import \"rooms.map.asm\"")]
    [InlineData("#import \"title.bitmap.asm\"\n.segment Story\n#import \"assets.asm\"")]
    [InlineData(".segment Story\n#import \"rooms.map.asm\"\n.segment Title\n#import \"assets.asm\"")]
    [InlineData(".segment Title\n#import \"title.bitmap.asm\"\n// .segment Title\n/* .segment Title */\n.segment Story \"Rooms\"\n#import \"../build/gen/rooms.map.asm\"")]
    [InlineData(".segment Story\n#import \"rooms.map.asm\"\n.segment Title\n#import \"title.bitmap.asm\"\n.file [name=\"title.prg\", segments=\"Title\"]\n.file [name=\"story.prg\", segments=\"Story\"]")]
    public void MapsIgnoreABitmapInAnotherSegment(string main) => Assert.False(MapSkipsTheBitmap(main));

    [Theory]
    [InlineData("#import \"assets.asm\"")]
    [InlineData(".segment Story\n#import \"assets.asm\"")]
    [InlineData(".segment A\n#import \"title.bitmap.asm\"\n.segment B\n.segment A\n#import \"rooms.map.asm\"")]
    // Both segments go into one program, so they do share memory.
    [InlineData(".file [name=\"game.prg\", segments=\"Title, Story\"]\n.segment Title\n#import \"title.bitmap.asm\"\n.segment Story\n#import \"rooms.map.asm\"")]
    [InlineData(".segmentdef All [segments=\"Title,Story\"]\n.segment Title\n#import \"title.bitmap.asm\"\n.segment Story\n#import \"rooms.map.asm\"")]
    [InlineData(".segmentdef Both [segments=\"Title\"]\n.file [name=\"game.prg\", segments=\"Both,Story\"]\n.segment Title\n#import \"title.bitmap.asm\"\n.segment Story\n#import \"rooms.map.asm\"")]
    // Which segment applies depends on something this doesn't evaluate.
    [InlineData(".segment Title\n#import \"title.bitmap.asm\"\n#if STORY\n.segment Story\n#endif\n#import \"rooms.map.asm\"")]
    [InlineData(".segment Title\n#import \"title.bitmap.asm\"\n.if (STORY) .segment Story\n#import \"rooms.map.asm\"")]
    [InlineData(".segment Title\n#import \"title.bitmap.asm\"\n.if (STORY)\n{\n.segment Story\n}\n#import \"rooms.map.asm\"")]
    [InlineData(".segment Story\n#importif STORY \"rooms.map.asm\"\n.segment Title\n#import \"assets.asm\"")]
    // The map is not imported anywhere yet.
    [InlineData(".segment Title\n#import \"title.bitmap.asm\"")]
    public void MapsSkipABitmapThatMayShareTheirMemory(string main) => Assert.True(MapSkipsTheBitmap(main));

    [Fact]
    public void SegmentsAreFollowedThroughImportedSourceFiles()
    {
        File.WriteAllText(Path.Combine(_dir, "src", "title.asm"), "#importonce\n.segment Title\n#import \"title.bitmap.asm\"\n#import \"main.asm\"\n");
        Assert.True(MapSkipsTheBitmap("#import \"title.asm\"\n#import \"rooms.map.asm\""));
        Assert.False(MapSkipsTheBitmap("#import \"title.asm\"\n.segment Story\n#import \"title.asm\"\n#import \"rooms.map.asm\""));
    }

    [Fact]
    public void EveryKindOfAssetIgnoresABitmapInAnotherSegment()
    {
        new SpriteSheet().Save(Path.Combine(_dir, "assets", "hero.sprites.json"));
        new CharSet().Save(Path.Combine(_dir, "assets", "font.charset.json"));
        new PetsciiScreen().Save(Path.Combine(_dir, "assets", "menu.screen.json"));
        new Sound.Song().Save(Path.Combine(_dir, "assets", "one.song.json"));
        string[] includes = ["hero.sprites.asm", "font.charset.asm", "menu.screen.asm", "sound.asm"];

        Assert.True(MapSkipsTheBitmap("#import \"assets.asm\""));
        Assert.All(includes, name => Assert.Contains(Skip, Generated(name)));
        Assert.False(MapSkipsTheBitmap(".segment Title\n#import \"title.bitmap.asm\"\n.segment Game\n#import \"assets.asm\""));
        Assert.All(includes, name => Assert.DoesNotContain(Skip, Generated(name)));

        new Sound.Song().Save(Path.Combine(_dir, "assets", "two.song.json"));
        MapSkipsTheBitmap(".segment Title\n#import \"title.bitmap.asm\"\n#import \"one.song.asm\"\n.segment Game\n#import \"two.song.asm\"\n#import \"assets.asm\"");
        Assert.Contains(Skip, Generated("one.song.asm"));
        Assert.DoesNotContain(Skip, Generated("two.song.asm"));
    }

    /// <summary>A KickStudio BASIC program leaves out what it doesn't use, so a bitmap that only the project has takes no memory.</summary>
    [Theory]
    [InlineData("SHOW TITLE", "$870f", "$87e7")]
    [InlineData("SHOW OTHER", "$87e7", "$870f")]
    [InlineData("SHOW TITLE\nASM\n#import \"other.bitmap.asm\"\nEND ASM", "$87e7", "$9fff")]
    public async Task ABasicProgramOnlySkipsTheBitmapsItHas(string program, string skipped, string ignored)
    {
        var dir = Path.Combine(_dir, "basic");
        var project = KickProject.Create(dir, "basic", Languages.ProjectLanguage.KickStudioBasic);
        new C64Bitmap { Address = "$6000" }.Save(Path.Combine(dir, "assets", "title.bitmap.json"));
        new C64Bitmap { Address = "$a000" }.Save(Path.Combine(dir, "assets", "other.bitmap.json"));
        new PetsciiScreen().Save(Path.Combine(dir, "assets", "menu.screen.json"));
        File.WriteAllText(project.EntryPath, $"{program}\nSHOW MENU");
        Assert.Empty((await new Basic.KsbBuilder(new AssetsOnly()).BuildAsync(project, cancellationToken: TestContext.Current.CancellationToken)).Diagnostics);
        var screen = File.ReadAllText(Path.Combine(project.GeneratedDirectory, "menu.screen.asm"));
        Assert.Equal((true, false), (screen.Contains(skipped, StringComparison.Ordinal), screen.Contains(ignored, StringComparison.Ordinal)));
    }

    /// <summary>Does what a build does with the assets, and leaves Kick Assembler out.</summary>
    private sealed class AssetsOnly : IProjectBuilder
    {
        public Task<BuildResult> BuildAsync(KickProject project, BuildMode mode = BuildMode.Full, IReadOnlyDictionary<string, string>? replacements = null, Action<string>? onOutputLine = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new BuildResult(true, 0, string.Empty, AssetPipeline.Run(project, replacements), null, TimeSpan.Zero));
    }

    [Fact]
    public void LiveChecksUseTheUnsavedSource()
    {
        Assert.True(MapSkipsTheBitmap("#import \"assets.asm\""));
        var scratch = Path.Combine(_dir, "scratch.asm");
        File.WriteAllText(scratch, ".segment Title\n#import \"title.bitmap.asm\"\n.segment Story\n#import \"rooms.map.asm\"");
        AssetPipeline.Run(_project, new Dictionary<string, string> { [_project.EntryPath] = scratch });
        Assert.DoesNotContain(Skip, Generated("rooms.map.asm"));
    }
}
