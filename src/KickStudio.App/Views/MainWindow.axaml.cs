using Avalonia.Input.Platform;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using AvaloniaEdit.TextMate;
using KickStudio.App.Editor;
using KickStudio.Core.Basic;
using KickStudio.Core.Build;
using KickStudio.Core.Language;
using KickStudio.Core.Languages;
using KickStudio.Core.Projects;
using KickStudio.Core.Settings;
using KickStudio.Core.Tools;
using TextMateSharp.Grammars;

namespace KickStudio.App.Views;

public partial class MainWindow : Window
{
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly Dictionary<string, OpenDocument> _documents = new(StringComparer.OrdinalIgnoreCase);
    private readonly DiagnosticRenderer _diagnosticRenderer = new();
    private bool _loadingProfiles;
    private readonly DispatcherTimer _checkTimer = new() { Interval = TimeSpan.FromMilliseconds(800) };
    private readonly SemaphoreSlim _assemblerLock = new(1, 1);
    private IReadOnlyList<Diagnostic> _diagnostics = [];
    private KickProject? _project;
    private OpenDocument? _current;
    private Process? _vice;
    private KickAssemblerServer? _server;
    private string? _serverKey;
    private CompletionWindow? _completion;
    private readonly TabStopSupport _tabStops;

    /// <summary>The open completion list, if any (for tests).</summary>
    internal CompletionWindow? Completion => _completion;
    private readonly AssetSymbolCache _assetSymbols = new();
    private bool _loadingFileList;
    private readonly TextMate.Installation _textMate;
    private string _grammarScope = KickAssGrammar.ScopeName;

