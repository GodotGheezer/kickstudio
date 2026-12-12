using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using KickStudio.App.Views;
using KickStudio.Core.Projects;

[assembly: AvaloniaTestApplication(typeof(KickStudio.App.Tests.TestAppBuilder))]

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
            Assert.Contains(Path.Combine("src", "main.asm"), (IEnumerable<string>)window.FileList.ItemsSource!);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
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
            Assert.Contains(Path.Combine("assets", "hero.sprites.json"), (IEnumerable<string>)window.FileList.ItemsSource!);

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
    public void SettingsWindowLoads()
    {
        var window = new SettingsWindow();
        window.Show();
        Assert.Contains("Using Java:", window.DetectedText.Text);
    }
}
