using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using KickStudio.App.Assets;
using KickStudio.App.Audio;
using KickStudio.App.Views;
using KickStudio.Core.Assets;
using KickStudio.Core.Sound;

namespace KickStudio.App.Sound;

/// <summary>
/// The tracker for one <c>.song.json</c>: order lists per voice, a three-voice pattern editor played from the computer
/// keyboard, instruments, and subtunes, all heard live through the SID emulator.
/// </summary>
public sealed class SongEditorView : UserControl, IAssetEditor
{
    private const int UndoLimit = 100;

    private readonly PatternGrid _grid = new();
    private readonly ScrollViewer _gridScroll;
    private readonly ListBox[] _orders = [new(), new(), new()];
    private readonly NumericUpDown _ordPattern = SoundUi.Number(0, Song.MaxPatterns - 1, 80), _ordTranspose = SoundUi.Number(-32, 31, 80);
    private readonly ComboBox _subtune = new() { Width = 140 };
    private readonly TextBox _subtuneName = new() { Width = 110 };
    private readonly NumericUpDown _speed = SoundUi.Number(1, 255, 80);
    private readonly ComboBox _timing = new() { ItemsSource = new[] { "Auto", "PAL", "NTSC" }, Width = 90 };
    private readonly NumericUpDown _octave = SoundUi.Number(0, 7, 70), _step = SoundUi.Number(0, 16, 70), _rows = SoundUi.Number(1, Pattern.MaxRows, 80);
    private readonly CheckBox _follow = new() { Content = "Follow", IsChecked = true };
    private readonly CheckBox _keepTempo = new() { Content = "PAL tempo on NTSC", IsChecked = true };
    private readonly ListBox _instruments = new() { Height = 150 };
    private readonly InstrumentPanel _instrument = new();
    private readonly MusicGeneratorPanel _generator = new() { IsVisible = false };
    private readonly Avalonia.Controls.Primitives.ToggleButton _generate = new() { Content = "Generate", Margin = new Thickness(10, 2, 6, 2) };
    private readonly Random _random = new();
    private readonly TextBlock _info = new() { Opacity = 0.75, Margin = new Thickness(8, 4), TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private readonly List<string> _undo = [];
    private readonly List<string> _redo = [];
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private readonly DispatcherTimer _tryNote = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private Song _song;
    private SoundPreview _preview;
    private int _orderVoice;
    private int _pendingSelect = -1;
    private bool _updating;

    private readonly Func<string, string, Task<(bool Success, string Output)>>? _assemble;
    private readonly Func<string?>? _songId;
    private readonly TextBox _address = new() { Width = 80, PlaceholderText = "any" };
    private readonly TextBox _title = new() { Width = 140, PlaceholderText = "title" };
    private readonly TextBox _author = new() { Width = 120, PlaceholderText = "author" };

    /// <param name="assemble">Assembles a source file to a .prg with Kick Assembler (source, output), for .sid export.</param>
    /// <param name="songId">The song's name in labels when the project has several songs, else null.</param>
    public SongEditorView(string path, Func<string, string, Task<(bool Success, string Output)>>? assemble = null, Func<string?>? songId = null)
    {
        FilePath = path;
        _assemble = assemble;
        _songId = songId;
        _song = File.Exists(path) ? Song.Load(path) : Song.CreateDefault();
        _preview = new SoundPreview(Compile(), ntsc: _song.Timing == VideoTiming.Ntsc);
        _gridScroll = new ScrollViewer { Content = _grid, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
        _octave.Value = 4;
        _step.Value = 1;
        Content = BuildLayout();
        Wire();
        _grid.Song = _song;
        LoadAll();
        _timer.Tick += (_, _) => FollowPlayback();
    }

    public string FilePath { get; }

    public bool IsDirty { get; private set; }

    public Song Song => _song;

    public SoundPreview Preview => _preview;

    internal PatternGrid Grid => _grid;

    public event Action? DirtyChanged;

    public void Save()
    {
        _song.Save(FilePath);
        SetDirty(false);
    }

    private int SubtuneIndex => Math.Clamp(_subtune.SelectedIndex, 0, _song.Subtunes.Count - 1);

    private Subtune CurrentSubtune => _song.Subtunes[SubtuneIndex];

    /// <summary>The song plus one jam effect per instrument, so notes typed in the grid sound with that instrument.</summary>
    private SoundTables Compile()
    {
        var jam = new SoundBank { Effects = _song.Instruments.Select(i => new SoundEffect { Name = i.Name, Instrument = i.Clone() }).ToList() };
        jam.Normalize();
        return SoundTables.Compile(_song, [jam]);
    }

    private Control BuildLayout()
    {
        var bar1 = new WrapPanel { Margin = new Thickness(8, 6, 8, 0) };
        bar1.Children.Add(SoundUi.Button("Play", "Play the tune from the start (F5 in the grid)", PlayFromStart));
        bar1.Children.Add(SoundUi.Button("Play here", "Play from the selected order step (F6)", PlayFromHere));
        bar1.Children.Add(SoundUi.Button("Stop", "Stop (Esc or F8)", Stop));
        bar1.Children.Add(_follow);
        ToolTip.SetTip(_generate, "Make a tune from a mood, key, tempo and length, to finish by hand");
        bar1.Children.Add(_generate);
        bar1.Children.Add(new Separator { Width = 12 });
        bar1.Children.Add(SoundUi.Labelled("Tune", _subtune, "A song holds several tunes (title, in-game, game over) that share instruments and patterns: lda #SUBTUNE_NAME / jsr music_start."));
        bar1.Children.Add(SoundUi.Labelled("Name", _subtuneName));
        bar1.Children.Add(SoundUi.Button("New tune", "Add a tune", AddSubtune));
        bar1.Children.Add(SoundUi.Button("Delete tune", "Remove this tune", DeleteSubtune));
        bar1.Children.Add(SoundUi.Labelled("Speed", _speed, "Frames per row. 6 at 50 Hz is 125 BPM with 4 rows per beat. The F command changes it."));
        bar1.Children.Add(SoundUi.Labelled("Timing", _timing, "Which note table the player uses. Auto checks PAL or NTSC in sound_init."));
        ToolTip.SetTip(_keepTempo, "NTSC machines run 60 frames a second. On, the player skips every sixth frame there, so music and effects keep the speed you hear here. Off, they play 20% faster on NTSC.");
        bar1.Children.Add(_keepTempo);
        var bar2 = new WrapPanel { Margin = new Thickness(8, 0, 8, 0) };
        bar2.Children.Add(SoundUi.Labelled("Octave", _octave, "The octave of the Z-M keys; Q-U is one higher. Page keys in the grid: / and * change it too."));
        bar2.Children.Add(SoundUi.Labelled("Step", _step, "Rows the cursor moves after typing."));
        bar2.Children.Add(SoundUi.Labelled("Pattern rows", _rows, "Length of the pattern under the cursor."));
        bar2.Children.Add(SoundUi.Button("Undo", "Ctrl+Z", Undo));
        bar2.Children.Add(SoundUi.Button("Redo", "Ctrl+Y", Redo));
        bar2.Children.Add(SoundUi.Button("Export WAV...", "Render the tune (one pass, up to 5 minutes) to a .wav file", ExportWav));
        bar2.Children.Add(new Separator { Width = 12 });
        bar2.Children.Add(SoundUi.Labelled("Address", _address, "Where the player and song go in memory, such as $1000. Empty puts them where assets.asm is imported. In a project with several songs, where this song's data goes: the address its .prg loads to."));
        bar2.Children.Add(_title);
        bar2.Children.Add(_author);
        bar2.Children.Add(SoundUi.Button("Export .sid...", "Save every tune as a PSID .sid file for SID players (needs Kick Assembler)", ExportSid));

        // Order lists.
        var orderLists = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), Height = 260 };
        for (var v = 0; v < 3; v++)
        {
            var voice = v;
            var panel = new DockPanel { Margin = new Thickness(0, 0, 4, 0) };
            var title = new TextBlock { Text = $"Voice {v + 1}", FontWeight = Avalonia.Media.FontWeight.SemiBold };
            DockPanel.SetDock(title, Dock.Top);
            panel.Children.Add(title);
            panel.Children.Add(_orders[v]);
            _orders[v].FontFamily = new Avalonia.Media.FontFamily("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace");
            _orders[v].SelectionChanged += (_, _) =>
            {
                if (_updating)
                {
                    return;
                }

                _orderVoice = voice;
                ShowOrderEntry();
            };
            _orders[v].GotFocus += (_, _) =>
            {
                _orderVoice = voice;
                ShowOrderEntry();
            };
            Avalonia.Controls.Grid.SetColumn(panel, v);
            orderLists.Children.Add(panel);
        }

        var orderTools = new WrapPanel
        {
            Children =
            {
                SoundUi.Labelled("Pattern", _ordPattern, "The pattern this order step plays."),
                SoundUi.Labelled("Transpose", _ordTranspose, "Semitones added to every note of the pattern at this step."),
                SoundUi.Button("Add", "Add an order step after the selected one", () => OrderEdit(InsertOrder)),
                SoundUi.Button("Delete", "Remove the selected order step", () => OrderEdit(DeleteOrder)),
                SoundUi.Button("Loop here", "When the voice reaches the end, it jumps back to this step", () => OrderEdit(o => CurrentSubtune.Loop[_orderVoice] = Math.Max(0, SelectedOrder()))),
                SoundUi.Button("No loop", "The voice stops at the end", () => OrderEdit(o => CurrentSubtune.Loop[_orderVoice] = -1)),
                SoundUi.Button("New pattern", "Point the selected step at a new, empty pattern", () => NewPattern(copy: false)),
                SoundUi.Button("Copy pattern", "Point the selected step at a copy of its pattern, to change it without changing the other steps", () => NewPattern(copy: true)),
            },
        };

        var left = new StackPanel
        {
            Margin = new Thickness(8),
            Width = 360,
            Children = { SoundUi.Heading("Order lists"), orderLists, orderTools },
        };

        var instrumentTools = new WrapPanel
        {
            Children =
            {
                SoundUi.Button("New", "Add an instrument", () => InstrumentEdit(() => { _song.Instruments.Add(Instrument.Preset("Lead")); return _song.Instruments.Count - 1; })),
                SoundUi.Button("Duplicate", "Copy the instrument", () => InstrumentEdit(() =>
                {
                    var i = SelectedInstrument();
                    if (i < 0) { return -1; }
                    var copy = _song.Instruments[i].Clone();
                    copy.Name += "_copy";
                    _song.Instruments.Add(copy);
                    return _song.Instruments.Count - 1;
                })),
                SoundUi.Button("Delete", "Remove the instrument; notes that used it keep the voice's previous instrument", DeleteInstrument),
            },
        };
        var right = new ScrollViewer
        {
            Width = 600,
            Content = new StackPanel
            {
                Margin = new Thickness(8),
                Children = { SoundUi.Heading("Instruments (click one to type notes with it)"), _instruments, instrumentTools, _instrument },
            },
        };

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        body.Children.Add(new ScrollViewer { Content = left });   // on a small screen it would cover the message line
        Avalonia.Controls.Grid.SetColumn(_gridScroll, 1);
        body.Children.Add(_gridScroll);
        Avalonia.Controls.Grid.SetColumn(right, 2);
        body.Children.Add(right);

        var root = new DockPanel();
        DockPanel.SetDock(bar1, Dock.Top);
        DockPanel.SetDock(bar2, Dock.Top);
        DockPanel.SetDock(_generator, Dock.Top);
        DockPanel.SetDock(_info, Dock.Bottom);
        root.Children.Add(bar1);
        root.Children.Add(bar2);
        root.Children.Add(_generator);
        root.Children.Add(_info);
        root.Children.Add(body);
        return root;
    }