    public MainWindow()
    {
        InitializeComponent();

        var registry = new KickAssRegistryOptions(ThemeName.DarkPlus);
        var textMate = Editor.InstallTextMate(registry);
        textMate.SetGrammar(KickAssGrammar.ScopeName);
        _textMate = textMate;
        Editor.TextArea.TextView.BackgroundRenderers.Add(_diagnosticRenderer);
        InitializeDebugger();
        CrashLog.ErrorCaught += message =>
        {
            SetStatus($"Something went wrong and was logged to {CrashLog.LogPath}: {message}");
            OutputBox.Text += $"Internal error (details in {CrashLog.LogPath}): {message}{Environment.NewLine}";
        };
        Editor.TextArea.TextEntered += OnTextEntered;
        FileList.AddHandler(PointerPressedEvent, IgnoreFolderHeading, RoutingStrategies.Tunnel);
        FileList.AddHandler(ContextRequestedEvent, IgnoreFolderHeading, RoutingStrategies.Tunnel);
        _tabStops = new TabStopSupport(Editor, () => _completion is not null) { TabSize = _settings.TabSize };
        Editor.IsEnabled = false;

        _checkTimer.Tick += async (_, _) =>
        {
            _checkTimer.Stop();
            await CheckAsync();
        };

        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.F5), Command = new RelayCommand(() => OnStartDebugging(null, new RoutedEventArgs())) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.F5, KeyModifiers.Control), Command = new RelayCommand(() => OnRun(null, new RoutedEventArgs())) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.F5, KeyModifiers.Shift), Command = new RelayCommand(() => OnStopDebugging(null, new RoutedEventArgs())) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.F6), Command = new RelayCommand(() => OnPause(null, new RoutedEventArgs())) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.F9), Command = new RelayCommand(() => OnToggleBreakpoint(null, new RoutedEventArgs())) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.F10), Command = new RelayCommand(() => OnStepOver(null, new RoutedEventArgs())) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.F11), Command = new RelayCommand(() => OnStepInto(null, new RoutedEventArgs())) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.F11, KeyModifiers.Shift), Command = new RelayCommand(() => OnStepOut(null, new RoutedEventArgs())) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.F7), Command = new RelayCommand(() => OnBuild(null, new RoutedEventArgs())) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.S, KeyModifiers.Control), Command = new RelayCommand(() => SaveCurrent()) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.S, KeyModifiers.Control | KeyModifiers.Shift), Command = new RelayCommand(() => SaveAll()) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.N, KeyModifiers.Control | KeyModifiers.Shift), Command = new RelayCommand(() => OnNewProject(null, new RoutedEventArgs())) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.O, KeyModifiers.Control | KeyModifiers.Shift), Command = new RelayCommand(() => OnOpenProject(null, new RoutedEventArgs())) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.N, KeyModifiers.Control), Command = new RelayCommand(() => OnNewFile(null, new RoutedEventArgs())) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.OemComma, KeyModifiers.Control), Command = new RelayCommand(() => OnSettings(null, new RoutedEventArgs())) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.F1), Command = new RelayCommand(() => OnHelp(null, new RoutedEventArgs())) });

        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
        RefreshRecentMenu();

        Opened += (_, _) =>
        {
            if (_settings.LastProject is { } last && File.Exists(Path.Combine(last, ProjectManifest.FileName)))
            {
                TryOpenProject(last);
            }
        };
        Closing += (_, _) =>
        {
            EndDebuggingOnClose();
            _server?.Dispose();
            SaveAll();
            _settings.Save();
        };
    }

    private sealed class OpenDocument(string path, TextDocument document)
    {
        public string Path { get; set; } = path;

        public TextDocument Document { get; } = document;

        public bool IsDirty { get; set; }

        /// <summary>Breakpoints as anchors, so they follow their line while editing.</summary>
        public List<TextAnchor> Breakpoints { get; } = [];
    }

    // ----- Project and files -----

    private async void OnNewProject(object? sender, RoutedEventArgs e) => await NewProjectAsync(ProjectLanguage.KickAssembler);

    private async void OnNewBasicProject(object? sender, RoutedEventArgs e) => await NewProjectAsync(ProjectLanguage.BasicV2);

    private async void OnNewKsbProject(object? sender, RoutedEventArgs e) => await NewProjectAsync(ProjectLanguage.KickStudioBasic);

    private async Task NewProjectAsync(ProjectLanguage language)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose an empty folder for the new project",
            AllowMultiple = false,
        });
        var path = folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
        if (path is null)
        {
            return;
        }

        try
        {
            KickProject.Create(path, Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)), language);
            TryOpenProject(path);
        }
        catch (IOException ex)
        {
            SetStatus(ex.Message);
        }
    }

    private async void OnOpenProject(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open a KickStudio project (kickstudio.json)",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("KickStudio project") { Patterns = [ProjectManifest.FileName] },
                new FilePickerFileType("All files") { Patterns = ["*"] },
            ],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
        {
            TryOpenProject(path);
        }
    }

    // ----- Recent projects and drag and drop -----

    internal void RefreshRecentMenu()
    {
        var items = new List<object>();
        var number = 1;
        foreach (var dir in _settings.RecentProjects.Where(d => File.Exists(Path.Combine(d, ProjectManifest.FileName))))
        {
            var path = dir;
            var item = new MenuItem { Header = $"_{number} {path.Replace("_", "__")}" };
            item.Click += (_, _) => TryOpenProject(path);
            items.Add(item);
            number++;
        }

        if (items.Count == 0)
        {
            items.Add(new MenuItem { Header = "(none yet)", IsEnabled = false });
        }
        else
        {
            items.Add(new Separator());
            var clear = new MenuItem { Header = "_Clear List" };
            clear.Click += (_, _) =>
            {
                _settings.RecentProjects.Clear();
                _settings.Save();
                RefreshRecentMenu();
            };
            items.Add(clear);
        }

        RecentMenu.ItemsSource = items;
    }

    /// <summary>The project a dropped path opens: a kickstudio.json, or a folder that holds one.</summary>
    internal static string? ProjectFromDrop(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            if (File.Exists(path) && string.Equals(Path.GetFileName(path), ProjectManifest.FileName, StringComparison.OrdinalIgnoreCase))
            {
                return path;
            }

            if (Directory.Exists(path) && File.Exists(Path.Combine(path, ProjectManifest.FileName)))
            {
                return path;
            }
        }

        return null;
    }

    private static IEnumerable<string> DroppedPaths(DragEventArgs e) =>
        e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>() ?? [];

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = ProjectFromDrop(DroppedPaths(e)) is null ? DragDropEffects.None : DragDropEffects.Copy;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        if (ProjectFromDrop(DroppedPaths(e)) is { } path)
        {
            TryOpenProject(path);
        }
        else
        {
            SetStatus($"Drop a project's {ProjectManifest.FileName} (or its folder) here to open it.");
        }
    }

    internal void TryOpenProject(string path)
    {
        try
        {
            SaveAll();
            _project = KickProject.Load(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
        {
            SetStatus($"Could not open project: {ex.Message}");
            return;
        }

        _documents.Clear();
        _assetSymbols.Clear();
        _current = null;
        _diagnostics = [];
        ProblemList.ItemsSource = null;
        _settings.AddRecentProject(_project.RootDirectory);
        _settings.Save();
        RefreshRecentMenu();
        Title = $"{_project.Manifest.Name} - KickStudio";
        ProjectTitle.Text = _project.Manifest.Name;
        RefreshProfileMenu();
        RefreshFileList();
        OpenFile(_project.EntryPath);
        SetStatus(_project.Language.CanDebug
            ? $"Opened {_project.RootDirectory}. F5 builds and debugs in VICE, Ctrl+F5 just runs it."
            : $"Opened {_project.RootDirectory}. F5 builds it and runs it in VICE.");
    }

    private void RefreshFileList()
    {
        if (_project is null)
        {
            return;
        }

        _loadingFileList = true;
        var buildDir = _project.OutputDirectory + Path.DirectorySeparatorChar;
        var files = Directory.EnumerateFiles(_project.RootDirectory, "*", SearchOption.AllDirectories)
            .Where(f => ProjectFiles.IsCode(f) || IsAssetFile(f))
            .Where(f => !f.StartsWith(buildDir, StringComparison.OrdinalIgnoreCase))
            .Select(f => Path.GetRelativePath(_project.RootDirectory, f));
        FileList.ItemsSource = ProjectFileList.Rows(files);
        if ((_currentAsset?.FilePath ?? _current?.Path) is { } open)
        {
            SelectInFileList(open);
        }

        _loadingFileList = false;
    }

    private void OnFileSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (!_loadingFileList && _project is not null && SelectedProjectFile is { } path)
        {
            OpenFile(path);
        }
    }

    private async void OnNewFile(object? sender, RoutedEventArgs e)
    {
        if (_project is null)
        {
            SetStatus("Open a project first.");
            return;
        }

        var start = await StorageProvider.TryGetFolderFromPathAsync(Path.GetDirectoryName(_project.EntryPath)!);
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "New source file",
            SuggestedStartLocation = start,
            SuggestedFileName = "new" + Path.GetExtension(_project.EntryPath),
            DefaultExtension = Path.GetExtension(_project.EntryPath).TrimStart('.'),
        });
        if (file?.TryGetLocalPath() is { } path)
        {
            if (!File.Exists(path))
            {
                await File.WriteAllTextAsync(path, string.Empty);
            }

            RefreshFileList();
            OpenFile(path);
        }
    }

    private void OpenFile(string path)
    {
        path = Path.GetFullPath(path);
        if (IsAssetFile(path))
        {
            OpenAsset(path);
            return;
        }

        ShowCodeEditor();
        if (!_documents.TryGetValue(path, out var doc))
        {
            if (!File.Exists(path))
            {
                SetStatus($"File not found: {path}");
                return;
            }

            var textDocument = new TextDocument(File.ReadAllText(path)) { FileName = path };
            doc = new OpenDocument(path, textDocument);
            textDocument.TextChanged += (_, _) =>
            {
                doc.IsDirty = true;
                UpdateEditorTitle();
                _checkTimer.Stop();
                _checkTimer.Start();
            };
            _documents[path] = doc;
        }

        _current = doc;
        Editor.Document = doc.Document;
        var scope = ProjectLanguage.ForFile(path).GrammarScope;
        if (scope != _grammarScope)
        {
            _grammarScope = scope;
            _textMate.SetGrammar(scope);
        }

        Editor.IsEnabled = true;
        UpdateEditorTitle();
        ShowDiagnosticsForCurrent();
        UpdateDebugMarkers();
        if (_project is not null)
        {
            _loadingFileList = true;
            SelectInFileList(path);
            _loadingFileList = false;
        }
    }

    private void UpdateEditorTitle()
    {
        if (_currentAsset is not null && _project is not null)
        {
            EditorTitle.Text = Path.GetRelativePath(_project.RootDirectory, _currentAsset.FilePath) + (_currentAsset.IsDirty ? " *" : string.Empty);
            return;
        }

        if (_current is null || _project is null)
        {
            EditorTitle.Text = string.Empty;
            return;
        }

        EditorTitle.Text = Path.GetRelativePath(_project.RootDirectory, _current.Path) + (_current.IsDirty ? " *" : string.Empty);
    }

    private void OnSave(object? sender, RoutedEventArgs e) => SaveCurrent();

    private void OnSaveAll(object? sender, RoutedEventArgs e) => SaveAll();

    private void SaveCurrent()
    {
        if (_currentAsset is not null)
        {
            SaveAsset(_currentAsset);
            return;
        }

        if (_current is not null)
        {
            Save(_current);
        }
    }

    private void SaveAll()
    {
        foreach (var doc in _documents.Values.Where(d => d.IsDirty))
        {
            Save(doc);
        }

        foreach (var asset in _assetEditors.Values.Where(a => a.IsDirty))
        {
            SaveAsset(asset);
        }
    }

    private void Save(OpenDocument doc)
    {
        File.WriteAllText(doc.Path, doc.Document.Text);
        doc.IsDirty = false;
        UpdateEditorTitle();
    }

    private void OnExit(object? sender, RoutedEventArgs e) => Close();

    // ----- Profiles and settings -----

    private void RefreshProfileMenu()
    {
        ExportKickMenu.IsVisible = _project?.Language == ProjectLanguage.KickStudioBasic;
        if (_project is null)
        {
            ProfileMenu.ItemsSource = null;
            ProfileBox.IsVisible = false;
            return;
        }

        ProfileMenu.ItemsSource = _project.Manifest.Profiles.Keys.Select(name =>
        {
            var item = new MenuItem
            {
                Header = name,
                ToggleType = MenuItemToggleType.Radio,
                IsChecked = name == _project.Manifest.ActiveProfile,
            };
            item.Click += (_, _) => SwitchProfile(name);
            return item;
        }).ToList();

        var manifest = _project.Manifest;
        var names = manifest.Profiles.Keys.ToList();
        _loadingProfiles = true;
        ProfileBox.ItemsSource = names.Select(name => $"{name} ({manifest.GetOutputFormat(name).ToString().ToUpperInvariant()})").ToList();
        ProfileBox.SelectedIndex = names.IndexOf(manifest.ActiveProfile);
        ProfileBox.IsVisible = names.Count > 0;
        _loadingProfiles = false;
    }

    private void OnProfilePicked(object? sender, SelectionChangedEventArgs e)
    {
        if (!_loadingProfiles && _project is not null && ProfileBox.SelectedIndex >= 0)
        {
            SwitchProfile(_project.Manifest.Profiles.Keys.ElementAt(ProfileBox.SelectedIndex));
        }
    }

    /// <summary>Makes a profile the one builds use, and checks the code again with its defines.</summary>
    internal void SwitchProfile(string name)
    {
        if (_project is null)
        {
            return;
        }

        _project.Manifest.ActiveProfile = name;
        try
        {
            _project.Save();
            SetStatus($"Profile: {name}. Builds make {Path.GetFileName(_project.RunImagePath)}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetStatus($"Profile: {name}, but it could not be saved in the project: {ex.Message}");
        }

        RefreshProfileMenu();
        _checkTimer.Stop();
        _checkTimer.Start();
    }

    /// <summary>A build uses one profile from start to end, so it can't be switched while one runs.</summary>
    private void AllowProfileChanges(bool allow)
    {
        ProfileBox.IsEnabled = allow;
        ProfileMenu.IsEnabled = allow;
        ProjectOptionsMenu.IsEnabled = allow;
    }

    private async void OnProjectOptions(object? sender, RoutedEventArgs e)
    {
        if (_project is null)
        {
            SetStatus("Open a project first.");
            return;
        }

        if (await new ProjectOptionsWindow(_project).ShowDialog<bool?>(this) == true)
        {
            RefreshProfileMenu();
            SetStatus($"Saved project options. Builds use the {_project.Manifest.ActiveProfile} profile and make {Path.GetFileName(_project.RunImagePath)}.");
        }
    }

    // ----- Help -----

    /// <summary>The help page for what is on screen: the open asset editor's page, the debugger, or the contents.</summary>
    internal string ContextHelpPage() => _currentAsset switch
    {
        KickStudio.App.Assets.SpriteEditorView => "sprites.md",
        KickStudio.App.Assets.CharsetEditorView => "charsets.md",
        KickStudio.App.Assets.TileMapEditorView => "tilemaps.md",
        KickStudio.App.Assets.ScreenEditorView => "screens.md",
        KickStudio.App.Assets.BitmapEditorView => "bitmaps.md",
        KickStudio.App.Sound.SoundEditorView => "sound-effects.md",
        KickStudio.App.Sound.SongEditorView => "tracker.md",
        _ when IsDebugging => "debugging.md",
        _ when _project is not null && AssetHost.IsVisible == false && _current is { } open && ProjectLanguage.ForFile(open.Path) == ProjectLanguage.BasicV2 => "basic-v2.md",
        _ when _project is not null && AssetHost.IsVisible == false && _current is { } open && ProjectLanguage.ForFile(open.Path) == ProjectLanguage.KickStudioBasic => "kickstudio-basic.md",
        _ when _project is not null && AssetHost.IsVisible == false && Editor.Document.TextLength > 0 => "code-editor.md",
        _ => "index.md",
    };

    private void OnHelp(object? sender, RoutedEventArgs e) => KickStudio.App.Help.HelpWindow.Open(this, ContextHelpPage());

    private void OnHelpLabels(object? sender, RoutedEventArgs e) => KickStudio.App.Help.HelpWindow.Open(this, "labels.md");

    private void OnHelpShortcuts(object? sender, RoutedEventArgs e) => KickStudio.App.Help.HelpWindow.Open(this, "shortcuts.md");

    private void OnHelpTroubleshooting(object? sender, RoutedEventArgs e) => KickStudio.App.Help.HelpWindow.Open(this, "troubleshooting.md");

    private async void OnAbout(object? sender, RoutedEventArgs e) => await new AboutWindow().ShowDialog(this);

    private async void OnSettings(object? sender, RoutedEventArgs e)
    {
        await new SettingsWindow(_settings).ShowDialog<bool?>(this);
        _tabStops.TabSize = _settings.TabSize;
    }

    // ----- Build, check and run -----

    /// <summary>
    /// Returns a runner for the configured Java and KickAss.jar, starting the warm build server on first use.
    /// Falls back to one JVM per build if the server cannot start.
    /// </summary>
    private async Task<KickAssemblerRunner?> GetRunnerAsync(bool reportMissing)
    {
        var java = JavaLocator.Find(_settings.JavaPath);
        var jar = KickAssemblerLocator.Find(_settings.KickAssemblerJarPath, AppSettings.DataDirectory);
        if (java is null || jar is null)
        {
            if (reportMissing)
            {
                SetStatus(java is null
                    ? "Java was not found. Install Java 8 or newer, or set its path in Tools > Settings."
                    : "KickAss.jar was not found. Set its path in Tools > Settings.");
            }

            return null;
        }

        var options = await Task.Run(() => JavaOptions.ForShortRuns(JavaOptions.GetMajorVersion(java), jar, Path.Combine(AppSettings.DataDirectory, "cds")));
        var key = java + "|" + jar;
        if (_server is null || !_server.IsAlive || _serverKey != key)
        {
            _server?.Dispose();
            _server = await KickAssemblerServer.TryStartAsync(java, jar, options, AppSettings.DataDirectory);
            _serverKey = key;
        }

        return new KickAssemblerRunner(java, jar, options, _server);
    }

    /// <summary>What builds the project's language: Kick Assembler, or KickStudio itself for BASIC V2.</summary>
    private async Task<IProjectBuilder?> GetBuilderAsync(KickProject project, bool reportMissing) =>
        !project.Language.UsesKickAssembler ? new BasicBuilder()
        : await GetRunnerAsync(reportMissing) is { } assembler ? project.Language.CreateBuilder(assembler)
        : null;

    private async void OnExportKick(object? sender, RoutedEventArgs e)
    {
        if (_project is null)
        {
            return;
        }

        SaveAll();
        var entry = _project.EntryPath;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export as Kick Assembler",
            SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(Path.GetDirectoryName(entry)!),
            SuggestedFileName = Path.GetFileNameWithoutExtension(entry) + ".asm",
            DefaultExtension = "asm",
        });
        if (file?.TryGetLocalPath() is { } path)
        {
            ExportKick(path);
        }
    }

    /// <summary>Saves the converted program as Kick Assembler source to go on with.</summary>
    internal void ExportKick(string path)
    {
        if (_project is null)
        {
            return;
        }

        try
        {
            var result = KsbConverter.Convert(_project, forExport: true);
            if (result.Output is not { } output)
            {
                ApplyDiagnostics(result.Diagnostics);
                SetStatus("Not exported. The program has mistakes to put right first.");
                return;
            }

            File.WriteAllText(path, output.Text);
            RefreshFileList();
            SetStatus($"Exported {Path.GetFileName(path)}. To build it instead of the BASIC, make it the entry source file in Build > Project Options.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            SetStatus($"Could not export: {ex.Message}");
        }
    }

    private async void OnBuild(object? sender, RoutedEventArgs e) => await BuildAsync();

    private async void OnRun(object? sender, RoutedEventArgs e) => await RunAsync();

    private async Task RunAsync()
    {
        if (await BuildAsync() is not { Success: true } || _project is null)
        {
            return;
        }

        if (await FindViceAsync() is not { } vice)
        {
            return;
        }

        await CloseViceAsync();
        try
        {
            _vice = ViceLauncher.Start(vice, _project.RunImagePath, _project.ViceSymbolsPath, _settings.ViceMonitorPort,
                _project.Manifest.ViceRunArguments());
            SetStatus($"Running {Path.GetFileName(_project.RunImagePath)} in VICE.");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            SetStatus($"Could not start VICE: {ex.Message}");
        }
    }

    /// <summary>Ends debugging and closes the VICE that KickStudio started, if it is still open.</summary>
    private async Task CloseViceAsync()
    {
        await StopDebuggingAsync();
        if (_vice is { } vice)
        {
            await ViceLauncher.CloseAsync(vice);
        }
    }

    private async Task<string?> FindViceAsync()
    {
        var vice = ViceLocator.Find(_settings.VicePath, AppSettings.DataDirectory);
        if (vice is null)
        {
            SetStatus("VICE was not found. Open Tools > Settings to download it or point to x64sc.");
            await new SettingsWindow(_settings).ShowDialog<bool?>(this);
            vice = ViceLocator.Find(_settings.VicePath, AppSettings.DataDirectory);
        }

        return vice;
    }

    private async Task<BuildResult?> BuildAsync()
    {
        if (_project is null)
        {
            SetStatus("Open a project first.");
            return null;
        }

        if (await GetBuilderAsync(_project, reportMissing: true) is not { } runner)
        {
            return null;
        }

        SaveAll();
        _checkTimer.Stop();
        OutputBox.Text = string.Empty;
        SetStatus("Building...");
        if (!await _assemblerLock.WaitAsync(TimeSpan.FromSeconds(30)))
        {
            SetStatus("Kick Assembler is still busy with a previous run. Try the build again in a moment.");
            return null;
        }

        AllowProfileChanges(false);
        try
        {
            // An open VICE can hold the disk or cartridge image, which would leave the old one in place.
            await CloseViceAsync();
            SetStatus("Building...");
            var result = await runner.BuildAsync(_project, BuildMode.Full,
                onOutputLine: line => Dispatcher.UIThread.Post(() => OutputBox.Text += line + Environment.NewLine));
            if (result.Success)
            {
                // Kick Assembler's own output only ever names the .prg.
                var made = $"{_project.Manifest.ActiveProfile} profile made {_project.RunImagePath}";
                Dispatcher.UIThread.Post(() => OutputBox.Text += made + Environment.NewLine);
            }

            ApplyDiagnostics(result.Diagnostics);
            ShowMemoryMap(result.MemoryBlocks, result.MemoryCheck);
            SetStatus(result.Success
                ? $"Built {Path.GetFileName(_project.RunImagePath)} with the {_project.Manifest.ActiveProfile} profile in {result.Duration.TotalSeconds:0.0} s ({result.WarningCount} warnings)."
                : $"Build failed: {result.ErrorCount} errors, {result.WarningCount} warnings.{StaleImageNote(_project)}");
            BottomTabs.SelectedIndex = result.Success && !result.Diagnostics.Any(d => d.MissingDiskFile is not null) ? 1 : 0;
            return result;
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            SetStatus($"Build could not run: {ex.Message}");
            return null;
        }
        finally
        {
            _assemblerLock.Release();
            AllowProfileChanges(true);
        }
    }

    /// <summary>After a failed build: says that the disk or cartridge image is still the old one, because new .prg files may sit beside it.</summary>
    internal static string StaleImageNote(KickProject project) => project.Manifest.GetOutputFormat() == OutputFormat.Prg
        ? string.Empty
        : $" {Path.GetFileName(project.RunImagePath)} was not updated.";

    /// <summary>
    /// One scratch copy per open file, overwritten on every check and never deleted while the IDE runs.
    /// On Windows, Kick Assembler in the warm JVM can still hold a file open after an error, which blocks a delete
    /// but not an overwrite, so reusing the same file avoids "file in use" errors.
    /// </summary>
    internal static string ScratchPathFor(KickProject project, string sourcePath)
    {
        var dir = Path.Combine(project.CheckDirectory, "unsaved");
        Directory.CreateDirectory(dir);
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(sourcePath).ToUpperInvariant())))[..16];
        return Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(sourcePath)}-{hash}{Path.GetExtension(sourcePath)}");
    }

    /// <summary>Parse-only pass on the current buffers, used for live squiggles while typing.</summary>
    private async Task CheckAsync()
    {
        if (_project is null || !await _assemblerLock.WaitAsync(0))
        {
            return;
        }

        if (await GetBuilderAsync(_project, reportMissing: false) is not { } runner)
        {
            _assemblerLock.Release();
            return;
        }

        try
        {
            var replacements = new Dictionary<string, string>();
            foreach (var doc in _documents.Values.Where(d => d.IsDirty))
            {
                var scratch = ScratchPathFor(_project, doc.Path);
                await File.WriteAllTextAsync(scratch, doc.Document.Text);
                replacements[doc.Path] = scratch;
            }

            var result = await runner.BuildAsync(_project, BuildMode.Check, replacements);

            // A check makes no disk, so what the last build left off it still holds.
            ApplyDiagnostics([.. result.Diagnostics, .. _diagnostics.Where(d => d.MissingDiskFile is not null)]);
        }
        catch (Exception ex)
        {
            // Live checking is best effort; a full build reports problems properly.
            CrashLog.Write("Live check", ex);
        }
        finally
        {
            _assemblerLock.Release();
        }
    }

    internal void ShowMemoryMap(IReadOnlyList<MemoryBlock> blocks, MemoryCheck check)
    {
        MemoryBarView.Show(blocks, check.Overlapping);
        MemoryList.ItemsSource = blocks.Where(b => !b.IsEmpty)
            .Select(b => $"{b.Range}  {b.Size,6} bytes  {b.Segment}: {b.Name}{(b.IsVirtual ? " (virtual)" : string.Empty)}")
            .Concat(check.Warnings.Select(w => $"Warning: {w.Block.Name} {w.Message}"))
            .Concat(check.OverlapSummary is { } summary ? [summary] : [])
            .ToList();
    }

    private void OnAddDiskFile(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: Diagnostic { MissingDiskFile: not null } diagnostic })
        {
            AddDiskFile(diagnostic);
        }
    }

    /// <summary>Puts a program the last build left off the disk in the project's disk files list.</summary>
    private void AddDiskFile(Diagnostic diagnostic)
    {
        if (_project is null || diagnostic.MissingDiskFile is not { } file)
        {
            return;
        }

        var diskFiles = _project.Manifest.Target.DiskFiles;
        diskFiles.Add(file);
        try
        {
            _project.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            diskFiles.RemoveAt(diskFiles.Count - 1);
            SetStatus($"Could not add {file} to the disk files: {ex.Message}");
            return;
        }

        ApplyDiagnostics(_diagnostics.Where(d => d != diagnostic).ToList());
        SetStatus($"Added {file} to the disk files. Build again to write it to the disk.");
    }

    internal void ApplyDiagnostics(IReadOnlyList<Diagnostic> diagnostics)
    {
        _diagnostics = diagnostics;
        ProblemList.ItemsSource = diagnostics;
        ShowDiagnosticsForCurrent();
    }

    private void ShowDiagnosticsForCurrent()
    {
        if (_current is null)
        {
            return;
        }

        _diagnosticRenderer.SetDiagnostics(_current.Document,
            _diagnostics.Where(d => string.Equals(d.FilePath, _current.Path, StringComparison.OrdinalIgnoreCase)));
        Editor.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
    }

    /// <summary>The selected problems (or all of them) as text, one per line, for the clipboard.</summary>
    internal string ProblemsText(bool all)
    {
        var items = all || ProblemList.SelectedItems is not { Count: > 0 }
            ? _diagnostics.ToList()
            : ProblemList.SelectedItems.OfType<Diagnostic>().ToList();
        return string.Join(Environment.NewLine, items.Select(d => d.ToString()));
    }

    private async Task CopyProblemsAsync(bool all)
    {
        var text = ProblemsText(all);
        if (text.Length > 0 && Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
            SetStatus("Problems copied to the clipboard.");
        }
    }

    private async void OnCopyProblems(object? sender, RoutedEventArgs e) => await CopyProblemsAsync(all: false);

    private async void OnCopyAllProblems(object? sender, RoutedEventArgs e) => await CopyProblemsAsync(all: true);

    private async void OnProblemKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.C && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            e.Handled = true;
            await CopyProblemsAsync(all: false);
        }
    }

    private void OnProblemActivated(object? sender, TappedEventArgs e)
    {
        if (ProblemList.SelectedItem is not Diagnostic { FilePath: { } path } diagnostic || diagnostic.IsInsideAssembler)
        {
            return;
        }

        OpenFile(path);
        if (diagnostic.Line >= 1 && diagnostic.Line <= Editor.Document.LineCount)
        {
            var line = Editor.Document.GetLineByNumber(diagnostic.Line);
            Editor.CaretOffset = line.Offset + Math.Clamp(diagnostic.Column - 1, 0, line.Length);
            Editor.ScrollToLine(diagnostic.Line);
            Editor.Focus();
        }
    }

    // ----- Completion -----

    private void OnTextEntered(object? sender, TextInputEventArgs e)
    {
        var language = _current is null ? ProjectLanguage.KickAssembler : ProjectLanguage.ForFile(_current.Path);
        if (_completion is not null || string.IsNullOrEmpty(e.Text) || language == ProjectLanguage.BasicV2)
        {
            return;
        }

        var c = e.Text[0];
        if (!char.IsLetter(c) && c != '.' && c != '#')
        {
            return;
        }

        var caret = Editor.CaretOffset;
        var start = caret;
        var text = Editor.Document;
        while (start > 0 && (char.IsLetterOrDigit(text.GetCharAt(start - 1)) || text.GetCharAt(start - 1) is '_' or '.' or '#'))
        {
            start--;
        }

        var line = text.GetLineByOffset(start);
        var isBasic = language == ProjectLanguage.KickStudioBasic && !KsbCompletion.IsInAsmBlock(text, caret);
        var including = isBasic && _project is not null && KsbCompletion.IsIncludeLine(text.GetText(line.Offset, start - line.Offset));
        if (isBasic && !including && KsbCompletion.IsInTextOrComment(text.GetText(line.Offset, start - line.Offset)))
        {
            return;
        }

        if (start < caret && text.GetCharAt(start) == '#' && text.GetText(line.Offset, start - line.Offset).Trim().Length > 0)
        {
            // "lda #SFX_SHOOT": an immediate value, not a preprocessor directive.
            start++;
        }

        var prefix = text.GetText(start, caret - start);
        if (prefix.Length == 0)
        {
            return;
        }

        var importing = ImportLine().IsMatch(text.GetText(line.Offset, start - line.Offset));
        if (prefix.Length < 2 && c != '.' && c != '#' && !importing && !including)
        {
            return;
        }

        var items = (including ? KsbCompletion.ForIncludes(prefix, _project!, _current!.Path)
            : isBasic ? KsbCompletion.For(prefix, _project is null ? [] : RefreshAssetSymbols().BasicNames.Where(n => !n.IsPartOnly || KsbCompletion.IsPartLine(text.GetText(line.Offset, start - line.Offset))).Select(n => (n.Name, n.Description)))
            : _project is null
            ? KickAssCompletionData.For(prefix)
            : importing
                ? KickAssCompletionData.ForIncludes(prefix, RefreshAssetSymbols().Includes)
                : KickAssCompletionData.For(prefix, RefreshAssetSymbols().Symbols)).ToList();
        if (items.Count == 0)
        {
            return;
        }

        _completion = new CompletionWindow(Editor.TextArea) { StartOffset = start };
        foreach (var item in items)
        {
            _completion.CompletionList.CompletionData.Add(item);
        }

        _completion.Closed += (_, _) => _completion = null;
        _completion.Show();
    }

    /// <summary>The names the project's assets generate, worked out again when an asset file changed.</summary>
    private AssetSymbolCache RefreshAssetSymbols()
    {
        if (_project is not null)
        {
            _assetSymbols.Refresh(_project);
        }

        return _assetSymbols;
    }

    /// <summary>Text before the caret on a line that imports a file: #import "</summary>
    [System.Text.RegularExpressions.GeneratedRegex(@"^\s*(?:#import(?:if\s+\S+)?|\.import\s+source)\s+""$")]
    private static partial System.Text.RegularExpressions.Regex ImportLine();

    private void SetStatus(string text) => StatusText.Text = text;
}

/// <summary>Minimal ICommand for key bindings.</summary>
internal sealed class RelayCommand(Action action) : System.Windows.Input.ICommand
{
    public event EventHandler? CanExecuteChanged
    {
        add { }
        remove { }
    }

    public bool CanExecute(object? parameter) => true;

    public void Execute(object? parameter) => action();
}
