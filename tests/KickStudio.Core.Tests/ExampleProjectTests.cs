using KickStudio.Core.Assets;
using KickStudio.Core.Build;
using KickStudio.Core.Projects;

namespace KickStudio.Core.Tests;

// The sample projects in examples/ export cleanly, and their code uses only labels and macros that the export writes.
public sealed class ExampleProjectTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kickstudio-examples-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Theory]
    [InlineData("sample-game", new[] { "title_show", "playfield_draw", "gameover_show", "SUBTUNE_GAME", "SFX_SHOOT", "FONT_D018" })]
    [InlineData("scroll-sample", new[] { "cave_draw", "cave_char_flags", "title_show", "CAVE_MAP_H", "ship_crash_frames", "SUBTUNE_RUN", "SFX_CRASH", "ROCK_D018" })]
    [InlineData("sprite-swarm", new[] { "swarm_show", "BALL_BALL_POINTER", "SUBTUNE_TITLE" })]
    public void ExampleExportsItsAssets(string name, string[] names)
    {
        var source = FindExample(name);
        Copy(source, _dir);
        var project = KickProject.Load(_dir);

        var diagnostics = AssetPipeline.Run(project);

        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        var generated = string.Join("\n", Directory.GetFiles(project.GeneratedDirectory, "*.asm").Select(File.ReadAllText));
        foreach (var label in names)
        {
            Assert.Contains(label, generated);
            Assert.Contains(label, File.ReadAllText(project.EntryPath));
        }

        // Every sample has sprites, so each gets the multiplexer, which assets.asm leaves out.
        Assert.True(File.Exists(Path.Combine(project.GeneratedDirectory, MultiplexerSource.FileName)));
        Assert.DoesNotContain(MultiplexerSource.FileName, File.ReadAllText(Path.Combine(project.GeneratedDirectory, "assets.asm")));
    }

    internal static string FindExamples()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var examples = Path.Combine(dir.FullName, "examples");
            if (Directory.Exists(Path.Combine(examples, "kick-assembler")))
            {
                return examples;
            }
        }

        throw new DirectoryNotFoundException("examples/ not found above " + AppContext.BaseDirectory);
    }

    /// <summary>The folder of a sample project. The samples are in one folder for each language.</summary>
    internal static string FindExample(string name) =>
        Directory.GetDirectories(FindExamples()).Select(language => Path.Combine(language, name)).Single(Directory.Exists);

    internal static void Copy(string from, string to)
    {
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(from, file);
            if (relative.StartsWith("build" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                continue;
            }

            var target = Path.Combine(to, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }
}
