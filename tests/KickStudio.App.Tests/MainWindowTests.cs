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
    public void SettingsWindowLoads()
    {
        var window = new SettingsWindow();
        window.Show();
        Assert.Contains("Using Java:", window.DetectedText.Text);
    }
}
