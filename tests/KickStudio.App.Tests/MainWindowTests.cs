using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using KickStudio.App.Views;
using KickStudio.Core.Build;
using KickStudio.Core.Projects;

[assembly: AvaloniaTestApplication(typeof(KickStudio.App.Tests.TestAppBuilder))]

// Headless Avalonia sets up its dispatcher per test; running tests in parallel lets one test's
// setup land on another test's thread ("a different thread owns it"), so run them one at a time.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace KickStudio.App.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
}

public class MainWindowTests
{
    [AvaloniaFact]
    public void MainWindowLoadsWithEditorDisabledUntilAProjectIsOpen()
    {
        var window = new MainWindow();
        window.Show();

        Assert.False(window.Editor.IsEnabled);
        Assert.Equal("No project", window.ProjectTitle.Text);
    }

    [AvaloniaFact]
    public void OpeningAProjectShowsTheEntryFileWithHighlightingInstalled()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            KickProject.Create(dir, "demo");
            var window = new MainWindow();
            window.Show();
            window.TryOpenProject(dir);

            Assert.True(window.Editor.IsEnabled);
            Assert.Contains("BasicUpstart2", window.Editor.Document.Text);
            Assert.Equal("demo", window.ProjectTitle.Text);
            Assert.Contains(ProjectFileRow.ForFile(Path.Combine("src", "main.asm")), (IEnumerable<ProjectFileRow>)window.FileList.ItemsSource!);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaFact]
    public void BasicProjectsOpenWithTheirOwnHighlightingAndHelp()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            KickProject.Create(dir, "demo", KickStudio.Core.Languages.ProjectLanguage.BasicV2);
            var window = new MainWindow();
            window.Show();
            window.TryOpenProject(dir);

            Assert.Contains("PRINT", window.Editor.Document.Text);
            Assert.Contains(ProjectFileRow.ForFile(Path.Combine("src", "main.bas")), (IEnumerable<ProjectFileRow>)window.FileList.ItemsSource!);
            Assert.Equal("basic-v2.md", window.ContextHelpPage());
            window.Editor.TextArea.PerformTextInput("st");
            Assert.Null(window.Completion);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaFact]
    public void KickStudioBasicProjectsOpenAndExport()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            var project = KickProject.Create(dir, "demo", KickStudio.Core.Languages.ProjectLanguage.KickStudioBasic);
            var window = new MainWindow();
            window.Show();
            window.TryOpenProject(dir);

            Assert.EndsWith("main.ksb", project.EntryPath);
            Assert.Contains("DIM C AS BYTE", window.Editor.Document.Text);
            Assert.Equal("kickstudio-basic.md", window.ContextHelpPage());
            Assert.True(window.ExportKickMenu.IsVisible);

            var exported = Path.Combine(dir, "src", "game.asm");
            window.ExportKick(exported);
            var text = File.ReadAllText(exported);
            Assert.Contains("// FOR C = 0 TO 15", text);
            Assert.DoesNotContain("Every build", text);
            Assert.Contains(ProjectFileRow.ForFile(Path.Combine("src", "game.asm")), (IEnumerable<ProjectFileRow>)window.FileList.ItemsSource!);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaTheory]
    [InlineData("play: IF X > $10 THEN PRINT \"HI{clr}\" ' go", "play", "entity.name.label.ksb")]
    [InlineData("play: IF X > $10 THEN PRINT \"HI{clr}\" ' go", "THEN", "keyword.control.ksb")]
    [InlineData("play: IF X > $10 THEN PRINT \"HI{clr}\" ' go", "{clr}", "constant.character.escape.ksb")]
    [InlineData("play: IF X > $10 THEN PRINT \"HI{clr}\" ' go", "' go", "comment.line.ksb")]
    [InlineData("X = LEFT$(A$, .5E-3)", "LEFT$", "support.function.ksb")]
    [InlineData("X = LEFT$(A$, .5E-3)", ".5E-3", "constant.numeric.ksb")]
    [InlineData("PRINT#1, A$", "PRINT", "keyword.control.ksb")]
    [InlineData("DIM FORTUNE AS WORD", "WORD", "storage.type.ksb")]
    [InlineData("DIM FORTUNE AS WORD", "FORTUNE", "variable.other.ksb")]
    [InlineData("ASM\n  lda #1", "lda", "keyword.mnemonic.kickass")]
    [InlineData("ASM\n  lda #1\nEND ASM\nPRINT", "PRINT", "keyword.control.ksb")]
    [InlineData("SUB SAY(WHO AS BYTE)", "SUB", "keyword.control.ksb")]
    [InlineData("SUB SAY(WHO AS BYTE)", "SAY", "entity.name.function.ksb")]
    [InlineData("SUB SAY(WHO AS BYTE)", "WHO", "variable.other.ksb")]
    [InlineData("SELECT CASE THING", "CASE", "keyword.control.ksb")]
    [InlineData("CASE 1, 2 : X = 1", "CASE", "keyword.control.ksb")]
    [InlineData("CASE = 1", "CASE", "variable.other.ksb")]
    [InlineData("IF X THEN PAUSE 30", "PAUSE", "keyword.control.ksb")]
    [InlineData("IF PAUSE THEN X = 1", "PAUSE", "variable.other.ksb")]
    [InlineData("PRINT WRAP 1, 19, 38, CENTER; S$", "WRAP", "keyword.control.ksb")]
    [InlineData("PRINT WRAP 1, 19, 38, CENTER; S$", "CENTER", "keyword.control.ksb")]
    [InlineData("IF KEY(\"W\") THEN X = 1", "KEY", "support.function.ksb")]
    [InlineData("PRINT KEY(5)", "KEY", "variable.other.ksb")]
    public void KickStudioBasicIsHighlighted(string text, string word, string scope)
    {
        var registry = new TextMateSharp.Registry.Registry(new KickStudio.App.Editor.KickAssRegistryOptions(TextMateSharp.Grammars.ThemeName.DarkPlus));
        var grammar = registry.LoadGrammar(KickStudio.Core.Basic.KsbGrammar.ScopeName);
        TextMateSharp.Grammars.IStateStack? state = null;
        var lines = text.Split('\n');
        foreach (var line in lines)
        {
            var result = grammar.TokenizeLine(line, state, TimeSpan.MaxValue);
            state = result.RuleStack;
            if (line == lines.Last(l => l.Contains(word, StringComparison.Ordinal)))
            {
                var at = line.IndexOf(word, StringComparison.Ordinal);
                Assert.Contains(scope, result.Tokens.First(t => t.StartIndex <= at && at < t.EndIndex).Scopes);
            }
        }
    }

    [AvaloniaFact]
    public void MemoryMapListsOverlapsBetweenSegmentsInOneLine()
    {
        var window = new MainWindow();
        window.Show();
        MemoryBlock[] blocks = [new("Level1", 0x4000, 0x40ff, "Rooms 1", false), new("Level2", 0x4000, 0x40ff, "Rooms 2", false)];

        window.ShowMemoryMap(blocks, MemoryMap.Check(blocks));

        var lines = ((IEnumerable<string>)window.MemoryList.ItemsSource!).ToList();
        Assert.Equal(3, lines.Count);
        Assert.Equal("1 overlap between segments (normal for overlays)", lines[^1]);
    }

    [AvaloniaFact]
    public void OpenedProjectsGoToTheRecentMenuAndDropsFindTheManifest()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            var project = KickProject.Create(dir, "recent");
            var window = new MainWindow();
            window.Show();
            window.TryOpenProject(project.ManifestPath);

            var first = Assert.IsType<MenuItem>(((IEnumerable<object>)window.RecentMenu.ItemsSource!).First());
            Assert.Equal("_1 " + project.RootDirectory.Replace("_", "__"), first.Header);

            Assert.Equal(project.ManifestPath, MainWindow.ProjectFromDrop([project.EntryPath, project.ManifestPath]));
            Assert.Equal(dir, MainWindow.ProjectFromDrop([dir]));
            Assert.Null(MainWindow.ProjectFromDrop([project.EntryPath, Path.GetTempPath()]));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaFact]
    public void AboutShowsTheVersionAndCommit()
    {
        Assert.Matches(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?( \([0-9a-f]{7}\))?$", AboutWindow.VersionText);
        var about = new AboutWindow();
        about.Show();
        Assert.Equal("About KickStudio", about.Title);
        Assert.NotNull(about.Icon);
        about.Close();
    }

    [AvaloniaFact]
    public void WindowsShowTheAppIcon()
    {
        var window = new MainWindow();
        window.Show();
        Assert.NotNull(window.Icon);
        window.Close();
    }

    [AvaloniaFact]
    public void BreakpointsToggleAndFollowTheirLine()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            KickProject.Create(dir, "demo");
            var window = new MainWindow();
            window.Show();
            window.TryOpenProject(dir);
            Assert.True(window.HasBreakpointGutter);

            window.ToggleBreakpoint(5);
            Assert.Equal([5], window.CurrentBreakpointLines());

            window.Editor.Document.Insert(0, "// new first line\n");
            Assert.Equal([6], window.CurrentBreakpointLines());

            window.ToggleBreakpoint(6);
            Assert.Empty(window.CurrentBreakpointLines());
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaFact]
    public void SpriteSheetOpensInTheSpriteEditorAndSaves()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            KickProject.Create(dir, "demo");
            var window = new MainWindow();
            window.Show();
            window.TryOpenProject(dir);
            var path = Path.Combine(dir, "assets", "hero.sprites.json");
            window.CreateSpriteSheet(path);

            var editor = Assert.IsType<KickStudio.App.Assets.SpriteEditorView>(window.CurrentAssetEditor);
            Assert.False(window.Editor.IsVisible);
            Assert.Contains(ProjectFileRow.ForFile(Path.Combine("assets", "hero.sprites.json")), (IEnumerable<ProjectFileRow>)window.FileList.ItemsSource!);

            editor.PaintForTest(0, 0, 1);
            editor.PaintForTest(1, 0, 1);
            Assert.True(editor.IsDirty);
            editor.Undo();
            Assert.Equal(1, editor.CurrentSprite.GetPixel(0, 0));
            Assert.Equal(0, editor.CurrentSprite.GetPixel(1, 0));
            editor.Edit(s => s.FlipHorizontal());
            editor.Save();

            var saved = KickStudio.Core.Assets.SpriteSheet.Load(path);
            Assert.Equal(1, saved.Sprites[0].GetPixel(23, 0));
            Assert.False(editor.IsDirty);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaFact]
    public void SpriteObjectsPaintAcrossPanelsAndLayers()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            KickProject.Create(dir, "demo");
            var window = new MainWindow();
            window.Show();
            window.TryOpenProject(dir);
            var path = Path.Combine(dir, "assets", "boss.sprites.json");
            window.CreateSpriteSheet(path);
            var editor = Assert.IsType<KickStudio.App.Assets.SpriteEditorView>(window.CurrentAssetEditor);

            editor.SetObjectKind(2, 2, 2); // hires over multicolor, 2x2
            editor.AddObject();
            var obj = Assert.IsType<KickStudio.Core.Assets.SpriteObject>(editor.CurrentObjectForTest);
            Assert.Equal(2, obj.Layers.Count);
            var canvas = editor.ObjectCanvasForTest;

            // Front hires layer: a pixel in the bottom-right panel.
            canvas.PaintPoint(30, 25, 1);
            var front = editor.Sheet.Sprites[obj.Layers[0].Sprites[3]];
            Assert.Equal(1, front.GetPixel(6, 4));

            // Back multicolor layer: the $d026 pen sets a double-wide pixel in the top-left panel.
            editor.SelectLayer(1);
            canvas.PaintPoint(5, 1, 3);
            var back = editor.Sheet.Sprites[obj.Layers[1].Sprites[0]];
            Assert.Equal(3, back.GetPixel(2, 1));

            // Shifting moves the active layer only; flipping mirrors the whole object, panels included.
            editor.Edit(s => s.Shift(-1, 0), o => editor.ShiftLayer(o, 1, -1, 0));
            var sheet = editor.Sheet;
            obj = sheet.Objects[0];
            Assert.Equal(3, sheet.Sprites[obj.Layers[1].Sprites[0]].GetPixel(1, 1));
            Assert.Equal(1, sheet.Sprites[obj.Layers[0].Sprites[3]].GetPixel(6, 4));
            editor.Edit(s => s.FlipHorizontal(), o => editor.MirrorObject(o, horizontal: true));
            Assert.Equal(3, sheet.Sprites[obj.Layers[1].Sprites[1]].GetPixel(10, 1));
            Assert.Equal(1, sheet.Sprites[obj.Layers[0].Sprites[2]].GetPixel(17, 4));
            editor.Undo();
            editor.Undo();
            sheet = editor.Sheet;
            obj = sheet.Objects[0];
            Assert.Equal(3, sheet.Sprites[obj.Layers[1].Sprites[0]].GetPixel(2, 1));

            // Clearing works on the active layer only.
            editor.Edit(s => s.Clear());
            Assert.Equal(0, editor.Sheet.Sprites[obj.Layers[1].Sprites[0]].GetPixel(2, 1));
            Assert.Equal(1, editor.Sheet.Sprites[obj.Layers[0].Sprites[3]].GetPixel(6, 4));
            editor.Undo();

            // A third layer goes behind the others and can be moved forward.
            editor.AddLayer(multicolor: true);
            Assert.Equal(3, editor.Sheet.Objects[0].Layers.Count);
            Assert.Equal(2, editor.ActiveLayer);
            var third = editor.Sheet.Objects[0].Layers[2];
            editor.MoveLayer(-1);
            Assert.Same(third, editor.Sheet.Objects[0].Layers[1]);
            Assert.Equal(1, editor.ActiveLayer);
            editor.MoveLayer(1);

            editor.Save();
            var saved = KickStudio.Core.Assets.SpriteSheet.Load(path);
            var savedObj = Assert.Single(saved.Objects);
            Assert.Equal(3, savedObj.Layers.Count);

            // Opening the file again lists its objects straight away.
            var reopened = new KickStudio.App.Assets.SpriteEditorView(path);
            Assert.Equal(1, reopened.ObjectListCountForTest);
            Assert.Equal(1, saved.Sprites[savedObj.Layers[0].Sprites[3]].GetPixel(6, 4));
            Assert.Equal(3, saved.Sprites[savedObj.Layers[1].Sprites[0]].GetPixel(2, 1));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaFact]
    public void AnAnimationCanHaveObjectsAsItsFrames()
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("kickstudio-app-").FullName, "boss.sprites.json");
        try
        {
            var sheet = new KickStudio.Core.Assets.SpriteSheet { Sprites = { new() } };
            sheet.Save(path);
            var editor = new KickStudio.App.Assets.SpriteEditorView(path);
            editor.SetObjectKind(0, 2, 1);
            editor.AddObject();
            editor.AddObject();
            editor.AddAnimation();
            Assert.Equal([0, 1, 2, 3, 4], editor.Sheet.Animations[0].Frames);
            Assert.Null(editor.AnimatedObjectForTest);

            editor.SetAnimationOfObjects(true);
            Assert.True(editor.Sheet.Animations[0].OfObjects);
            Assert.Equal([0, 1], editor.Sheet.Animations[0].Frames);
            Assert.Same(editor.Sheet.Objects[0], editor.AnimatedObjectForTest);

            // Without an object, the animation has no frame for it.
            editor.DeleteObjectForTest();
            Assert.Equal([0], editor.Sheet.Animations[0].Frames);
            editor.Undo();
            Assert.Equal([0, 1], editor.Sheet.Animations[0].Frames);
            editor.Save();
            Assert.True(KickStudio.Core.Assets.SpriteSheet.Load(path).Animations[0].OfObjects);

            editor.SetAnimationOfObjects(false);
            Assert.Equal([0, 1, 2, 3, 4], editor.Sheet.Animations[0].Frames);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }

    [AvaloniaFact]
    public void AProgramLeftOffTheDiskHasAButtonThatAddsIt()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            var project = KickProject.Create(dir, "demo");
            var window = new MainWindow();
            window.Show();
            window.TryOpenProject(dir);
            window.ApplyDiagnostics(
            [
                new Diagnostic(DiagnosticSeverity.Warning, "another warning", project.EntryPath, 1, 1, 1, 1),
                new Diagnostic(DiagnosticSeverity.Warning, "level1 is not on the disk", project.ManifestPath, 1, 1, 1, 1) { MissingDiskFile = "build/level1.prg" },
            ]);
            window.UpdateLayout();

            var button = Assert.Single(window.ProblemList.GetVisualDescendants().OfType<Button>(), b => b.IsEffectivelyVisible && b.Content is "Add to Disk");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            Assert.Equal(["build/level1.prg"], KickProject.Load(dir).Manifest.Target.DiskFiles);
            Assert.Contains("another warning", window.ProblemsText(all: true));
            Assert.DoesNotContain("level1", window.ProblemsText(all: true));
            Assert.Contains("Build again", window.StatusText.Text);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaFact]
    public void ProjectOptionsSaveOutputMachineAndProfiles()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            var project = KickProject.Create(dir, "demo");
            var options = new ProjectOptionsWindow(project);
            options.Show();
            Assert.False(options.DiskPanelVisible);

            options.SetOutput("Debug", KickStudio.Core.Projects.OutputFormat.D64);
            Assert.True(options.DiskPanelVisible);
            options.SetDisk("my disk", "x", "build/music.prg");
            Assert.False(options.Apply());
            Assert.Contains("two characters", options.Error.Text);
            options.SetDisk("my disk", "01", "build/music.prg");

            options.SetMachine("ntsc", sidIndex: 2, reuKb: 512);
            options.SetProfileFields("DEBUG, CHEATS", "-bytedump", "-warp");
            Assert.Equal("-model c64ntsc -sidenginemodel 257 -reu -reusize 512 -warp", options.ViceLineForTest);
            options.AddProfileForTest("Test");
            options.SetProfileFields("TEST", string.Empty, string.Empty);
            Assert.True(options.Apply());
            options.Close();

            var saved = KickProject.Load(dir).Manifest;
            Assert.Equal(KickStudio.Core.Projects.OutputFormat.D64, saved.Target.Format);
            Assert.Equal(["build/music.prg"], saved.Target.DiskFiles);
            Assert.Equal("ntsc", saved.Target.Machine);
            Assert.Equal("8580", saved.Target.Sid);
            Assert.Equal(512, saved.Target.ReuSizeKb);
            Assert.Equal(["DEBUG", "CHEATS"], saved.Profiles["Debug"].Defines);
            Assert.Equal(["-bytedump"], saved.Profiles["Debug"].KickArguments);
            Assert.Equal(["TEST"], saved.Profiles["Test"].Defines);
            Assert.Equal("Debug", saved.ActiveProfile);
            Assert.EndsWith("demo.d64", project.RunImagePath);

            Assert.Equal(" demo.d64 was not updated.", MainWindow.StaleImageNote(project));
            project.Manifest.GetActiveProfile().Format = KickStudio.Core.Projects.OutputFormat.Prg;
            Assert.Empty(MainWindow.StaleImageNote(project));

            var crt = new ProjectOptionsWindow(project);
            crt.SetOutput("Debug", KickStudio.Core.Projects.OutputFormat.Crt, KickStudio.Core.Projects.CartridgeType.Ultimax);
            Assert.True(crt.CartPanelVisible);
            crt.SetOutputName("bad/name");
            Assert.False(crt.Apply());
            crt.SetOutputName("cart");
            Assert.True(crt.Apply());
            Assert.EndsWith("cart.crt", project.RunImagePath);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaFact]
    public void EachProfileKeepsItsOwnOutputType()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            var project = KickProject.Create(dir, "demo");
            var options = new ProjectOptionsWindow(project);
            options.Show();
            Assert.Equal(["Debug", "Release"], options.OutputRowsForTest);
            Assert.False(options.DiskPanelVisible);

            // Changing one profile's row leaves the others alone.
            options.SetOutput("Release", KickStudio.Core.Projects.OutputFormat.D64);
            Assert.Equal(KickStudio.Core.Projects.OutputFormat.Prg, options.ProfileFormatForTest("Debug"));
            Assert.True(options.DiskPanelVisible);
            Assert.False(options.CartPanelVisible);
            options.SelectProfileForTest("Release");
            options.AddProfileForTest("Cartridge");
            Assert.Equal(["Debug", "Release", "Cartridge"], options.OutputRowsForTest);
            Assert.Equal(KickStudio.Core.Projects.OutputFormat.D64, options.ProfileFormatForTest("Cartridge"));
            options.SetOutput("Cartridge", KickStudio.Core.Projects.OutputFormat.Crt, KickStudio.Core.Projects.CartridgeType.Ocean);
            Assert.True(options.CartPanelVisible);

            options.SetDisk("my disk", "x", string.Empty);
            Assert.False(options.Apply());
            options.SetDisk("my disk", "01", string.Empty);
            Assert.True(options.Apply());
            options.Close();

            // The picker above the file list switches the whole build, and the switch is saved.
            var window = new MainWindow();
            window.Show();
            window.TryOpenProject(dir);
            var picker = window.FindControl<ComboBox>("ProfileBox")!;
            Assert.True(picker.IsVisible);
            Assert.Equal(["Debug (PRG)", "Release (D64)", "Cartridge (CRT)"], picker.Items.Cast<string>());
            Assert.Equal(0, picker.SelectedIndex);
            Assert.EndsWith("demo.prg", KickProject.Load(dir).RunImagePath);
            picker.SelectedIndex = 1;
            Assert.EndsWith("demo.d64", KickProject.Load(dir).RunImagePath);
            Assert.Contains("demo.d64", window.FindControl<TextBlock>("StatusText")!.Text);
            picker.SelectedIndex = 2;
            var loaded = KickProject.Load(dir);
            Assert.EndsWith("demo.crt", loaded.RunImagePath);
            Assert.Equal(KickStudio.Core.Projects.CartridgeType.Ocean, loaded.Manifest.GetCartridgeType());
            Assert.Equal(2, picker.SelectedIndex);
            window.Close();
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaFact]
    public void ProjectOptionsWarnAboutLibraryEntriesThatAreNotFolders()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            var project = KickProject.Create(dir, "demo");
            Directory.CreateDirectory(Path.Combine(dir, "lib"));
            File.WriteAllText(Path.Combine(dir, "music.prg"), string.Empty);
            var options = new ProjectOptionsWindow(project);
            options.Show();
            Assert.Null(options.LibraryWarningForTest);

            options.SetLibraries("lib\nmusic.prg\nmissing");
            Assert.Equal("music.prg is a file, not a folder.\nThe folder missing does not exist.", options.LibraryWarningForTest);
            options.SetLibraries("lib\n");
            Assert.Null(options.LibraryWarningForTest);

            // Only a warning: the entry is saved, and shown again the next time the window opens.
            options.SetLibraries("music.prg");
            Assert.True(options.Apply());
            options.Close();
            var saved = KickProject.Load(dir);
            Assert.Equal(["music.prg"], saved.Manifest.LibraryDirectories);
            Assert.Equal("music.prg is a file, not a folder.", new ProjectOptionsWindow(saved).LibraryWarningForTest);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaFact]
    public void CharsetEditorPreviewsEcmBackgrounds()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            var path = Path.Combine(dir, "x.charset.json");
            var set = new KickStudio.Core.Assets.CharSet { Mode = KickStudio.Core.Assets.CharSetMode.Ecm, BackgroundColor = 0, MultiColor1 = 2, MultiColor2 = 5, Background3 = 6 };
            set.Resize(64);
            set.Save(path);
            var window = new Avalonia.Controls.Window();
            var editor = new KickStudio.App.Assets.CharsetEditorView(path, () => null);
            window.Content = editor;
            window.Show();

            Assert.Equal("Background", editor.ErasePenLabel);
            editor.EcmPreviewBackground = 3;
            Assert.Equal(3, editor.EcmPreviewBackground);
            Assert.Equal(6, editor.Set.ColorOf(0, 0, editor.EcmPreviewBackground));
            Assert.False(editor.IsDirty); // preview only, not a change to the set
            window.Close();
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaFact]
    public void ClickingAPenPaintsWithThatPenStraightAway()
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".sprites.json");
        var editor = new KickStudio.App.Assets.SpriteEditorView(path);
        var window = new Avalonia.Controls.Window { Width = 1400, Height = 900, Content = editor };
        window.Show();
        editor.Edit(s => s.Multicolor = true);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        var pens = editor.GetVisualDescendants().OfType<Avalonia.Controls.RadioButton>().OrderBy(p => (int)p.Tag!).ToList();
        var canvas = editor.GetVisualDescendants().OfType<KickStudio.App.Assets.SpriteCanvas>().First(c => c.Interactive);

        void Click(Avalonia.Visual target)
        {
            var at = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
        }

        // Every change of pen, to the right and to the left: MC 1 to MC 2 used to keep painting with MC 1.
        foreach (var from in Enumerable.Range(0, 4))
        {
            foreach (var to in Enumerable.Range(0, 4).Where(r => r != from))
            {
                Click(pens[from]);
                Click(pens[to]);
                editor.CurrentSprite.Clear();
                Click(canvas);
                var painted = editor.CurrentSprite.Data.Any(b => b != 0)
                    ? Enumerable.Range(0, 12 * 21).Select(i => editor.CurrentSprite.GetPixel(i % 12, i / 12)).Max()
                    : 0;
                Assert.True(KickStudio.App.Assets.SpriteEditorView.PenValue(to, true) == painted, $"pen {from} to {to} painted {painted}");
                Assert.Equal(to, editor.ObjectCanvasForTest.PenRole);
            }
        }

        window.Close();
    }

    [Theory]
    [InlineData(0, false, 0)]
    [InlineData(1, false, 1)]
    [InlineData(1, true, 2)]
    [InlineData(2, true, 1)]
    [InlineData(3, true, 3)]
    public void PenRolesMapToVicPixelValues(int role, bool multicolor, int value) =>
        Assert.Equal(value, KickStudio.App.Assets.SpriteEditorView.PenValue(role, multicolor));

    [Theory]
    [InlineData("hero")]
    [InlineData("hero.json")]
    [InlineData("hero.sprites")]
    [InlineData("hero.sprites.json")]
    [InlineData("hero.sprites.sprites.json")]
    public void SpriteSheetNamesAreNotDoubled(string typed) =>
        Assert.Equal(Path.Combine("assets", "hero.sprites.json"), MainWindow.SpriteSheetPath(Path.Combine("assets", typed)));

    [AvaloniaFact]
    public void CompletionOffersTheNamesAssetsGenerate()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            KickProject.Create(dir, "demo");
            Directory.CreateDirectory(Path.Combine(dir, "assets"));
            var sheet = KickStudio.Core.Assets.SpriteSheet.CreateDefault();
            sheet.Sprites[0].Name = "ship";
            sheet.Save(Path.Combine(dir, "assets", "hero.sprites.json"));
            var window = new MainWindow();
            window.Show();
            window.TryOpenProject(dir);

            var items = TypeAndComplete(window, "\n        lda #shi");
            var pointer = Assert.Single(items, d => d.Text == "HERO_SHIP_POINTER");
            Assert.Contains("From assets/hero.sprites.json", (string)pointer.Description);

            // A sprite added later shows up once the sheet is saved.
            window.Completion?.Close();
            sheet.Sprites.Add(new KickStudio.Core.Assets.Sprite { Name = "rock" });
            sheet.Save(Path.Combine(dir, "assets", "hero.sprites.json"));
            items = TypeAndComplete(window, "\n        lda #HERO_RO");
            Assert.Contains(items, d => d.Text == "HERO_ROCK_POINTER");

            window.Completion?.Close();
            items = TypeAndComplete(window, "\n#import \"m");
            Assert.Contains(items, d => d.Text == "multiplexer.asm");
            window.Close();
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaFact]
    public void KickStudioBasicCompletesWordsAndAssetNames()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            KickProject.Create(dir, "demo", KickStudio.Core.Languages.ProjectLanguage.KickStudioBasic);
            Directory.CreateDirectory(Path.Combine(dir, "assets"));
            var sheet = KickStudio.Core.Assets.SpriteSheet.CreateDefault();
            sheet.Sprites[0].Name = "ship";
            sheet.Save(Path.Combine(dir, "assets", "hero.sprites.json"));
            var window = new MainWindow();
            window.Show();
            window.TryOpenProject(dir);

            Assert.Contains(TypeAndComplete(window, "\nSP"), d => d.Text == "SPRITE" && ((string)d.Description).Contains("SPRITE OFF"));
            window.Completion?.Close();
            Assert.Contains(TypeAndComplete(window, "\nSPRITE 0, SHI"), d => d.Text == "HERO.SHIP");
            window.Completion?.Close();
            Assert.Equal("hero.ship", Assert.Single(TypeAndComplete(window, "\nhero.")).Text);
            window.Completion?.Close();
            Assert.Contains(TypeAndComplete(window, "\nPART A = HE"), d => d.Text == "HERO");
            window.Completion?.Close();

            Assert.Contains(TypeAndComplete(window, "\nSPRITE 0 BE"), d => d.Text == "BEHIND");
            Assert.Contains(TypeAndComplete(window, "\nMOU"), d => d.Text == "MOUSEX");
            Assert.Contains(TypeAndComplete(window, "\nCHARS"), d => d.Text == "CHARSET");
            window.Completion?.Close();
            Assert.Contains(TypeAndComplete(window, "\nPOKE VIC_BO"), d => d.Text == "VIC_BORDER_COLOR" && ((string)d.Description).StartsWith("$d020", StringComparison.Ordinal));
            window.Completion?.Close();
            Assert.Equal("SIN", TypeAndComplete(window, "\nX = SI")[0].Text);
            window.Completion?.Close();

            // The other .ksb files after INCLUDE, by their path from this one.
            var folder = Path.GetDirectoryName(KickProject.Load(dir).EntryPath)!;
            Directory.CreateDirectory(Path.Combine(folder, "lib"));
            File.WriteAllText(Path.Combine(folder, "lib", "enemies.ksb"), string.Empty);
            Assert.Equal("lib/enemies.ksb", Assert.Single(TypeAndComplete(window, "\nINCLUDE \"e")).Text);
            window.Completion?.Close();

            // Nothing inside a text or a comment, and assembly code between ASM and END ASM.
            foreach (var c in "\nPRINT \"SPRITE\" ' SPRITE")
            {
                window.Editor.TextArea.PerformTextInput(c.ToString());
                if (c is not ('P' or 'R' or 'I' or 'N' or 'T') || window.Editor.Document.GetText(window.Editor.Document.GetLineByOffset(window.Editor.CaretOffset)).Contains('"'))
                {
                    Assert.Null(window.Completion);
                }
                else
                {
                    window.Completion?.Close();
                }
            }

            Assert.Contains(TypeAndComplete(window, "\nASM\n  ld"), d => d.Text == "lda");
            window.Completion?.Close();
            window.Close();
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static List<KickStudio.App.Editor.KickAssCompletionData> TypeAndComplete(MainWindow window, string typed)
    {
        window.Editor.Focus();
        window.Editor.CaretOffset = window.Editor.Document.TextLength;
        foreach (var c in typed)
        {
            window.Editor.TextArea.PerformTextInput(c.ToString());
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        }

        Assert.NotNull(window.Completion);
        return window.Completion!.CompletionList.CompletionData.Cast<KickStudio.App.Editor.KickAssCompletionData>().ToList();
    }

    [AvaloniaTheory]
    [InlineData("#")]
    [InlineData("#im")]
    [InlineData(".")]
    [InlineData("lda #")]
    [InlineData("lda #$")]
    public void TypingSymbolsInTheEditorDoesNotCrash(string typed)
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            KickProject.Create(dir, "demo");
            var window = new MainWindow();
            window.Show();
            window.TryOpenProject(dir);
            window.Editor.Focus();
            window.Editor.CaretOffset = window.Editor.Document.TextLength;
            foreach (var c in typed)
            {
                window.Editor.TextArea.PerformTextInput(c.ToString());
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            }

            Assert.EndsWith(typed, window.Editor.Document.Text);
            window.Close();
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaFact]
    public void SpriteAndCharsetEditorsImportPictures()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            KickProject.Create(dir, "demo");
            var window = new MainWindow();
            window.Show();
            window.TryOpenProject(dir);
            window.CreateSpriteSheet(Path.Combine(dir, "assets", "hero.sprites.json"));
            var sprites = Assert.IsType<KickStudio.App.Assets.SpriteEditorView>(window.CurrentAssetEditor);
            var before = sprites.Sheet.Sprites.Count;

            // Two sprites wide, transparent, with a yellow block in each.
            var pixels = new int[48 * 21];
            var yellow = unchecked((int)(0xff000000 | KickStudio.Core.Assets.C64Palette.Rgb[7]));
            for (var y = 4; y < 8; y++)
            {
                for (var x = 2; x < 6; x++)
                {
                    pixels[(y * 48) + x] = yellow;
                    pixels[(y * 48) + 24 + x] = yellow;
                }
            }

            sprites.ImportPixels(pixels, 48, 21, "blocks");
            Assert.Equal(before + 2, sprites.Sheet.Sprites.Count);
            Assert.Equal(7, sprites.Sheet.Sprites[before].Color);
            Assert.Equal(1, sprites.Sheet.Sprites[before + 1].GetPixel(sprites.Sheet.Sprites[before + 1].Multicolor ? 1 : 2, 4));
            sprites.Undo();
            Assert.Equal(before, sprites.Sheet.Sprites.Count);

            var path = Path.Combine(dir, "assets", "font.charset.json");
            new KickStudio.Core.Assets.CharSet { Mode = KickStudio.Core.Assets.CharSetMode.Hires }.Save(path);
            var charset = new KickStudio.App.Assets.CharsetEditorView(path, () => null);
            var host = new Avalonia.Controls.Window { Content = charset };
            host.Show();
            var small = new int[16 * 8];
            for (var y = 0; y < 8; y++)
            {
                Array.Copy(pixels, y * 48, small, y * 16, 16);
            }

            charset.ImportPixels(small, 16, 8, "blocks.png");
            Assert.Equal(7, charset.Set.Colors[0]);
            Assert.Equal(0b0011_1100, charset.Set.GetChar(0)[4]);
            Assert.True(charset.IsDirty);
            host.Close();
            window.Close();
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void LiveCheckReusesOneScratchFilePerSource()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            var project = KickProject.Create(dir, "demo");
            var first = MainWindow.ScratchPathFor(project, project.EntryPath);
            Assert.Equal(first, MainWindow.ScratchPathFor(project, project.EntryPath));
            Assert.StartsWith(project.CheckDirectory, first);
            Assert.EndsWith(".asm", first);
            Assert.NotEqual(first, MainWindow.ScratchPathFor(project, Path.Combine(dir, "src", "other.asm")));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaFact]
    public void TileMapColorsFollowAMulticolorCharset()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            var path = Path.Combine(dir, "x.map.json");
            KickStudio.Core.Assets.TileMap.CreateDefault("font.charset.json").Save(path);
            var set = new KickStudio.Core.Assets.CharSet { Mode = KickStudio.Core.Assets.CharSetMode.Multicolor };
            var window = new Avalonia.Controls.Window();
            var editor = new KickStudio.App.Assets.TileMapEditorView(path, _ => set, () => [], () => null);
            window.Content = editor;
            window.Show();

            Assert.Equal("2 Red (hires)", editor.ColorLabelForTest(2));
            Assert.Equal("10 MC Red", editor.ColorLabelForTest(10));
            window.Close();
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaFact]
    public void TileMapUsesTheProjectCharsetAndPaints()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            KickProject.Create(dir, "demo");
            var window = new MainWindow();
            window.Show();
            window.TryOpenProject(dir);
            window.CreateCharset(Path.Combine(dir, "assets", "font"));
            var charset = Assert.IsType<KickStudio.App.Assets.CharsetEditorView>(window.CurrentAssetEditor);
            charset.Set.Data[8] = 0xff; // char 1, top row solid; unsaved, so the map must use the open editor's copy
            charset.Set.Colors[1] = 2;

            window.CreateTileMap(Path.Combine(dir, "assets", "level1.json"));
            var editor = Assert.IsType<KickStudio.App.Assets.TileMapEditorView>(window.CurrentAssetEditor);
            Assert.EndsWith("level1.map.json", editor.FilePath);
            Assert.Equal("font.charset.json", editor.Map.Charset);
            Assert.Equal("10 Light red", editor.ColorLabelForTest(10));

            editor.SelectTile(3);
            editor.SelectCharForTest(1);
            editor.PaintTileCellForTest(0, 0);
            Assert.Equal(1, editor.Map.Tiles[3].Chars[0]);
            editor.PaintMapForTest(1, 0);
            Assert.Equal(3, editor.Map.GetCell(1, 0));
            var red = unchecked((int)(0xff000000 | KickStudio.Core.Assets.C64Palette.Rgb[2]));
            Assert.Equal(red, editor.MapPixel(16, 0)); // map cell (1, 0) starts at x = 16 with 2x2 tiles

            editor.SetCellColorForTest(7); // switches to per-cell colors, keeping what the cells showed
            Assert.Equal(KickStudio.Core.Assets.TileColorMode.Cell, editor.Map.ColorMode);
            Assert.Equal(2, editor.Map.Tiles[3].Colors[0]);
            editor.PaintTileCellForTest(1, 0);
            Assert.Equal(7, editor.Map.Tiles[3].Colors[1]);

            editor.SelectTile(5);
            editor.PaintMapForTest(0, 5, fill: true);
            Assert.Equal(5, editor.Map.GetCell(19, 11));
            Assert.Equal(3, editor.Map.GetCell(1, 0));
            editor.PickFromMapForTest(1, 0);
            Assert.Equal(3, editor.SelectedTile);
            editor.Undo();
            Assert.Equal(0, editor.Map.GetCell(19, 11));
            editor.Save();

            var saved = KickStudio.Core.Assets.TileMap.Load(editor.FilePath);
            Assert.Equal(3, saved.GetCell(1, 0));
            Assert.Equal(1, saved.Tiles[3].Chars[0]);
            window.Close();
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaFact]
    public void ScreenEditorDrawsTypesAndSaves()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            KickProject.Create(dir, "demo");
            var window = new MainWindow();
            window.Show();
            window.TryOpenProject(dir);
            window.CreateScreen(Path.Combine(dir, "assets", "title.json"));
            var editor = Assert.IsType<KickStudio.App.Assets.ScreenEditorView>(window.CurrentAssetEditor);
            Assert.EndsWith("title.screen.json", editor.FilePath);
            Assert.Equal(320, editor.ImageWidth);

            editor.SelectCharForTest(81);
            editor.SetColor(2);
            editor.PressForTest(0, 0);
            Assert.Equal(81, editor.Screen.GetChar(0, 0));
            Assert.Equal(2, editor.Screen.GetColor(0, 0));

            editor.SetToolForTest(KickStudio.App.Assets.ScreenTool.Box);
            editor.DragForTest(5, 5, 8, 7);
            Assert.Equal(81, editor.Screen.GetChar(8, 7));
            Assert.Equal(32, editor.Screen.GetChar(6, 6));

            editor.SetToolForTest(KickStudio.App.Assets.ScreenTool.Text);
            editor.SetColor(7);
            editor.PressForTest(10, 20);
            editor.TypeText("Hi!");
            Assert.Equal(8, editor.Screen.GetChar(10, 20));
            Assert.Equal(9, editor.Screen.GetChar(11, 20));
            Assert.Equal(33, editor.Screen.GetChar(12, 20));
            Assert.Equal(7, editor.Screen.GetColor(12, 20));

            editor.SetToolForTest(KickStudio.App.Assets.ScreenTool.Select);
            editor.DragForTest(10, 20, 12, 20);
            editor.CopyForTest();
            editor.DragForTest(0, 2, 0, 2);
            editor.PasteForTest();
            Assert.Equal(9, editor.Screen.GetChar(1, 2));

            editor.SetToolForTest(KickStudio.App.Assets.ScreenTool.Draw);
            editor.SetReverseForTest(true);
            editor.SelectCharForTest(1);
            editor.PressForTest(39, 24);
            Assert.Equal(129, editor.Screen.GetChar(39, 24));
            editor.PressForTest(0, 0, right: true);
            Assert.Equal(81, editor.SelectedChar);
            Assert.Equal(2, editor.Color);

            editor.Undo();
            Assert.Equal(32, editor.Screen.GetChar(39, 24));
            editor.Redo();
            Assert.Equal(129, editor.Screen.GetChar(39, 24));
            editor.Save();

            var saved = KickStudio.Core.Assets.PetsciiScreen.Load(editor.FilePath);
            Assert.Equal(81, saved.GetChar(0, 0));
            Assert.Equal(9, saved.GetChar(1, 2));
            window.Close();
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaFact]
    public void ScreenEditorDrawsWithTheScreenBackground()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            var path = Path.Combine(dir, "x.screen.json");
            var screen = KickStudio.Core.Assets.PetsciiScreen.CreateDefault();
            screen.BackgroundColor = 0;
            screen.Save(path);
            var set = new KickStudio.Core.Assets.CharSet { BackgroundColor = 6 };
            set.Data[8] = 0x80; // char 1: top-left pixel set
            var window = new Avalonia.Controls.Window();
            var editor = new KickStudio.App.Assets.ScreenEditorView(path, _ => null, () => [], _ => set);
            window.Content = editor;
            window.Show();

            editor.SelectCharForTest(1);
            editor.SetColor(5);
            editor.PressForTest(0, 0);
            var green = unchecked((int)(0xff000000 | KickStudio.Core.Assets.C64Palette.Rgb[5]));
            var black = unchecked((int)(0xff000000 | KickStudio.Core.Assets.C64Palette.Rgb[0]));
            Assert.Equal(green, editor.Pixel(0, 0));
            Assert.Equal(black, editor.Pixel(1, 0));
            window.Close();
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaFact]
    public void BitmapEditorPaintsConvertsAndSaves()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            KickProject.Create(dir, "demo");
            var window = new MainWindow();
            window.Show();
            window.TryOpenProject(dir);
            window.CreateBitmap(Path.Combine(dir, "assets", "picture"));
            var editor = Assert.IsType<KickStudio.App.Assets.BitmapEditorView>(window.CurrentAssetEditor);
            Assert.EndsWith("picture.bitmap.json", editor.FilePath);
            Assert.Equal(KickStudio.Core.Assets.BitmapMode.Multicolor, editor.Bitmap.Mode);

            editor.SetColor(2);
            editor.PaintForTest(3, 0);
            Assert.Equal(2, editor.Bitmap.GetColor(3, 0));
            var red = unchecked((int)(0xff000000 | KickStudio.Core.Assets.C64Palette.Rgb[2]));
            Assert.Equal(red, editor.Pixel(6, 0)); // multicolor pixels are two screen pixels wide
            Assert.Equal(red, editor.Pixel(7, 0));

            // Three more colors in the same cell: the 4th clashes and replaces the least-used one.
            editor.SetColor(5);
            editor.PaintForTest(0, 0);
            editor.SetColor(7);
            editor.PaintForTest(1, 0);
            editor.SetColor(6);
            editor.PaintForTest(2, 0);
            Assert.Contains("clash", editor.InfoText);

            editor.PickForTest(3, 0);
            Assert.Equal(editor.Bitmap.GetColor(3, 0), editor.Color);

            editor.Tool = KickStudio.App.Assets.BitmapTool.Recolor;
            editor.SetColor(8);
            editor.PaintForTest(2, 0);
            Assert.Equal(8, editor.Bitmap.GetColor(2, 0));

            var pixels = Enumerable.Repeat((int)KickStudio.Core.Assets.C64Palette.Rgb[7], 32 * 20).ToArray();
            editor.SetDitherForTest(KickStudio.Core.Assets.DitherMode.None);
            editor.ImportPixels(pixels, 32, 20, "yellow.png");
            Assert.Equal(7, editor.Bitmap.GetColor(80, 100));
            editor.Undo();
            Assert.Equal(8, editor.Bitmap.GetColor(2, 0));
            editor.Redo();

            editor.SetModeForTest(KickStudio.Core.Assets.BitmapMode.Hires);
            Assert.Equal(KickStudio.Core.Assets.BitmapMode.Hires, editor.Bitmap.Mode);
            Assert.Equal(7, editor.Bitmap.GetColor(160, 100));

            // Lock cell colors: a color the cell doesn't show isn't painted.
            editor.LockColorsForTest = true;
            editor.Tool = KickStudio.App.Assets.BitmapTool.Pen;
            editor.SetColor(2);
            editor.PaintForTest(160, 100);
            Assert.Equal(7, editor.Bitmap.GetColor(160, 100));
            editor.LockColorsForTest = false;
            editor.Save();

            // FLI: every line of a cell can take its own two colors; the bug columns refuse paint.
            editor.SetModeForTest(KickStudio.Core.Assets.BitmapMode.Fli);
            editor.Tool = KickStudio.App.Assets.BitmapTool.Pen;
            for (var y = 0; y < 8; y++)
            {
                editor.SetColor(2 + y);
                editor.PaintForTest(40, y);
            }

            Assert.Equal(9, editor.Bitmap.GetColor(40, 7));
            Assert.Equal(2, editor.Bitmap.GetColor(40, 0));
            Assert.DoesNotContain("clash", editor.InfoText);
            editor.PaintForTest(1, 1);
            Assert.Contains("FLI bug", editor.InfoText);
            editor.Undo();
            editor.Undo();
            editor.Undo();

            var saved = KickStudio.Core.Assets.C64Bitmap.Load(editor.FilePath);
            Assert.Equal(KickStudio.Core.Assets.BitmapMode.Hires, saved.Mode);
            Assert.Equal(7, saved.GetColor(300, 10));
            window.Close();
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaFact]
    public void CharsetOpensInTheCharsetEditorAndSaves()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            KickProject.Create(dir, "demo");
            var window = new MainWindow();
            window.Show();
            window.TryOpenProject(dir);
            var path = Path.Combine(dir, "assets", "font");
            window.CreateCharset(path);

            var editor = Assert.IsType<KickStudio.App.Assets.CharsetEditorView>(window.CurrentAssetEditor);
            Assert.EndsWith("font.charset.json", editor.FilePath);
            editor.SelectChar(1);
            editor.PaintForTest(0, 0, 1);
            editor.PaintForTest(1, 0, 1);
            editor.Undo();
            editor.EditChar(i => editor.Set.FlipHorizontal(i));
            editor.Save();

            var saved = KickStudio.Core.Assets.CharSet.Load(editor.FilePath);
            Assert.Equal(1, saved.GetPixel(1, 7, 0));
            Assert.Equal(0, saved.GetPixel(1, 6, 0));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [AvaloniaFact]
    public void CharsetEditorLoadsTheRomFont()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            var rom = new byte[4096];
            rom[8] = 0x18; // char 1, first row
            rom[2048 + 8] = 0x42;
            File.WriteAllBytes(Path.Combine(dir, "chargen"), rom);
            var window = new Avalonia.Controls.Window();
            var editor = new KickStudio.App.Assets.CharsetEditorView(Path.Combine(dir, "x.charset.json"), () => Path.Combine(dir, "chargen"));
            window.Content = editor;
            window.Show();

            editor.ImportRomForTest(1);
            Assert.Equal(0x42, editor.Set.Data[8]);
            Assert.True(editor.IsDirty);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Theory]
    [InlineData(0, false, 0)]
    [InlineData(1, false, 1)]
    [InlineData(1, true, 3)]
    [InlineData(2, true, 1)]
    [InlineData(3, true, 2)]
    public void CharPenRolesMapToVicPixelValues(int role, bool multicolor, int value) =>
        Assert.Equal(value, KickStudio.App.Assets.CharsetEditorView.PenValue(role, multicolor));

    [AvaloniaFact]
    public void SettingsWindowLoads()
    {
        var window = new SettingsWindow();
        window.Show();
        Assert.Contains("Using Java:", window.DetectedText.Text);
    }

    [AvaloniaFact]
    public void SoundEditorEditsAndPreviewsEffects()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            KickProject.Create(dir, "demo");
            var window = new MainWindow();
            window.Show();
            window.TryOpenProject(dir);
            window.CreateSoundBank(Path.Combine(dir, "assets", "sfx"));
            var editor = Assert.IsType<KickStudio.App.Sound.SoundEditorView>(window.CurrentAssetEditor);
            Assert.EndsWith("sfx.sound.json", editor.FilePath);
            Assert.Equal(3, editor.Bank.Effects.Count);
            Assert.Equal(0, editor.SelectedIndex);

            editor.PlayCurrent();
            var samples = new float[4000];
            editor.Preview.Render(samples);
            Assert.Contains(samples, s => Math.Abs(s) > 0.01f);

            // Hold keeps the effect going past its length, until it is switched off.
            editor.SetHold(true);
            editor.Preview.RenderFrames(400);
            Assert.True(editor.Preview.EffectPlaying);
            editor.SetHold(false);
            editor.Preview.RenderFrames(260);
            Assert.False(editor.Preview.EffectPlaying);

            // Playing it again while held keeps it held; choosing another effect lets it go.
            editor.SetHold(true);
            editor.PlayCurrent();
            editor.Preview.RenderFrames(400);
            Assert.True(editor.Preview.EffectPlaying);
            editor.Select(1);
            Assert.False(editor.IsHolding);
            editor.Preview.RenderFrames(260);
            Assert.False(editor.Preview.EffectPlaying);

            editor.Save();
            Assert.False(editor.IsDirty);
            Assert.Equal(3, KickStudio.Core.Sound.SoundBank.Load(editor.FilePath).Effects.Count);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [AvaloniaFact]
    public void GeneratedSoundsPlayMutateAndGoIntoTheBank()
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("kickstudio-app-").FullName, "sfx.sound.json");
        try
        {
            var editor = new KickStudio.App.Sound.SoundEditorView(path);
            var window = new Window { Content = editor, Width = 1000, Height = 700 };
            window.Show();
            editor.ShowGenerator(true);
            var generator = editor.Generator;
            Assert.True(generator.IsVisible);

            // Each click makes another try and plays it, without touching the bank.
            generator.Generate(KickStudio.Core.Sound.GeneratedSound.Laser);
            generator.Generate(KickStudio.Core.Sound.GeneratedSound.Laser);
            Assert.Equal(["Laser 1", "Laser 2"], generator.Tries.Select(t => t.Label));
            Assert.Contains(editor.TryPreview.RenderFrames(6), s => Math.Abs((int)s) > 300);
            Assert.False(editor.IsDirty);

            // A variation is a new try; the one it came from stays.
            generator.Select(0);
            var original = System.Text.Json.JsonSerializer.Serialize(generator.Tries[0].Effect);
            generator.MutateCurrent();
            Assert.Equal("Laser 3", generator.Current!.Label);
            Assert.Equal(original, System.Text.Json.JsonSerializer.Serialize(generator.Tries[0].Effect));

            // Adding puts a copy after the chosen effect, under a name the bank doesn't have yet.
            generator.Add();
            generator.Add();
            Assert.Equal(["shoot", "laser", "laser2", "explosion", "pickup"], editor.Bank.Effects.Select(e => e.Name));
            Assert.NotSame(generator.Current.Effect, editor.Bank.Effects[1]);
            Assert.True(editor.IsDirty);
            editor.Undo();
            Assert.Equal(4, editor.Bank.Effects.Count);

            // Variations of an effect in the bank leave it alone until they are added.
            editor.Select(0);
            var bank = editor.Bank.ToJson();
            generator.MutateBankEffect();
            Assert.Equal("shoot 1", generator.Current.Label);
            Assert.Equal(bank, editor.Bank.ToJson());
            generator.Add();
            Assert.Equal("shoot2", editor.Bank.Effects[1].Name);

            // Removing a try chooses its neighbor; clearing starts the numbers again. The bank keeps its effects.
            var effects = editor.Bank.Effects.Count;
            generator.Select(1);
            generator.Remove();
            Assert.Equal(["Laser 1", "Laser 3", "shoot 1"], generator.Tries.Select(t => t.Label));
            Assert.Equal("Laser 3", generator.Current.Label);
            generator.Select(2);
            generator.Remove();
            Assert.Equal("Laser 3", generator.Current.Label);
            generator.Clear();
            Assert.Empty(generator.Tries);
            Assert.Null(generator.Current);
            generator.Remove();
            generator.Generate(KickStudio.Core.Sound.GeneratedSound.Laser);
            Assert.Equal("Laser 1", generator.Current!.Label);
            Assert.Equal(effects, editor.Bank.Effects.Count);

            // A full bank says so instead of failing.
            editor.Bank.Effects.AddRange(Enumerable.Range(0, 4).Select(i => new KickStudio.Core.Sound.SoundEffect
            {
                Instrument = new() { Wave = Enumerable.Range(0, i == 3 ? 40 : 64).Select(n => new KickStudio.Core.Sound.WaveStep { Note = n - i }).ToList() },
            }));
            while (editor.InfoText?.StartsWith("The bank is full", StringComparison.Ordinal) != true && editor.Bank.Effects.Count < 60)
            {
                generator.Generate(KickStudio.Core.Sound.GeneratedSound.PowerUp);
                generator.Add();
            }

            Assert.StartsWith("The bank is full", editor.InfoText);
            window.Close();
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, true);
        }
    }

    [AvaloniaFact]
    public void ASecondSongShowsItsNameInTheTuneConstants()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            KickProject.Create(dir, "demo");
            var window = new MainWindow();
            window.Show();
            window.TryOpenProject(dir);
            window.CreateSong(Path.Combine(dir, "assets", "music"));
            Assert.Contains("0: SUBTUNE_MAIN", TuneNames(window));
            window.CreateSong(Path.Combine(dir, "assets", "boss"));
            Assert.Contains("0: SUBTUNE_BOSS_MAIN", TuneNames(window));
            window.Close();
        }
        finally
        {
            Directory.Delete(dir, true);
        }

        static IEnumerable<string> TuneNames(MainWindow window) =>
            Assert.IsType<KickStudio.App.Sound.SongEditorView>(window.CurrentAssetEditor).GetLogicalDescendants().OfType<ComboBox>()
                .SelectMany(c => c.Items.OfType<string>());
    }

    [AvaloniaFact]
    public void TheTrackerGeneratesTunesPatternsAndInstruments()
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("kickstudio-app-").FullName, "music.song.json");
        try
        {
            var editor = new KickStudio.App.Sound.SongEditorView(path);
            var window = new Window { Content = editor, Width = 1500, Height = 800 };
            window.Show();
            editor.ShowGenerator(true);
            Assert.True(editor.Generator.IsVisible);
            var settings = new KickStudio.Core.Sound.TuneSettings(KickStudio.Core.Sound.TuneMood.Dark, Key: 9, Bars: 8);

            // The first tune takes the place of a new song's example, and plays.
            var example = editor.Song.ToJson();
            editor.GenerateTune(settings, add: false);
            Assert.Single(editor.Song.Subtunes);
            Assert.True(editor.Preview.MusicPlaying);
            Assert.StartsWith("Generated: Dark, A ", editor.InfoText);
            var first = editor.Song.ToJson();
            editor.Undo();
            Assert.Equal(example, editor.Song.ToJson());
            editor.Redo();
            Assert.Equal(first, editor.Song.ToJson());

            // Again replaces it; adding keeps it.
            editor.GenerateTune(settings, add: false);
            Assert.Single(editor.Song.Subtunes);
            editor.GenerateTune(settings, add: true);
            Assert.Equal(["main", "dark"], editor.Song.Subtunes.Select(t => t.Name));

            // A new bass while the tune plays: it keeps playing.
            var melody = string.Join(' ', editor.Song.Patterns[editor.Song.Subtunes[1].Orders[0][0].Pattern].Rows.Select(r => r.Note));
            editor.GeneratePart(KickStudio.Core.Sound.TunePart.Bass);
            Assert.True(editor.Preview.MusicPlaying);
            Assert.Equal(melody, string.Join(' ', editor.Song.Patterns[editor.Song.Subtunes[1].Orders[0][0].Pattern].Rows.Select(r => r.Note)));

            // The pattern under the cursor, and nothing else.
            editor.Grid.SetCursor(0, 0);
            var pattern = editor.Grid.Patterns[0];
            var others = editor.Song.Patterns.Where((_, i) => i != pattern).Select(p => string.Join(' ', p.Rows.Select(r => r.Note))).ToList();
            editor.GeneratePattern(KickStudio.Core.Sound.PatternKind.Melody);
            Assert.StartsWith($"New notes in pattern {pattern}", editor.InfoText);
            editor.VaryPattern();
            Assert.StartsWith($"Varied pattern {pattern}", editor.InfoText);
            Assert.Equal(others, editor.Song.Patterns.Where((_, i) => i != pattern).Select(p => string.Join(' ', p.Rows.Select(r => r.Note))));

            // Instruments: one more, then another in the same place, then a variation of it.
            editor.Stop();
            var count = editor.Song.Instruments.Count;
            editor.GenerateInstrument(KickStudio.Core.Sound.GeneratedInstrument.Bell, replace: false);
            Assert.Equal((count + 1, "bell"), (editor.Song.Instruments.Count, editor.Song.Instruments[^1].Name));
            Assert.Equal(count, editor.Grid.Instrument);
            Assert.Contains(editor.Preview.RenderFrames(10), s => Math.Abs((int)s) > 300);
            editor.GenerateInstrument(KickStudio.Core.Sound.GeneratedInstrument.Pad, replace: true);
            Assert.Equal((count + 1, "pad"), (editor.Song.Instruments.Count, editor.Song.Instruments[^1].Name));
            editor.MutateInstrument();
            Assert.Equal("pad", editor.Song.Instruments[^1].Name);
            window.Close();
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, true);
        }
    }

    [AvaloniaFact]
    public void TrackerTypesNotesAndPlays()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            KickProject.Create(dir, "demo");
            var window = new MainWindow();
            window.Show();
            window.TryOpenProject(dir);
            window.CreateSong(Path.Combine(dir, "assets", "music"));
            var editor = Assert.IsType<KickStudio.App.Sound.SongEditorView>(window.CurrentAssetEditor);
            var grid = editor.Grid;
            Assert.Equal([0, 1, 2], grid.Patterns);

            // Z at octave 4 types C-4 with the current instrument and moves down a row.
            grid.SetCursor(0, 1, 0);
            Assert.True(grid.HandleKey(Avalonia.Input.Key.Z, Avalonia.Input.KeyModifiers.None));
            Assert.Equal(48, editor.Song.Patterns[0].Rows[1].Note);
            Assert.Equal(0, editor.Song.Patterns[0].Rows[1].Instrument);
            Assert.Equal(2, grid.CursorRow);
            Assert.True(editor.IsDirty);

            // A command: F (speed) 03 on row 2.
            grid.SetCursor(0, 2, 3);
            grid.HandleKey(Avalonia.Input.Key.F, Avalonia.Input.KeyModifiers.None);
            grid.SetCursor(0, 2, 5);
            grid.HandleKey(Avalonia.Input.Key.D3, Avalonia.Input.KeyModifiers.None);
            Assert.Equal(0xf, editor.Song.Patterns[0].Rows[2].Command);
            Assert.Equal(3, editor.Song.Patterns[0].Rows[2].Param);

            grid.SetCursor(0, 1, 0);
            grid.HandleKey(Avalonia.Input.Key.Delete, Avalonia.Input.KeyModifiers.None);
            Assert.Equal(-1, editor.Song.Patterns[0].Rows[1].Note);
            editor.Undo();
            Assert.Equal(48, editor.Song.Patterns[0].Rows[1].Note);

            editor.PlayFromStart();
            Assert.True(editor.Preview.MusicPlaying);
            var samples = new float[8000];
            editor.Preview.Render(samples);
            Assert.Contains(samples, s => Math.Abs(s) > 0.01f);
            editor.Stop();
            Assert.False(editor.Preview.MusicPlaying);

            editor.Save();
            Assert.Equal(48, KickStudio.Core.Sound.Song.Load(editor.FilePath).Patterns[0].Rows[1].Note);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [AvaloniaFact]
    public void RenamingAnOpenAssetKeepsItOpenAndUpdatesTheCode()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            var project = KickProject.Create(dir, "demo");
            File.WriteAllText(project.EntryPath, "lda #HERO_POINTER\n#import \"assets.asm\"\n");
            var window = new MainWindow();
            window.Show();
            window.TryOpenProject(dir);
            var hero = Path.Combine(dir, "assets", "hero.sprites.json");
            window.CreateSpriteSheet(hero);

            var player = Path.Combine(dir, "assets", "player.sprites.json");
            window.RenameFile(hero, player, updateReferences: true);

            var editor = Assert.IsType<KickStudio.App.Assets.SpriteEditorView>(window.CurrentAssetEditor);
            Assert.Equal(player, editor.FilePath);
            Assert.Equal(ProjectFileRow.ForFile(Path.Combine("assets", "player.sprites.json")), window.FileList.SelectedItem);
            Assert.DoesNotContain(ProjectFileRow.ForFile(Path.Combine("assets", "hero.sprites.json")), (IEnumerable<ProjectFileRow>)window.FileList.ItemsSource!);
            Assert.StartsWith("lda #PLAYER_POINTER", File.ReadAllText(project.EntryPath));

            // The entry was already open, so its editor shows the new text too.
            window.FileList.SelectedItem = ProjectFileRow.ForFile(Path.Combine("src", "main.asm"));
            Assert.StartsWith("lda #PLAYER_POINTER", window.Editor.Document.Text);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [AvaloniaFact]
    public void RenamingTheOpenSourceFileKeepsItsTextAndMovesTheEntry()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            var project = KickProject.Create(dir, "demo");
            var window = new MainWindow();
            window.Show();
            window.TryOpenProject(dir);
            window.Editor.Document.Insert(0, "// edited\n");

            var game = Path.Combine(dir, "src", "game.asm");
            window.RenameFile(project.EntryPath, game, updateReferences: false);

            Assert.Equal(ProjectFileRow.ForFile(Path.Combine("src", "game.asm")), window.FileList.SelectedItem);
            Assert.StartsWith("// edited", File.ReadAllText(game));
            Assert.StartsWith("// edited", window.Editor.Document.Text);
            Assert.Equal("src/game.asm", KickProject.Load(dir).Manifest.Entry);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [AvaloniaFact]
    public void DeletingTheOpenAssetClosesItAndShowsTheEntry()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            KickProject.Create(dir, "demo");
            var window = new MainWindow();
            window.Show();
            window.TryOpenProject(dir);
            var hero = Path.Combine(dir, "assets", "hero.sprites.json");
            window.CreateSpriteSheet(hero);

            Assert.NotNull(window.RenameFileMenu);
            Assert.NotNull(window.DeleteFileMenu);
            Assert.Same(window.FileListMenu, window.FileList.ContextMenu);

            window.DeleteFile(hero, toRecycleBin: false);

            Assert.False(File.Exists(hero));
            Assert.Null(window.CurrentAssetEditor);
            Assert.True(window.Editor.IsVisible);
            Assert.Contains("BasicUpstart2", window.Editor.Document.Text);
            Assert.DoesNotContain(ProjectFileRow.ForFile(Path.Combine("assets", "hero.sprites.json")), (IEnumerable<ProjectFileRow>)window.FileList.ItemsSource!);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [AvaloniaFact]
    public void FolderHeadingsInTheFileListCannotBeSelected()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            KickProject.Create(dir, "demo");
            var window = new MainWindow();
            window.Show();
            window.TryOpenProject(dir);
            window.CreateSpriteSheet(Path.Combine(dir, "assets", "hero.sprites.json"));
            window.UpdateLayout();
            var list = window.FileList;
            var hero = ProjectFileRow.ForFile(Path.Combine("assets", "hero.sprites.json"));
            var main = ProjectFileRow.ForFile(Path.Combine("src", "main.asm"));
            Assert.Equal([new("assets", null), hero, new("src", null), main], (IEnumerable<ProjectFileRow>)list.ItemsSource!);

            void Click(int index, MouseButton button)
            {
                var row = list.ContainerFromIndex(index)!;
                var point = row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height / 2), window)!.Value;
                window.MouseDown(point, button);
                window.MouseUp(point, button);
            }

            Click(2, MouseButton.Left);
            Assert.Equal(hero, list.SelectedItem);
            Click(2, MouseButton.Right);
            Assert.False(window.FileListMenu.IsOpen);

            // The arrow keys step over the heading between the two files.
            Click(1, MouseButton.Left);
            window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
            Assert.Equal(main, list.SelectedItem);
            window.KeyPress(Key.Up, RawInputModifiers.None, PhysicalKey.ArrowUp, null);
            Assert.Equal(hero, list.SelectedItem);
            window.KeyPress(Key.Home, RawInputModifiers.None, PhysicalKey.Home, null);
            Assert.Equal(hero, list.SelectedItem);

            Click(3, MouseButton.Left);
            Assert.Equal(main, list.SelectedItem);
            Click(3, MouseButton.Right);
            Assert.True(window.FileListMenu.IsOpen);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