    private void Wire()
    {
        _generate.IsCheckedChanged += (_, _) => _generator.IsVisible = _generate.IsChecked == true;
        _generator.TuneRequested += GenerateTune;
        _generator.PartRequested += GeneratePart;
        _generator.PatternRequested += GeneratePattern;
        _generator.VaryRequested += VaryPattern;
        _generator.InstrumentRequested += GenerateInstrument;
        _generator.MutateRequested += MutateInstrument;
        _tryNote.Tick += (_, _) =>
        {
            _tryNote.Stop();
            _preview.Release(0);
        };
        _grid.EditRow = (voice, row, change) =>
        {
            var pattern = _grid.PatternOf(voice);
            if (pattern is null || row < 0 || row >= pattern.Rows.Count)
            {
                return;
            }

            PushUndo();
            change(pattern.Rows[row]);
            AfterChange();
        };
        _grid.InsertDelete = (voice, row, insert) =>
        {
            var pattern = _grid.PatternOf(voice);
            if (pattern is null)
            {
                return;
            }

            PushUndo();
            if (insert)
            {
                pattern.Rows.Insert(Math.Clamp(row, 0, pattern.Rows.Count), new PatternRow());
                pattern.Rows.RemoveAt(pattern.Rows.Count - 1);
            }
            else if (row >= 0 && row < pattern.Rows.Count)
            {
                pattern.Rows.RemoveAt(row);
                pattern.Rows.Add(new PatternRow());
            }

            AfterChange();
        };
        _grid.Jam = (voice, note) =>
        {
            AudioOutput.Shared.Source = _preview;
            _preview.Jam(_grid.Instrument, note, voice);
        };
        _grid.Release = voice => _preview.Release(voice);
        _grid.CursorMoved += () =>
        {
            _updating = true;
            _rows.Value = _grid.PatternOf(_grid.CursorVoice)?.Rows.Count ?? 1;
            _updating = false;
            ShowInfo();
        };
        _subtune.SelectionChanged += (_, _) =>
        {
            if (!_updating)
            {
                LoadSubtune();
            }
        };
        _subtuneName.LostFocus += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(_subtuneName.Text) && _subtuneName.Text.Trim() != CurrentSubtune.Name)
            {
                PushUndo();
                CurrentSubtune.Name = _subtuneName.Text.Trim();
                AfterChange();
                FillSubtunes(SubtuneIndex);
            }
        };
        _address.LostFocus += (_, _) => TextEdit(_address, () => _song.Address, v => _song.Address = v);
        _title.LostFocus += (_, _) => TextEdit(_title, () => _song.Title, v => _song.Title = v);
        _author.LostFocus += (_, _) => TextEdit(_author, () => _song.Author, v => _song.Author = v);
        _speed.ValueChanged += (_, _) => SongEdit(() => CurrentSubtune.Speed = SoundUi.Value(_speed));
        _timing.SelectionChanged += (_, _) => SongEdit(() =>
        {
            _song.Timing = (VideoTiming)Math.Max(0, _timing.SelectedIndex);
            _preview = new SoundPreview(Compile(), ntsc: _song.Timing == VideoTiming.Ntsc);
            AudioOutput.Shared.Source = _preview;
        });
        _keepTempo.IsCheckedChanged += (_, _) => SongEdit(() =>
        {
            _song.KeepPalTempo = _keepTempo.IsChecked == true;
            _preview = new SoundPreview(Compile(), ntsc: _song.Timing == VideoTiming.Ntsc);
            AudioOutput.Shared.Source = _preview;
        });
        _octave.ValueChanged += (_, _) => _grid.Octave = SoundUi.Value(_octave);
        _step.ValueChanged += (_, _) => _grid.Step = SoundUi.Value(_step);
        _rows.ValueChanged += (_, _) =>
        {
            if (_updating || _grid.PatternOf(_grid.CursorVoice) is not { } pattern)
            {
                return;
            }

            var count = SoundUi.Value(_rows);
            if (count == pattern.Rows.Count)
            {
                return;
            }

            PushUndo();
            while (pattern.Rows.Count < count) { pattern.Rows.Add(new PatternRow()); }
            while (pattern.Rows.Count > count) { pattern.Rows.RemoveAt(pattern.Rows.Count - 1); }
            AfterChange();
        };
        _ordPattern.ValueChanged += (_, _) => OrderEdit(o =>
        {
            var i = SelectedOrder();
            if (i >= 0)
            {
                var p = Math.Min(SoundUi.Value(_ordPattern), _song.Patterns.Count - 1);
                CurrentSubtune.Orders[_orderVoice][i].Pattern = p;
                _grid.Patterns[_orderVoice] = p;
            }
        });
        _ordTranspose.ValueChanged += (_, _) => OrderEdit(o =>
        {
            var i = SelectedOrder();
            if (i >= 0)
            {
                CurrentSubtune.Orders[_orderVoice][i].Transpose = SoundUi.Value(_ordTranspose);
            }
        });
        _instruments.SelectionChanged += (_, _) =>
        {
            if (_updating)
            {
                return;
            }

            var i = SelectedInstrument();
            _grid.Instrument = Math.Max(0, i);
            _instrument.Load(i >= 0 ? _song.Instruments[i] : null);
            ShowInfo();
        };
        _instrument.Changing += PushUndo;
        _instrument.Changed += () =>
        {
            AfterChange();
            FillInstruments(SelectedInstrument());
        };
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Z, KeyModifiers.Control), Command = new RelayCommand(Undo) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Y, KeyModifiers.Control), Command = new RelayCommand(Redo) });
        _grid.KeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Key.F5: PlayFromStart(); e.Handled = true; break;
                case Key.F6: PlayFromHere(); e.Handled = true; break;
                case Key.F8:
                case Key.Escape: Stop(); e.Handled = true; break;
                case Key.Space:
                    if (_preview.MusicPlaying) { Stop(); } else { PlayFromHere(); }
                    e.Handled = true;
                    break;
                case Key.Divide: _octave.Value = Math.Max(0, SoundUi.Value(_octave) - 1); e.Handled = true; break;
                case Key.Multiply: _octave.Value = Math.Min(7, SoundUi.Value(_octave) + 1); e.Handled = true; break;
            }
        };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        AudioOutput.Shared.Source = _preview;
        _timer.Start();
        ShowInfo();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _timer.Stop();
        _preview.StopMusic();
        if (ReferenceEquals(AudioOutput.Shared.Source, _preview))
        {
            AudioOutput.Shared.Source = null;
        }
    }

    internal void PlayFromStart()
    {
        AudioOutput.Shared.Source = _preview;
        _preview.StartMusic(SubtuneIndex);
    }

    internal void PlayFromHere()
    {
        AudioOutput.Shared.Source = _preview;
        var entry = _orderVoice == 0 ? Math.Max(0, SelectedOrder()) : Math.Max(0, _orders[0].SelectedIndex);
        _preview.StartMusicAt(SubtuneIndex, entry);
    }

    internal void Stop()
    {
        _preview.StopMusic();
        for (var v = 0; v < 3; v++)
        {
            _grid.PlayRows[v] = -1;
        }

        _grid.InvalidateVisual();
    }

    private void FollowPlayback()
    {
        if (_preview.Subtune != SubtuneIndex)
        {
            if (_grid.PlayRows.Any(r => r >= 0))
            {
                Array.Fill(_grid.PlayRows, -1);
                _grid.InvalidateVisual();
            }

            return;
        }

        var changed = false;
        for (var v = 0; v < 3; v++)
        {
            var (pattern, row) = _preview.Position(v);
            if (_follow.IsChecked == true && pattern >= 0 && _grid.Patterns[v] != pattern)
            {
                _grid.Patterns[v] = pattern;
                changed = true;
            }

            var shown = pattern == _grid.Patterns[v] ? row : -1;
            if (_grid.PlayRows[v] != shown)
            {
                _grid.PlayRows[v] = shown;
                changed = true;
            }

            var entry = _preview.OrderEntry(v);
            if (_follow.IsChecked == true && entry >= 0 && entry < _orders[v].ItemCount && _orders[v].SelectedIndex != entry)
            {
                _updating = true;
                _orders[v].SelectedIndex = entry;
                _updating = false;
            }
        }

        if (changed)
        {
            if (_follow.IsChecked == true && _grid.PlayRows[_grid.CursorVoice] >= 0 && !_grid.IsFocused)
            {
                _grid.SetCursor(_grid.CursorVoice, _grid.PlayRows[_grid.CursorVoice]);
            }

            _grid.Refresh();
        }
    }

    private void LoadAll()
    {
        FillSubtunes(0);
        FillInstruments(0);
        _instrument.Load(_song.Instruments.Count > 0 ? _song.Instruments[0] : null);
        _updating = true;
        _timing.SelectedIndex = (int)_song.Timing;
        _keepTempo.IsChecked = _song.KeepPalTempo;
        _address.Text = _song.Address;
        _title.Text = _song.Title;
        _author.Text = _song.Author;
        _updating = false;
    }

    private void TextEdit(TextBox box, Func<string?> get, Action<string?> set)
    {
        var value = string.IsNullOrWhiteSpace(box.Text) ? null : box.Text.Trim();
        if (_updating || value == get())
        {
            return;
        }

        if (box == _address && value is not null && !AssetNames.TryParseAddress(value, out _))
        {
            _info.Text = "The address must look like $1000, 1000 or #4096. Leave it empty to place the song where it is imported.";
            box.Text = get();
            return;
        }

        PushUndo();
        set(value);
        AfterChange();
    }

    private async void ExportSid()
    {
        if (TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        if (_assemble is null)
        {
            _info.Text = "Exporting a .sid needs Kick Assembler: set its path in Tools > Settings.";
            return;
        }

        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export the song as a .sid file",
            SuggestedFileName = Path.GetFileName(FilePath)[..^Song.Extension.Length] + ".sid",
            FileTypeChoices = [new FilePickerFileType("PSID file") { Patterns = ["*.sid"] }],
        });
        if (file?.TryGetLocalPath() is not { } path)
        {
            return;
        }

        try
        {
            var dir = Path.Combine(Path.GetTempPath(), "kickstudio-sid");
            Directory.CreateDirectory(dir);
            var source = Path.Combine(dir, "song_sid.asm");
            var prg = Path.Combine(dir, "song_sid.prg");
            File.Delete(prg);
            await File.WriteAllTextAsync(source, SoundExporter.ToSidSource(SoundTables.Compile(_song, []), Path.GetFileName(FilePath)));
            _info.Text = "Assembling the .sid...";
            var (ok, output) = await _assemble(source, prg);
            if (!ok)
            {
                _info.Text = "Kick Assembler could not build the .sid: " + Core.Build.KickAssemblerRunner.KickErrorMessage(output, 1);
                return;
            }

            var title = _song.Title ?? Path.GetFileName(FilePath)[..^Song.Extension.Length];
            var sid = SidFile.FromPrg(await File.ReadAllBytesAsync(prg), _song.Subtunes.Count, _song.Timing, title, _song.Author, _song.Released ?? DateTime.Now.Year.ToString(CultureInfo.InvariantCulture));
            await File.WriteAllBytesAsync(path, sid);
            _info.Text = $"Saved {Path.GetFileName(path)}: {_song.Subtunes.Count} tune(s), init $1000, play $1003.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or FileNotFoundException)
        {
            _info.Text = "Could not export the .sid: " + ex.Message;
        }
    }

    private void FillSubtunes(int select)
    {
        _updating = true;
        var ids = AssetNames.UniqueIdentifiers(_song.Subtunes.Select(s => s.Name));
        var prefix = _songId?.Invoke() is { } song ? $"SUBTUNE_{song.ToUpperInvariant()}_" : "SUBTUNE_";
        _subtune.ItemsSource = ids.Select((id, i) => $"{i}: {prefix}{id.ToUpperInvariant()}").ToList();
        _subtune.SelectedIndex = Math.Clamp(select, 0, _song.Subtunes.Count - 1);
        _updating = false;
        LoadSubtune();
    }

    private void LoadSubtune()
    {
        _updating = true;
        _subtuneName.Text = CurrentSubtune.Name;
        _speed.Value = CurrentSubtune.Speed;
        _updating = false;
        _generator.SetTune(CurrentSubtune);
        FillOrders();
        for (var v = 0; v < 3; v++)
        {
            var orders = CurrentSubtune.Orders[v];
            _grid.Patterns[v] = orders.Count > 0 ? orders[Math.Clamp(_orders[v].SelectedIndex, 0, orders.Count - 1)].Pattern : -1;
        }

        _grid.Refresh();
        ShowInfo();
    }

    private void FillOrders()
    {
        _updating = true;
        for (var v = 0; v < 3; v++)
        {
            var orders = CurrentSubtune.Orders[v];
            var loop = CurrentSubtune.Loop[v];
            var keep = v == _orderVoice && _pendingSelect >= 0 ? _pendingSelect : _orders[v].SelectedIndex;
            var items = orders.Select((o, i) =>
                $"{(i == loop ? ">" : " ")}{i:D2} {o.Pattern:D2}{(o.Transpose != 0 ? (o.Transpose > 0 ? " +" : " ") + o.Transpose.ToString(CultureInfo.InvariantCulture) : "")}").ToList();
            items.Add(loop < 0 ? "  end" : "  loop");
            _orders[v].ItemsSource = items;
            _orders[v].SelectedIndex = orders.Count == 0 ? -1 : Math.Clamp(keep < 0 ? 0 : keep, 0, orders.Count - 1);
        }

        _pendingSelect = -1;
        _updating = false;
        ShowOrderEntry();
    }

    private int SelectedOrder()
    {
        var i = _orders[_orderVoice].SelectedIndex;
        return i >= 0 && i < CurrentSubtune.Orders[_orderVoice].Count ? i : -1;
    }

    private void ShowOrderEntry()
    {
        var i = SelectedOrder();
        _updating = true;
        _ordPattern.IsEnabled = _ordTranspose.IsEnabled = i >= 0;
        _ordPattern.Maximum = Math.Max(0, _song.Patterns.Count - 1);
        if (i >= 0)
        {
            var entry = CurrentSubtune.Orders[_orderVoice][i];
            _ordPattern.Value = entry.Pattern;
            _ordTranspose.Value = entry.Transpose;
            _grid.Patterns[_orderVoice] = entry.Pattern;
            _grid.Refresh();
        }

        _updating = false;
        ShowInfo();
    }

    private void FillInstruments(int select)
    {
        _updating = true;
        _instruments.ItemsSource = _song.Instruments.Select((ins, i) => $"{i:X2} {ins.Name}").ToList();
        _instruments.SelectedIndex = _song.Instruments.Count == 0 ? -1 : Math.Clamp(select, 0, _song.Instruments.Count - 1);
        _updating = false;
        _grid.Instrument = Math.Max(0, _instruments.SelectedIndex);
    }

    private int SelectedInstrument()
    {
        var i = _instruments.SelectedIndex;
        return i >= 0 && i < _song.Instruments.Count ? i : -1;
    }

    private void ShowInfo()
    {
        var audio = AudioOutput.Shared;
        var ins = SelectedInstrument();
        _info.Text = $"Type notes with Z-M (octave {SoundUi.Value(_octave)}) and Q-U; 1 or A = note off; Delete clears; hex digits fill instrument and command (1/2 slide, 3 slide to note, A/B envelope, C volume, F speed). "
            + $"Space plays from here, Esc stops. Typing uses instrument {(ins >= 0 ? ins.ToString("X2", CultureInfo.InvariantCulture) : "--")}. "
            + $"{_song.Patterns.Count} patterns." + (audio.Available ? "" : " " + audio.Error);
    }

    private void SongEdit(Action change)
    {
        if (_updating)
        {
            return;
        }

        PushUndo();
        change();
        AfterChange();
    }

    private void OrderEdit(Action<List<OrderEntry>> change)
    {
        if (_updating)
        {
            return;
        }

        PushUndo();
        change(CurrentSubtune.Orders[_orderVoice]);
        _song.Normalize();
        AfterChange();
        FillOrders();
    }

    private void InsertOrder(List<OrderEntry> orders)
    {
        var i = SelectedOrder();
        var entry = i >= 0 ? orders[i].Clone() : new OrderEntry { Pattern = Math.Max(0, _grid.Patterns[_orderVoice]) };
        orders.Insert(i + 1, entry);
        _pendingSelect = i + 1;
        if (CurrentSubtune.Loop[_orderVoice] > i && i >= 0)
        {
            CurrentSubtune.Loop[_orderVoice]++;
        }
    }

    private void DeleteOrder(List<OrderEntry> orders)
    {
        var i = SelectedOrder();
        if (i < 0)
        {
            return;
        }

        orders.RemoveAt(i);
        var loop = CurrentSubtune.Loop[_orderVoice];
        if (loop > i)
        {
            CurrentSubtune.Loop[_orderVoice] = loop - 1;
        }
    }

    private void NewPattern(bool copy)
    {
        if (_song.Patterns.Count >= Song.MaxPatterns)
        {
            _info.Text = $"A song has at most {Song.MaxPatterns} patterns.";
            return;
        }

        PushUndo();
        var orders = CurrentSubtune.Orders[_orderVoice];
        var i = SelectedOrder();
        var source = i >= 0 ? _song.Patterns[orders[i].Pattern] : null;
        var pattern = copy && source is not null ? source.Clone() : Pattern.Create(source?.Rows.Count ?? 32);
        _song.Patterns.Add(pattern);
        var number = _song.Patterns.Count - 1;
        if (i >= 0)
        {
            orders[i].Pattern = number;
        }
        else
        {
            orders.Add(new OrderEntry { Pattern = number });
        }

        _grid.Patterns[_orderVoice] = number;
        AfterChange();
        FillOrders();
    }

    internal void ShowGenerator(bool on) => _generate.IsChecked = on;

    internal MusicGeneratorPanel Generator => _generator;

    internal string? InfoText => _info.Text;

    /// <summary>Makes a tune and plays it. It takes the place of a generated tune, or of a new song's example, unless asked to add.</summary>
    internal void GenerateTune(TuneSettings settings, bool add)
    {
        var replace = !add && (CurrentSubtune.Recipe is not null || IsExample());
        if (Generate(song => MusicGenerator.NewTune(song, replace ? SubtuneIndex : -1, settings, _random), 0))
        {
            // Choose the melody's instrument, so the instrument and pattern buttons work on this tune.
            FillInstruments(_song.Patterns[CurrentSubtune.Orders[0][0].Pattern].Rows.Select(r => r.Instrument).FirstOrDefault(i => i >= 0));
            _instrument.Load(_song.Instruments[SelectedInstrument()]);
            ShowRecipe();
            Stop();
            PlayFromStart();
        }
    }

    /// <summary>Makes one part of the tune again. Music that is playing carries on from where it is.</summary>
    internal void GeneratePart(TunePart part)
    {
        if (CurrentSubtune.Recipe is null)
        {
            return;
        }

        var made = Generate(song =>
        {
            MusicGenerator.NewPart(song, SubtuneIndex, part, _random);
            return SubtuneIndex;
        }, 0);
        if (made)
        {
            ShowRecipe();
            if (_preview.Subtune != SubtuneIndex)
            {
                PlayFromStart();
            }
        }
    }

    /// <summary>Writes new notes in the pattern under the cursor.</summary>
    internal void GeneratePattern(PatternKind kind)
    {
        if (Place() is not { } place)
        {
            return;
        }

        var made = Generate(song =>
        {
            MusicGenerator.FillPattern(song, place, kind, _generator.Settings.Mood, _generator.Settings.Key, SelectedInstrument(), _random);
            return SubtuneIndex;
        }, SelectedInstrument());
        AfterPattern(made, place, "New notes in");
    }

    internal void VaryPattern()
    {
        if (Place() is not { } place)
        {
            return;
        }

        var varied = false;
        var made = Generate(song =>
        {
            varied = MusicGenerator.VaryPattern(song, place, _generator.Settings.Key, _random);
            return varied ? SubtuneIndex : throw new InvalidDataException("The pattern has no notes to vary: use Fill first.");
        }, SelectedInstrument());
        AfterPattern(made, place, "Varied");
    }

    private void AfterPattern(bool made, PatternPlace place, string what)
    {
        if (!made)
        {
            return;
        }

        var pattern = CurrentSubtune.Orders[place.Voice][place.OrderSteps[place.Voice]].Pattern;
        var uses = _song.Subtunes.SelectMany(s => s.Orders).SelectMany(o => o).Count(o => o.Pattern == pattern);
        _info.Text = $"{what} pattern {pattern}" + (uses > 1 ? $", which {uses} order steps play. To change only one of them, use Copy pattern first." : ".") + " Undo brings the old notes back.";
        if (_preview.Subtune != SubtuneIndex)
        {
            AudioOutput.Shared.Source = _preview;
            _preview.StartMusicAt(SubtuneIndex, Math.Max(0, place.OrderSteps[0]));
        }
    }

    /// <summary>The pattern under the cursor and the steps the other voices show, or null (and a message) if there is none.</summary>
    private PatternPlace? Place()
    {
        var steps = new int[3];
        for (var v = 0; v < 3; v++)
        {
            // Normally the selected step. Playback without Follow, or an edit, can leave another pattern in the grid.
            var orders = CurrentSubtune.Orders[v];
            var selected = _orders[v].SelectedIndex;
            steps[v] = selected >= 0 && selected < orders.Count && orders[selected].Pattern == _grid.Patterns[v] ? selected : orders.FindIndex(o => o.Pattern == _grid.Patterns[v]);
        }

        if (steps[_grid.CursorVoice] < 0)
        {
            _info.Text = "This voice has no pattern here. Add an order step first.";
            return null;
        }

        return new PatternPlace(SubtuneIndex, _grid.CursorVoice, steps);
    }

    /// <summary>Adds a new instrument, or puts one in place of the selected one, and plays a note on it.</summary>
    internal void GenerateInstrument(GeneratedInstrument kind, bool replace) =>
        ChangeInstrument(_ => InstrumentGenerator.Generate(kind, _random), replace);

    internal void MutateInstrument() => ChangeInstrument(old => InstrumentGenerator.Mutate(old, _random), replace: true);

    private void ChangeInstrument(Func<Instrument, Instrument> make, bool replace)
    {
        var at = replace ? SelectedInstrument() : _song.Instruments.Count;
        if (at < 0)
        {
            return;
        }

        var made = Generate(song =>
        {
            if (replace)
            {
                song.Instruments[at] = make(song.Instruments[at]);
            }
            else if (song.Instruments.Count < Song.MaxInstruments)
            {
                song.Instruments.Add(make(new Instrument()));
            }
            else
            {
                throw new InvalidDataException($"A song has at most {Song.MaxInstruments} instruments.");
            }

            SoundTables.Compile(song, []);   // throws if the wave programs don't fit
            return SubtuneIndex;
        }, at);
        if (!made)
        {
            return;
        }

        _info.Text = $"Instrument {at:X2} {_song.Instruments[at].Name}. " + (replace ? "Undo brings the old one back." : "Notes you type now use it.");
        if (!_preview.MusicPlaying)
        {
            AudioOutput.Shared.Source = _preview;
            _preview.Jam(at, _song.Instruments[at].Name == "bass" ? 28 : 52, 0);
            _tryNote.Stop();
            _tryNote.Start();
        }
    }

    private void ShowRecipe() =>
        _info.Text = "Generated: " + MusicGeneratorPanel.Describe(CurrentSubtune.Recipe!, CurrentSubtune.Speed) + ". Voice 1 is the melody, 2 the bass, 3 the drums and chords. Undo brings back what was there before.";

    /// <summary>Whether the song is still the example that a new song starts with.</summary>
    private bool IsExample()
    {
        var example = Song.CreateDefault();
        return new Song { Instruments = _song.Instruments, Patterns = _song.Patterns, Subtunes = _song.Subtunes }.ToJson()
            == new Song { Instruments = example.Instruments, Patterns = example.Patterns, Subtunes = example.Subtunes }.ToJson();
    }

    /// <summary>Runs the generator on a copy of the song, and keeps the copy if everything fits.</summary>
    private bool Generate(Func<Song, int> change, int instrument)
    {
        var copy = _song.Clone();
        int tune;
        try
        {
            tune = change(copy);
        }
        catch (InvalidDataException ex)
        {
            _info.Text = "Nothing changed. " + ex.Message;
            return false;
        }

        PushUndo();
        _song = copy;
        _grid.Song = _song;
        AfterChange();
        FillSubtunes(tune);
        FillInstruments(instrument);
        _instrument.Load(_song.Instruments[SelectedInstrument()]);
        return true;
    }

    private void AddSubtune()
    {
        PushUndo();
        var next = _song.Patterns.Count;
        _song.Subtunes.Add(new Subtune { Name = "tune" + (_song.Subtunes.Count + 1), Orders = [[new OrderEntry { Pattern = 0 }], [new OrderEntry { Pattern = Math.Min(1, next - 1) }], [new OrderEntry { Pattern = Math.Min(2, next - 1) }]] });
        AfterChange();
        FillSubtunes(_song.Subtunes.Count - 1);
    }

    private void DeleteSubtune()
    {
        if (_song.Subtunes.Count <= 1)
        {
            _info.Text = "A song needs at least one tune.";
            return;
        }

        PushUndo();
        _song.Subtunes.RemoveAt(SubtuneIndex);
        AfterChange();
        FillSubtunes(0);
    }

    private void InstrumentEdit(Func<int> change)
    {
        if (_song.Instruments.Count >= Song.MaxInstruments)
        {
            _info.Text = $"A song has at most {Song.MaxInstruments} instruments.";
            return;
        }

        PushUndo();
        var select = change();
        _song.Normalize();
        AfterChange();
        FillInstruments(select);
        _instrument.Load(SelectedInstrument() >= 0 ? _song.Instruments[SelectedInstrument()] : null);
    }

    private void DeleteInstrument()
    {
        var i = SelectedInstrument();
        if (i < 0 || _song.Instruments.Count <= 1)
        {
            return;
        }

        PushUndo();
        _song.Instruments.RemoveAt(i);
        foreach (var row in _song.Patterns.SelectMany(p => p.Rows))
        {
            if (row.Instrument == i)
            {
                row.Instrument = -1;
            }
            else if (row.Instrument > i)
            {
                row.Instrument--;
            }
        }

        AfterChange();
        FillInstruments(Math.Max(0, i - 1));
        _instrument.Load(_song.Instruments[SelectedInstrument()]);
    }

    private void AfterChange()
    {
        _song.Normalize();
        SetDirty(true);
        _preview.Update(Compile());
        _grid.Refresh();
        _updating = true;
        _rows.Value = _grid.PatternOf(_grid.CursorVoice)?.Rows.Count ?? 1;
        _updating = false;
        ShowInfo();
    }

    private async void ExportWav()
    {
        if (TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export the tune as WAV",
            SuggestedFileName = AssetNames.Identifier(CurrentSubtune.Name) + ".wav",
            FileTypeChoices = [new FilePickerFileType("WAV audio") { Patterns = ["*.wav"] }],
        });
        if (file?.TryGetLocalPath() is not { } path)
        {
            return;
        }

        var frames = TuneFrames(_song, SubtuneIndex);
        var preview = new SoundPreview(Compile(), ntsc: _song.Timing == VideoTiming.Ntsc);
        preview.StartMusic(SubtuneIndex);
        File.WriteAllBytes(path, SoundPreview.Wav(preview.RenderFrames(frames), preview.SampleRate));
        _info.Text = $"Saved {Path.GetFileName(path)} ({frames / 50.0:0.#} s).";
    }

    /// <summary>Frames until the tune loops or ends (all voices), capped at 5 minutes, plus a second of release.</summary>
    internal static int TuneFrames(Song song, int subtune)
    {
        var s = song.Subtunes[subtune];
        var longest = 0;
        for (var v = 0; v < 3; v++)
        {
            var speed = s.Speed;
            var rows = s.Orders[v].Sum(o => song.Patterns[o.Pattern].Rows.Count);
            longest = Math.Max(longest, rows * speed);
        }

        return Math.Clamp(longest + 50, 50, 50 * 300);
    }

    private void PushUndo()
    {
        _undo.Add(_song.ToJson());
        if (_undo.Count > UndoLimit)
        {
            _undo.RemoveAt(0);
        }

        _redo.Clear();
    }

    internal void Undo() => Restore(_undo, _redo);

    internal void Redo() => Restore(_redo, _undo);

    private void Restore(List<string> from, List<string> to)
    {
        if (from.Count == 0)
        {
            return;
        }

        to.Add(_song.ToJson());
        _song = Song.FromJson(from[^1]);
        from.RemoveAt(from.Count - 1);
        _grid.Song = _song;
        var ins = SelectedInstrument();
        AfterChange();
        FillSubtunes(SubtuneIndex);
        FillInstruments(ins);
        _instrument.Load(SelectedInstrument() >= 0 ? _song.Instruments[SelectedInstrument()] : null);
    }

    private void SetDirty(bool dirty)
    {
        if (IsDirty != dirty)
        {
            IsDirty = dirty;
            DirtyChanged?.Invoke();
        }
    }
}
