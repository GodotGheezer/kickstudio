using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using KickStudio.App.Assets;
using KickStudio.App.Audio;
using KickStudio.App.Views;
using KickStudio.Core.Assets;
using KickStudio.Core.Sound;

namespace KickStudio.App.Sound;

/// <summary>
/// The sound effects editor for one <c>.sound.json</c> bank: a list of effects, each an instrument played on one voice
/// for a set number of frames, with live preview through the SID emulator.
/// </summary>
public sealed class SoundEditorView : UserControl, IAssetEditor
{
    private const int UndoLimit = 200;

    private readonly ListBox _list = new() { MinWidth = 170 };
    private readonly TextBox _name = new() { Width = 160 };
    private readonly NumericUpDown _note = SoundUi.Number(0, SoundTables.Notes - 1, 90);
    private readonly TextBlock _noteName = new() { Width = 36, VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox _voice = new() { ItemsSource = new[] { "1", "2", "3" }, Width = 70 };
    private readonly NumericUpDown _gate = SoundUi.Number(1, 255, 90), _length = SoundUi.Number(1, 255, 90), _slide = SoundUi.Number(-255, 255, 100), _priority = SoundUi.Number(0, 255, 90);
    private readonly CheckBox _autoPlay = new() { Content = "Play on change", IsChecked = true };
    private readonly ToggleButton _hold = new() { Content = "Hold", Margin = new Thickness(0, 2, 6, 2) };
    private readonly TextBlock _info = new() { Opacity = 0.75, Margin = new Thickness(8, 4), TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private readonly InstrumentPanel _instrument = new();
    private readonly SoundGeneratorPanel _generator = new() { IsVisible = false };
    private readonly ToggleButton _generate = new() { Content = "Generate", Margin = new Thickness(0, 2, 6, 2) };
    private readonly SoundPreview _tryPreview = new(SoundTables.Compile(null, []));
    private readonly List<string> _undo = [];
    private readonly List<string> _redo = [];
    private SoundBank _bank;
    private SoundPreview _preview;
    private bool _updating;

    public SoundEditorView(string path)
    {
        FilePath = path;
        _bank = File.Exists(path) ? SoundBank.Load(path) : SoundBank.CreateDefault();
        _preview = new SoundPreview(SoundTables.Compile(null, [_bank]));
        Content = BuildLayout();
        Wire();
        FillList(0);
    }

    public string FilePath { get; }

    public bool IsDirty { get; private set; }

    public SoundBank Bank => _bank;

    public SoundPreview Preview => _preview;

    public SoundGeneratorPanel Generator => _generator;

    /// <summary>Plays the generator's sounds, which aren't in the bank.</summary>
    public SoundPreview TryPreview => _tryPreview;

    public int SelectedIndex => _list.SelectedIndex;

    public event Action? DirtyChanged;

    public void Save()
    {
        _bank.Save(FilePath);
        SetDirty(false);
    }

    private SoundEffect? Current => _list.SelectedIndex >= 0 && _list.SelectedIndex < _bank.Effects.Count ? _bank.Effects[_list.SelectedIndex] : null;

    private Control BuildLayout()
    {
        var actions = new WrapPanel { Margin = new Thickness(8, 6, 8, 0) };
        actions.Children.Add(SoundUi.Button("Play", "Play the effect (Space)", PlayCurrent));
        actions.Children.Add(SoundUi.Button("Stop", "Silence (Esc)", StopPlaying));
        ToolTip.SetTip(_hold, "Keep the effect sounding, as sfx_hold does in a game. Click again to release it.");
        actions.Children.Add(_hold);
        actions.Children.Add(_autoPlay);
        actions.Children.Add(new Separator { Width = 12 });
        ToolTip.SetTip(_generate, "Make random lasers, jumps, explosions and more, and variations of your effects");
        actions.Children.Add(_generate);
        actions.Children.Add(SoundUi.Button("New", "Add a sound effect", () => AddEffect(new SoundEffect { Name = "sfx" + (_bank.Effects.Count + 1) })));
        actions.Children.Add(SoundUi.Button("Duplicate", "Copy the effect", () =>
        {
            if (Current is { } c)
            {
                var copy = c.Clone();
                copy.Name += "_copy";
                AddEffect(copy);
            }
        }));
        actions.Children.Add(SoundUi.Button("Delete", "Remove the effect", DeleteCurrent));
        actions.Children.Add(SoundUi.Button("Up", "Move the effect up the list", () => Move(-1)));
        actions.Children.Add(SoundUi.Button("Down", "Move the effect down the list", () => Move(1)));
        actions.Children.Add(SoundUi.Button("Undo", "Ctrl+Z", Undo));
        actions.Children.Add(SoundUi.Button("Redo", "Ctrl+Y", Redo));
        actions.Children.Add(SoundUi.Button("Export WAV...", "Save the effect as a .wav file", ExportWav));

        var fields = new WrapPanel
        {
            Children =
            {
                SoundUi.Labelled("Name", _name, "The effect's label in code: SFX_NAME."),
                SoundUi.Labelled("Note", new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { _note, _noteName } }, "The note the instrument plays: 0 is C-0, 48 is C-4, 95 is B-7."),
                SoundUi.Labelled("Voice", _voice, "The SID voice the effect takes over from the music while it plays. Voice 3 is usual."),
                SoundUi.Labelled("Gate frames", _gate, "Frames the note is held (attack, decay, sustain) before it is released."),
                SoundUi.Labelled("Length frames", _length, "Frames the effect owns the voice, including the release. 50 frames is 1 second on PAL."),
                SoundUi.Labelled("Slide", _slide, "Pitch change per frame: positive slides up, negative down. Lasers and falling bombs."),
                SoundUi.Labelled("Priority", _priority, "An effect only cuts off a playing effect on its voice with the same or a lower priority."),
            },
        };
        var right = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(8),
                Children = { SoundUi.Heading("Effect"), fields, SoundUi.Heading("Instrument"), _instrument },
            },
        };
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        var left = new DockPanel { Margin = new Thickness(8) };
        left.Children.Add(_list);
        body.Children.Add(left);
        Grid.SetColumn(right, 1);
        body.Children.Add(right);
        var root = new DockPanel();
        DockPanel.SetDock(actions, Dock.Top);
        DockPanel.SetDock(_generator, Dock.Top);
        DockPanel.SetDock(_info, Dock.Bottom);
        root.Children.Add(actions);
        root.Children.Add(_generator);
        root.Children.Add(_info);
        root.Children.Add(body);
        return root;
    }

    private void Wire()
    {
        _hold.IsCheckedChanged += (_, _) =>
        {
            if (_hold.IsChecked == true)
            {
                PlayCurrent();
            }
            else
            {
                _preview.ReleaseHeldEffects();
            }
        };
        _generate.IsCheckedChanged += (_, _) => _generator.IsVisible = _generate.IsChecked == true;
        _generator.PlayRequested += PlayTry;
        _generator.AddRequested += AddGenerated;
        _list.SelectionChanged += (_, _) =>
        {
            if (!_updating)
            {
                LoadFields();
            }
        };
        _name.LostFocus += (_, _) => EditEffect(e => e.Name = string.IsNullOrWhiteSpace(_name.Text) ? e.Name : _name.Text.Trim(), relist: true);
        _note.ValueChanged += (_, _) => EditEffect(e => e.Note = SoundUi.Value(_note));
        _voice.SelectionChanged += (_, _) => EditEffect(e => e.Voice = Math.Max(0, _voice.SelectedIndex));
        _gate.ValueChanged += (_, _) => EditEffect(e => e.GateFrames = SoundUi.Value(_gate));
        _length.ValueChanged += (_, _) => EditEffect(e => e.LengthFrames = SoundUi.Value(_length));
        _slide.ValueChanged += (_, _) => EditEffect(e => e.Slide = SoundUi.Value(_slide));
        _priority.ValueChanged += (_, _) => EditEffect(e => e.Priority = SoundUi.Value(_priority));
        _instrument.Changing += PushUndo;
        _instrument.Changed += () => AfterChange(play: true);
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Z, KeyModifiers.Control), Command = new RelayCommand(Undo) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Y, KeyModifiers.Control), Command = new RelayCommand(Redo) });
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Source is TextBox)
            {
                return;
            }

            if (e.Key == Key.Space)
            {
                if (_generator.IsKeyboardFocusWithin && _generator.Current is not null)
                {
                    _generator.PlayCurrent();
                }
                else
                {
                    PlayCurrent();
                }

                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                StopPlaying();
                e.Handled = true;
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        AudioOutput.Shared.Source = _preview;
        ShowInfo();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (ReferenceEquals(AudioOutput.Shared.Source, _preview) || ReferenceEquals(AudioOutput.Shared.Source, _tryPreview))
        {
            AudioOutput.Shared.Source = null;
        }
    }

    internal void PlayCurrent()
    {
        if (_list.SelectedIndex >= 0)
        {
            _tryPreview.Silence();
            AudioOutput.Shared.Source = _preview;
            if (_hold.IsChecked == true)
            {
                _preview.HoldEffect(_list.SelectedIndex);
            }
            else
            {
                _preview.PlayEffect(_list.SelectedIndex);
            }
        }
    }

    internal void SetHold(bool on) => _hold.IsChecked = on;

    internal void Select(int index) => _list.SelectedIndex = index;

    internal void ShowGenerator(bool on) => _generate.IsChecked = on;

    internal string? InfoText => _info.Text;

    internal bool IsHolding => _hold.IsChecked == true;

    private void StopPlaying()
    {
        _hold.IsChecked = false;
        _preview.Silence();
        _tryPreview.Silence();
    }

    private void PlayTry(SoundEffect effect)
    {
        StopPlaying();
        _tryPreview.Reload(SoundTables.Compile(null, [new SoundBank { Effects = [effect] }]));
        AudioOutput.Shared.Source = _tryPreview;
        _tryPreview.PlayEffect(0);
    }

    private void AddGenerated(SoundEffect effect)
    {
        effect.Name = effect.Instrument.Name = UnusedName(effect.Name);
        try
        {
            SoundTables.Compile(null, [new SoundBank { Effects = [.. _bank.Effects, effect] }]);
        }
        catch (InvalidDataException ex)
        {
            _info.Text = "The bank is full. " + ex.Message;
            return;
        }

        AddEffect(effect);
        _info.Text = $"Added {_list.SelectedItem}. " + _info.Text;
    }

    /// <summary>The name, with a number after it if the bank already has an effect with that label.</summary>
    private string UnusedName(string name)
    {
        var used = AssetNames.UniqueIdentifiers(_bank.Effects.Select(e => e.Name)).ToHashSet();
        var stem = name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
        stem = stem.Length == 0 ? name : stem;
        var candidate = name;
        for (var n = 2; used.Contains(AssetNames.Identifier(candidate)); n++)
        {
            candidate = stem + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return candidate;
    }

    private void FillList(int select)
    {
        _updating = true;
        _list.ItemsSource = AssetNames.UniqueIdentifiers(_bank.Effects.Select(e => e.Name)).Select(n => "SFX_" + n.ToUpperInvariant()).ToList();
        _list.SelectedIndex = _bank.Effects.Count == 0 ? -1 : Math.Clamp(select, 0, _bank.Effects.Count - 1);
        _updating = false;
        LoadFields();
    }

    private void LoadFields()
    {
        var e = Current;
        _hold.IsChecked = false;
        _updating = true;
        foreach (var c in new Control[] { _hold, _name, _note, _voice, _gate, _length, _slide, _priority })
        {
            c.IsEnabled = e is not null;
        }

        if (e is not null)
        {
            _name.Text = e.Name;
            _note.Value = e.Note;
            _noteName.Text = Song.NoteName(e.Note);
            _voice.SelectedIndex = e.Voice;
            _gate.Value = e.GateFrames;
            _length.Value = e.LengthFrames;
            _slide.Value = e.Slide;
            _priority.Value = e.Priority;
        }

        _instrument.Load(e?.Instrument);
        _generator.SetBankEffect(e, _list.SelectedItem as string);
        _updating = false;
        ShowInfo();
    }

    private void ShowInfo()
    {
        var audio = AudioOutput.Shared;
        var id = _list.SelectedItem as string;
        _info.Text = (id is null ? "Add an effect with New." : $"In code: lda #{id} / jsr sfx_play, or sfx_hold and sfx_release (after jsr sound_init, and jsr sound_play once per frame). ")
            + $"{_bank.Effects.Count} effects." + (audio.Available ? "" : " " + audio.Error);
    }

    private void EditEffect(Action<SoundEffect> change, bool relist = false)
    {
        if (_updating || Current is not { } e)
        {
            return;
        }

        PushUndo();
        change(e);
        e.Normalize();
        _noteName.Text = Song.NoteName(e.Note);
        if (relist)
        {
            FillList(_list.SelectedIndex);
        }

        AfterChange(play: !relist);
    }

    private void AfterChange(bool play)
    {
        SetDirty(true);
        var tables = SoundTables.Compile(null, [_bank]);
        if (!_preview.SwapTables(tables))
        {
            _preview.Reload(tables);
        }

        if (play && _autoPlay.IsChecked == true)
        {
            PlayCurrent();
        }

        ShowInfo();
    }

    private void AddEffect(SoundEffect effect)
    {
        PushUndo();
        effect.Normalize();
        var at = Math.Min(_list.SelectedIndex + 1, _bank.Effects.Count);
        _bank.Effects.Insert(Math.Max(0, at), effect);
        FillList(Math.Max(0, at));
        AfterChange(play: false);
    }

    private void DeleteCurrent()
    {
        if (Current is null)
        {
            return;
        }

        PushUndo();
        var at = _list.SelectedIndex;
        _bank.Effects.RemoveAt(at);
        FillList(at);
        AfterChange(play: false);
    }

    private void Move(int delta)
    {
        var at = _list.SelectedIndex;
        var to = at + delta;
        if (at < 0 || to < 0 || to >= _bank.Effects.Count)
        {
            return;
        }

        PushUndo();
        (_bank.Effects[at], _bank.Effects[to]) = (_bank.Effects[to], _bank.Effects[at]);
        FillList(to);
        AfterChange(play: false);
    }

    private async void ExportWav()
    {
        if (Current is not { } e || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export the sound effect as WAV",
            SuggestedFileName = AssetNames.Identifier(e.Name) + ".wav",
            FileTypeChoices = [new FilePickerFileType("WAV audio") { Patterns = ["*.wav"] }],
        });
        if (file?.TryGetLocalPath() is not { } path)
        {
            return;
        }

        var preview = new SoundPreview(SoundTables.Compile(null, [_bank]));
        preview.PlayEffect(_list.SelectedIndex);
        File.WriteAllBytes(path, SoundPreview.Wav(preview.RenderFrames(e.LengthFrames + 2), preview.SampleRate));
        _info.Text = "Saved " + Path.GetFileName(path) + ".";
    }

    private void PushUndo()
    {
        _undo.Add(_bank.ToJson());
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

        to.Add(_bank.ToJson());
        _bank = SoundBank.FromJson(from[^1]);
        from.RemoveAt(from.Count - 1);
        FillList(_list.SelectedIndex);
        AfterChange(play: false);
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
