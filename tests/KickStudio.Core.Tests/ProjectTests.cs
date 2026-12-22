using KickStudio.Core.Build;
using KickStudio.Core.Projects;

namespace KickStudio.Core.Tests;

public sealed class ProjectTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kickstudio-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void LoadAcceptsTheManifestFileOrItsFolder()
    {
        var created = KickProject.Create(_dir, "My Game");

        var fromFile = KickProject.Load(created.ManifestPath);
        var fromFolder = KickProject.Load(_dir);

        Assert.Equal(created.RootDirectory, fromFile.RootDirectory);
        Assert.Equal(created.RootDirectory, fromFolder.RootDirectory);
        Assert.Equal("My Game", fromFile.Manifest.Name);
    }

    [Fact]
    public void CreateWritesManifestAndStarterProgram()
    {
        var project = KickProject.Create(_dir, "My Game");

        Assert.True(File.Exists(project.ManifestPath));
        Assert.True(File.Exists(project.EntryPath));
        Assert.Contains("BasicUpstart2", File.ReadAllText(project.EntryPath));
        Assert.Equal("my_game", project.Manifest.OutputName);
        Assert.EndsWith(Path.Combine("build", "my_game.prg"), project.ProgramPath);
    }

    [Fact]
    public void CreateRefusesExistingProject()
    {
        KickProject.Create(_dir, "a");
        Assert.Throws<IOException>(() => KickProject.Create(_dir, "b"));
    }

    [Fact]
    public void ManifestRoundTrips()
    {
        var created = KickProject.Create(_dir, "game");
        created.Manifest.LibraryDirectories.Add("lib");
        created.Manifest.ActiveProfile = "Release";
        created.Save();

        var loaded = KickProject.Load(_dir);
        Assert.Equal("Release", loaded.Manifest.ActiveProfile);
        Assert.Equal(["lib"], loaded.Manifest.LibraryDirectories);
        Assert.Equal(["DEBUG"], loaded.Manifest.Profiles["Debug"].Defines);
    }

    [Fact]
    public void LibraryDirectoryProblemNamesEntriesThatAreNotFolders()
    {
        var project = KickProject.Create(_dir, "game");
        Directory.CreateDirectory(Path.Combine(_dir, "lib"));
        File.WriteAllText(Path.Combine(_dir, "music.prg"), string.Empty);

        Assert.Null(project.LibraryDirectoryProblem("lib"));
        Assert.Null(project.LibraryDirectoryProblem(Path.Combine(_dir, "lib")));
        Assert.Equal("music.prg is a file, not a folder.", project.LibraryDirectoryProblem("music.prg"));
        Assert.Equal("The folder missing does not exist.", project.LibraryDirectoryProblem("missing"));
        Assert.Contains("not a valid path", project.LibraryDirectoryProblem("bad\0path"));
    }

    [Fact]
    public void ManifestUsesCamelCaseAndAllowsComments()
    {
        var manifest = ProjectManifest.FromJson("""
            {
              // comment
              "name": "x",
              "entry": "main.asm",
              "activeProfile": "Debug",
            }
            """);
        Assert.Equal("main.asm", manifest.Entry);
        Assert.Contains("\"outputDirectory\"", manifest.ToJson());
    }

    [Fact]
    public void FullBuildArgumentsIncludeDebugOutputsAndDefines()
    {
        var project = KickProject.Create(_dir, "game");
        var args = KickAssemblerCommand.BuildArguments(project, BuildMode.Full);

        Assert.Equal(project.EntryPath, args[0]);
        Assert.Contains("-debugdump", args);
        Assert.Contains("-vicesymbols", args);
        Assert.Contains("-showmem", args);
        Assert.DoesNotContain("-noeval", args);
        AssertPair(args, "-define", "DEBUG");
        AssertPair(args, "-asminfofile", project.AsmInfoPath);
        AssertPair(args, "-libdir", project.GeneratedDirectory);
    }

    [Fact]
    public void CheckArgumentsUseScratchFolderAndReplaceUnsavedFiles()
    {
        var project = KickProject.Create(_dir, "game");
        var replacements = new Dictionary<string, string> { [project.EntryPath] = "/tmp/unsaved.asm" };
        var args = KickAssemblerCommand.BuildArguments(project, BuildMode.Check, replacements).ToList();

        // Full evaluation (no -noeval) so unknown labels are reported, but into a scratch folder.
        Assert.DoesNotContain("-noeval", args);
        Assert.DoesNotContain("-debugdump", args);
        AssertPair(args, "-odir", project.CheckDirectory);
        AssertPair(args, "-asminfofile", project.CheckAsmInfoPath);
        Assert.DoesNotContain(project.ProgramPath, args);
        var i = args.IndexOf("-replacefile");
        Assert.Equal(project.EntryPath, args[i + 1]);
        Assert.Equal("/tmp/unsaved.asm", args[i + 2]);
    }

    private static void AssertPair(IReadOnlyList<string> args, string flag, string value)
    {
        for (var i = 0; i < args.Count - 1; i++)
        {
            if (args[i] == flag && args[i + 1] == value)
            {
                return;
            }
        }

        Assert.Fail($"Expected {flag} {value} in: {string.Join(' ', args)}");
    }
}
