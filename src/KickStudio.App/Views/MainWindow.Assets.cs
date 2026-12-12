using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using KickStudio.App.Assets;
using KickStudio.Core.Assets;

namespace KickStudio.App.Views;

/// <summary>Asset editors in the main window: they take the code editor's place when an asset file is opened.</summary>
public partial class MainWindow
{
    private readonly Dictionary<string, SpriteEditorView> _assetEditors = new(StringComparer.OrdinalIgnoreCase);
    private SpriteEditorView? _currentAsset;

    internal SpriteEditorView? CurrentAssetEditor => _currentAsset;

    private static bool IsAssetFile(string path) => path.EndsWith(SpriteSheet.Extension, StringComparison.OrdinalIgnoreCase);

    private void OpenAsset(string path)
    {
        if (!_assetEditors.TryGetValue(path, out var editor))
        {
            try
            {
                editor = new SpriteEditorView(path);
            }
            catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidDataException or UnauthorizedAccessException)
            {
                SetStatus($"Could not open {Path.GetFileName(path)}: {ex.Message}");
                return;
            }

            editor.DirtyChanged += UpdateEditorTitle;
            _assetEditors[path] = editor;
        }

        _currentAsset = editor;
        AssetHost.Content = editor;
        AssetHost.IsVisible = true;
        Editor.IsVisible = false;
        UpdateEditorTitle();
        if (_project is not null)
        {
            _loadingFileList = true;
            FileList.SelectedItem = Path.GetRelativePath(_project.RootDirectory, path);
            _loadingFileList = false;
        }
    }

    private void ShowCodeEditor()
    {
        _currentAsset = null;
        AssetHost.IsVisible = false;
        Editor.IsVisible = true;
    }

    private void SaveAsset(SpriteEditorView editor)
    {
        try
        {
            editor.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetStatus($"Could not save {Path.GetFileName(editor.FilePath)}: {ex.Message}");
        }

        UpdateEditorTitle();
    }

    private async void OnNewSpriteSheet(object? sender, RoutedEventArgs e)
    {
        if (_project is null)
        {
            SetStatus("Open a project first.");
            return;
        }

        var assets = Path.Combine(_project.RootDirectory, "assets");
        Directory.CreateDirectory(assets);
        var start = await StorageProvider.TryGetFolderFromPathAsync(assets);
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "New sprite sheet: type a name such as hero",
            SuggestedStartLocation = start,
            SuggestedFileName = "hero",
            FileTypeChoices = [new FilePickerFileType("Sprite sheet") { Patterns = ["*" + SpriteSheet.Extension] }],
        });
        if (file?.TryGetLocalPath() is not { } path)
        {
            return;
        }

        CreateSpriteSheet(path);
    }

    /// <summary>
    /// Turns whatever the save dialog returned ("hero", "hero.json", "hero.sprites", "hero.sprites.json")
    /// into "hero.sprites.json", so the name is never doubled up.
    /// </summary>
    internal static string SpriteSheetPath(string path)
    {
        var name = Path.GetFileName(path);
        foreach (var suffix in new[] { SpriteSheet.Extension, ".json", ".sprites" })
        {
            while (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && name.Length > suffix.Length)
            {
                name = name[..^suffix.Length];
            }
        }

        return Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, name + SpriteSheet.Extension);
    }

    internal void CreateSpriteSheet(string path)
    {
        path = SpriteSheetPath(path);

        if (!File.Exists(path))
        {
            SpriteSheet.CreateDefault().Save(path);
        }

        RefreshFileList();
        OpenFile(path);
        var label = AssetNames.Identifier(Path.GetFileName(path)[..^SpriteSheet.Extension.Length]);
        SetStatus($"Created {Path.GetFileName(path)}. After a build, use {label}, {label.ToUpperInvariant()}_POINTER and friends in code (#import \"assets.asm\").");
    }
}
