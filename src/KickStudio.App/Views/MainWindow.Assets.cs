using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using KickStudio.App.Assets;
using KickStudio.App.Sound;
using KickStudio.Core.Assets;
using KickStudio.Core.Sound;
using KickStudio.Core.Tools;

namespace KickStudio.App.Views;

/// <summary>Asset editors in the main window: they take the code editor's place when an asset file is opened.</summary>
public partial class MainWindow
{
    private readonly Dictionary<string, IAssetEditor> _assetEditors = new(StringComparer.OrdinalIgnoreCase);
    private IAssetEditor? _currentAsset;

    internal IAssetEditor? CurrentAssetEditor => _currentAsset;

    private static bool IsAssetFile(string path) =>
        path.EndsWith(SpriteSheet.Extension, StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(CharSet.Extension, StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(TileMap.Extension, StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(PetsciiScreen.Extension, StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(C64Bitmap.Extension, StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(SoundBank.Extension, StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(Song.Extension, StringComparison.OrdinalIgnoreCase);

    private string? FindCharRom() => CharRom.Find(ViceLocator.Find(_settings.VicePath, KickStudio.Core.Settings.AppSettings.DataDirectory));

    private IAssetEditor CreateEditor(string path)
    {
        if (path.EndsWith(CharSet.Extension, StringComparison.OrdinalIgnoreCase))
        {
            return new CharsetEditorView(path, FindCharRom);
        }

        if (path.EndsWith(TileMap.Extension, StringComparison.OrdinalIgnoreCase))
        {
            return new TileMapEditorView(path, LiveCharset, ProjectCharsets, () => RomFont());
        }

        if (path.EndsWith(PetsciiScreen.Extension, StringComparison.OrdinalIgnoreCase))
        {
            return new ScreenEditorView(path, LiveCharset, ProjectCharsets, RomFont);
        }

        if (path.EndsWith(C64Bitmap.Extension, StringComparison.OrdinalIgnoreCase))
        {
            return new BitmapEditorView(path);
        }

        if (path.EndsWith(SoundBank.Extension, StringComparison.OrdinalIgnoreCase))
        {
            return new SoundEditorView(path);
        }

        if (path.EndsWith(Song.Extension, StringComparison.OrdinalIgnoreCase))
        {
            return new SongEditorView(path, AssembleStandaloneAsync, () => _project is null ? null : AssetPipeline.SongId(_project, path));
        }

        return new SpriteEditorView(path);
    }

    /// <summary>A charset as the user sees it now: the open editor's copy (with unsaved edits), else the file.</summary>
    private CharSet? LiveCharset(string path)
    {
        if (_assetEditors.TryGetValue(path, out var editor) && editor is CharsetEditorView charsetEditor)
        {
            return charsetEditor.Set;
        }

        try
        {
            return File.Exists(path) ? CharSet.Load(path) : null;
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private IEnumerable<string> ProjectCharsets() =>
        _project is null ? [] : AssetPipeline.FindAssets(_project, CharSet.Extension).ToList();

    /// <summary>The C64 ROM font: the upper case half, or the lower case half (the second 2 KB of the 4 KB char ROM).</summary>
    private CharSet? RomFont(bool lowerCase = false)
    {
        if (FindCharRom() is not { } rom)
        {
            return null;
        }

        var bytes = File.ReadAllBytes(rom);
        var offset = lowerCase && bytes.Length >= 4096 ? 2048 : 0;
        if (bytes.Length < offset + 2048)
        {
            return null;
        }

        var set = new CharSet();
        set.ImportBinary(bytes.AsSpan(offset, 2048));
        return set;
    }

    private void OpenAsset(string path)
    {
        if (!_assetEditors.TryGetValue(path, out var editor))
        {
            try
            {
                editor = CreateEditor(path);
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

    private void SaveAsset(IAssetEditor editor)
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

    private async void OnNewCharset(object? sender, RoutedEventArgs e)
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
            Title = "New charset: type a name such as font",
            SuggestedStartLocation = start,
            SuggestedFileName = "font",
            FileTypeChoices = [new FilePickerFileType("Charset") { Patterns = ["*" + CharSet.Extension] }],
        });
        if (file?.TryGetLocalPath() is { } path)
        {
            CreateCharset(path);
        }
    }

    /// <summary>Like <see cref="SpriteSheetPath"/>: "font", "font.json" or "font.charset.json" all become "font.charset.json".</summary>
    internal static string CharsetPath(string path)
    {
        var name = Path.GetFileName(path);
        foreach (var suffix in new[] { CharSet.Extension, ".json", ".charset" })
        {
            while (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && name.Length > suffix.Length)
            {
                name = name[..^suffix.Length];
            }
        }

        return Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, name + CharSet.Extension);
    }

    internal void CreateCharset(string path)
    {
        path = CharsetPath(path);
        if (!File.Exists(path))
        {
            new CharSet().Save(path);
        }

        RefreshFileList();
        OpenFile(path);
        var label = AssetNames.Identifier(Path.GetFileName(path)[..^CharSet.Extension.Length]);
        SetStatus($"Created {Path.GetFileName(path)}. Use {label} and {label.ToUpperInvariant()}_D018 in code; ROM font buttons start you from the C64 font.");
    }

    private async void OnNewTileMap(object? sender, RoutedEventArgs e)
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
            Title = "New tile map: type a name such as level1",
            SuggestedStartLocation = start,
            SuggestedFileName = "level1",
            FileTypeChoices = [new FilePickerFileType("Tile map") { Patterns = ["*" + TileMap.Extension] }],
        });
        if (file?.TryGetLocalPath() is { } path)
        {
            CreateTileMap(path);
        }
    }

    /// <summary>Like <see cref="SpriteSheetPath"/>: "level1", "level1.json" or "level1.map.json" all become "level1.map.json".</summary>
    internal static string TileMapPath(string path)
    {
        var name = Path.GetFileName(path);
        foreach (var suffix in new[] { TileMap.Extension, ".json", ".map" })
        {
            while (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && name.Length > suffix.Length)
            {
                name = name[..^suffix.Length];
            }
        }

        return Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, name + TileMap.Extension);
    }

    /// <summary>Creates a map that uses the project's first charset, if it has one.</summary>
    internal void CreateTileMap(string path)
    {
        path = TileMapPath(path);
        if (!File.Exists(path))
        {
            var charset = ProjectCharsets().FirstOrDefault();
            var relative = charset is null ? null : Path.GetRelativePath(Path.GetDirectoryName(path) ?? string.Empty, charset).Replace('\\', '/');
            TileMap.CreateDefault(relative).Save(path);
        }

        RefreshFileList();
        OpenFile(path);
        var label = AssetNames.Identifier(Path.GetFileName(path)[..^TileMap.Extension.Length]);
        SetStatus($"Created {Path.GetFileName(path)}. Use {label}_tiles, {label}_map and {label.ToUpperInvariant()}_MAP_W in code.");
    }

    private async void OnNewScreen(object? sender, RoutedEventArgs e)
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
            Title = "New PETSCII screen: type a name such as title",
            SuggestedStartLocation = start,
            SuggestedFileName = "title",
            FileTypeChoices = [new FilePickerFileType("PETSCII screen") { Patterns = ["*" + PetsciiScreen.Extension] }],
        });
        if (file?.TryGetLocalPath() is { } path)
        {
            CreateScreen(path);
        }
    }

