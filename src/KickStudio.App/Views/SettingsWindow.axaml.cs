using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using KickStudio.Core.Editing;
using KickStudio.Core.Settings;
using KickStudio.Core.Tools;

namespace KickStudio.App.Views;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;

    public SettingsWindow()
        : this(new AppSettings())
    {
    }

    public SettingsWindow(AppSettings settings)
    {
        _settings = settings;
        InitializeComponent();
        KickAssPath.Text = settings.KickAssemblerJarPath;
        JavaPath.Text = settings.JavaPath;
        VicePath.Text = settings.VicePath;
        TabSizeBox.Value = TabStops.Clamp(settings.TabSize);
        DownloadViceButton.IsVisible = ViceDownloader.IsSupportedPlatform;
        UpdateDetected();
    }

    private void UpdateDetected()
    {
        var java = JavaLocator.Find(Empty(JavaPath.Text)) ?? "not found";
        var vice = ViceLocator.Find(Empty(VicePath.Text), AppSettings.DataDirectory) ?? "not found";
        var kick = KickAssemblerLocator.Find(Empty(KickAssPath.Text), AppSettings.DataDirectory) ?? "not found";
        DetectedText.Text = $"Using Java: {java}\nUsing VICE: {vice}\nUsing Kick Assembler: {kick}";
    }

    private static string? Empty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private async Task<string?> PickFileAsync(string title, string? pattern)
    {
        var options = new FilePickerOpenOptions { Title = title, AllowMultiple = false };
        if (pattern is not null)
        {
            options.FileTypeFilter = [new FilePickerFileType(pattern) { Patterns = [pattern] }];
        }

        var files = await StorageProvider.OpenFilePickerAsync(options);
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    private async void OnBrowseKickAss(object? sender, RoutedEventArgs e)
    {
        if (await PickFileAsync("Select KickAss.jar", "*.jar") is { } path)
        {
            KickAssPath.Text = path;
            UpdateDetected();
        }
    }

    private async void OnBrowseJava(object? sender, RoutedEventArgs e)
    {
        if (await PickFileAsync("Select the java executable", null) is { } path)
        {
            JavaPath.Text = path;
            UpdateDetected();
        }
    }

    private async void OnBrowseVice(object? sender, RoutedEventArgs e)
    {
        if (await PickFileAsync("Select x64sc", null) is { } path)
        {
            VicePath.Text = path;
            UpdateDetected();
        }
    }

    private async void OnDownloadVice(object? sender, RoutedEventArgs e)
    {
        DownloadViceButton.IsEnabled = false;
        DownloadProgress.IsVisible = true;
        DetectedText.Text = $"Downloading VICE {ViceDownloader.WindowsRelease.Version} from the VICE project on SourceForge...";
        try
        {
            using var http = new HttpClient();
            var progress = new Progress<double>(p => DownloadProgress.Value = p);
            var exe = await new ViceDownloader(http).DownloadAsync(AppSettings.DataDirectory, progress);
            VicePath.Text = exe;
            UpdateDetected();
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            DetectedText.Text = "VICE download failed: " + ex.Message;
        }
        finally
        {
            DownloadViceButton.IsEnabled = true;
            DownloadProgress.IsVisible = false;
        }
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(false);

    private void OnSave(object? sender, RoutedEventArgs e)
    {
        _settings.KickAssemblerJarPath = Empty(KickAssPath.Text);
        _settings.JavaPath = Empty(JavaPath.Text);
        _settings.VicePath = Empty(VicePath.Text);
        _settings.TabSize = TabStops.Clamp((int)(TabSizeBox.Value ?? TabStops.DefaultSize));
        _settings.Save();
        Close(true);
    }
}