    /// <summary>Like <see cref="SpriteSheetPath"/>: "title", "title.json" or "title.screen.json" all become "title.screen.json".</summary>
    internal static string ScreenPath(string path)
    {
        var name = Path.GetFileName(path);
        foreach (var suffix in new[] { PetsciiScreen.Extension, ".json", ".screen" })
        {
            while (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && name.Length > suffix.Length)
            {
                name = name[..^suffix.Length];
            }
        }

        return Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, name + PetsciiScreen.Extension);
    }

    /// <summary>Creates a 40x25 screen in the upper case ROM font.</summary>
    internal void CreateScreen(string path)
    {
        path = ScreenPath(path);
        if (!File.Exists(path))
        {
            PetsciiScreen.CreateDefault().Save(path);
        }

        RefreshFileList();
        OpenFile(path);
        var label = AssetNames.Identifier(Path.GetFileName(path)[..^PetsciiScreen.Extension.Length]);
        SetStatus($"Created {Path.GetFileName(path)}. After a build, {label}_show() puts it on screen; {label}_screen and {label}_colors are the data.");
    }

    private async void OnNewBitmap(object? sender, RoutedEventArgs e)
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
            Title = "New bitmap: type a name such as picture",
            SuggestedStartLocation = start,
            SuggestedFileName = "picture",
            FileTypeChoices = [new FilePickerFileType("Bitmap") { Patterns = ["*" + C64Bitmap.Extension] }],
        });
        if (file?.TryGetLocalPath() is { } path)
        {
            CreateBitmap(path);
        }
    }

    /// <summary>Like <see cref="SpriteSheetPath"/>: "picture", "picture.json" or "picture.bitmap.json" all become "picture.bitmap.json".</summary>
    internal static string BitmapPath(string path)
    {
        var name = Path.GetFileName(path);
        foreach (var suffix in new[] { C64Bitmap.Extension, ".json", ".bitmap" })
        {
            while (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && name.Length > suffix.Length)
            {
                name = name[..^suffix.Length];
            }
        }

        return Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, name + C64Bitmap.Extension);
    }

    /// <summary>Creates a multicolour bitmap at $2000.</summary>
    internal void CreateBitmap(string path)
    {
        path = BitmapPath(path);
        if (!File.Exists(path))
        {
            C64Bitmap.CreateDefault().Save(path);
        }

        RefreshFileList();
        OpenFile(path);
        var label = AssetNames.Identifier(Path.GetFileName(path)[..^C64Bitmap.Extension.Length]);
        SetStatus($"Created {Path.GetFileName(path)}. Import picture converts a PNG; after a build, {label}_show() displays it.");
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

    private async void OnNewSoundBank(object? sender, RoutedEventArgs e)
    {
        if (await PickNewAsset("New sound effects: type a name such as sfx", "sfx", "Sound effects", SoundBank.Extension) is { } path)
        {
            CreateSoundBank(path);
        }
    }

    private async void OnNewSong(object? sender, RoutedEventArgs e)
    {
        if (await PickNewAsset("New song: type a name such as music", "music", "Song", Song.Extension) is { } path)
        {
            CreateSong(path);
        }
    }

    private async Task<string?> PickNewAsset(string title, string suggested, string typeName, string extension)
    {
        if (_project is null)
        {
            SetStatus("Open a project first.");
            return null;
        }

        var assets = Path.Combine(_project.RootDirectory, "assets");
        Directory.CreateDirectory(assets);
        var start = await StorageProvider.TryGetFolderFromPathAsync(assets);
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedStartLocation = start,
            SuggestedFileName = suggested,
            FileTypeChoices = [new FilePickerFileType(typeName) { Patterns = ["*" + extension] }],
        });
        return file?.TryGetLocalPath() is { } path ? AssetPath(path, extension) : null;
    }

    /// <summary>"sfx", "sfx.json" or "sfx.sound.json" all become "sfx.sound.json".</summary>
    internal static string AssetPath(string path, string extension)
    {
        var name = Path.GetFileName(path);
        var kind = extension[..^".json".Length];
        foreach (var suffix in new[] { extension, ".json", kind })
        {
            while (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && name.Length > suffix.Length)
            {
                name = name[..^suffix.Length];
            }
        }

        return Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, name + extension);
    }

    internal void CreateSoundBank(string path)
    {
        path = AssetPath(path, SoundBank.Extension);
        if (!File.Exists(path))
        {
            SoundBank.CreateDefault().Save(path);
        }

        RefreshFileList();
        OpenFile(path);
        SetStatus($"Created {Path.GetFileName(path)}. In code: jsr sound_init once, jsr sound_play every frame, and lda #SFX_SHOOT / jsr sfx_play.");
    }

    internal void CreateSong(string path)
    {
        path = AssetPath(path, Song.Extension);
        if (!File.Exists(path))
        {
            Song.CreateDefault().Save(path);
        }

        RefreshFileList();
        OpenFile(path);
        SetStatus(_project is not null && AssetPipeline.SongId(_project, path) is { } id
            ? $"Created {Path.GetFileName(path)}. With several songs, tune numbers have the song's name (SUBTUNE_{id.ToUpperInvariant()}_MAIN) and code picks a song with music_select: press F1 for how."
            : $"Created {Path.GetFileName(path)}. In code: jsr sound_init, lda #SUBTUNE_MAIN / jsr music_start, then jsr sound_play every frame.");
    }

    /// <summary>Assembles a stand-alone source (such as a .sid player) with the configured Kick Assembler.</summary>
    private async Task<(bool Success, string Output)> AssembleStandaloneAsync(string source, string output)
    {
        var runner = await GetRunnerAsync(reportMissing: true);
        if (runner is null)
        {
            return (false, "Error: Kick Assembler or Java was not found. Set their paths in Tools > Settings.");
        }

        return await runner.AssembleAsync(source, output);
    }
}
