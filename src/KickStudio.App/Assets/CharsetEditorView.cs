using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using KickStudio.App.Views;
using KickStudio.Core.Assets;
using KickStudio.Core.Tools;

namespace KickStudio.App.Assets;

/// <summary>The charset editor for one <c>.charset.json</c> file.</summary>
public sealed class CharsetEditorView : UserControl, IAssetEditor
{
    private const int UndoLimit = 200;

    private readonly Func<string?> _findRom;
    private readonly CharCanvas _canvas = new() { Margin = new Thickness(8) };
    private readonly CharGrid _grid = new();
    private readonly CharTextPreview _preview = new() { Text = "HELLO WORLD 0123456789" };
    private readonly TextBox _previewText = new() { Text = "HELLO WORLD 0123456789", AcceptsReturn = true, Height = 54 };
    private readonly ComboBox _mode = new() { ItemsSource = new[] { "Hires", "Multicolour", "Extended colour (ECM)" }, Width = 190 };
    private readonly ComboBox _background = ColourBox();
    private readonly ComboBox _mc1 = ColourBox();
    private readonly ComboBox _mc2 = ColourBox();
    private readonly ComboBox _bg3 = ColourBox();
    private readonly ComboBox _charColour = ColourBox();
    private readonly CheckBox _mcChar = new() { Content = "Multicolour char (colour RAM 8-15)" };
    private readonly TextBox _address = new() { Width = 90, PlaceholderText = "any" };
    private readonly NumericUpDown _count = new() { Minimum = 1, Maximum = 256, Increment = 1, FormatString = "0", Width = 120 };
    private readonly TextBlock _mc1Label = new() { Text = "MC 1 ($d022)", VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _mc2Label = new() { Text = "MC 2 ($d023)", VerticalAlignment = VerticalAlignment.Center };
    private readonly Control _bg3Panel;
    private readonly ComboBox _ecmShow = new() { ItemsSource = new[] { "0 ($d021)", "1 ($d022)", "2 ($d023)", "3 ($d024)" }, SelectedIndex = 0, Width = 110 };
    private readonly Control _ecmShowPanel;
    private readonly TextBlock _erasePenLabel = new() { Text = "Erase" };
    private readonly RadioButton[] _pens = new RadioButton[4];
    private readonly Border[] _penSwatches = new Border[4];
    private readonly TextBlock _info = new() { Opacity = 0.75, Margin = new Thickness(8, 4) };
    private readonly List<string> _undo = [];
    private readonly List<string> _redo = [];
    private CharSet _set;
    private byte[]? _clipboard;
    private byte _clipboardColour;
    private bool _updating;

    public CharsetEditorView(string path, Func<string?> findRom)
    {
        FilePath = path;
        _findRom = findRom;
        _set = File.Exists(path) ? CharSet.Load(path) : new CharSet();
        _bg3Panel = Labelled("BG 3 ($d024)", _bg3);
        _ecmShowPanel = Labelled("Show on background", _ecmShow);
        ToolTip.SetTip(_ecmShowPanel, "ECM chars are 1 bit per pixel. Clear pixels show one of 4 backgrounds, picked per screen cell: screen code +0 uses $d021, +64 $d022, +128 $d023, +192 $d024. This only changes the preview.");
        Content = BuildLayout();
        Wire();
        LoadFields();
        SelectChar(0);
    }

    public string FilePath { get; }

    public bool IsDirty { get; private set; }

    public CharSet Set => _set;

    public int SelectedChar => _grid.Selected;

    public event Action? DirtyChanged;

    public void Save()
    {
        _set.Save(FilePath);
        SetDirty(false);
    }

    // ----- Layout -----

    private Control BuildLayout()
    {
        var top = new WrapPanel { Margin = new Thickness(8, 4) };
        void Add(WrapPanel panel, Control c)
        {
            c.Margin = new Thickness(0, 2, 12, 2);
            c.VerticalAlignment = VerticalAlignment.Center;
            panel.Children.Add(c);
        }

        Add(top, Labelled("Mode", _mode));
        Add(top, Labelled("Background ($d021)", _background));
        Add(top, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { _mc1Label, _mc1 } });
        Add(top, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { _mc2Label, _mc2 } });
        Add(top, _bg3Panel);
        Add(top, Labelled("Chars", _count));
        Add(top, Labelled("Address", _address));

        var penPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        string[] penNames = ["Erase", "Char colour", "MC 1", "MC 2"];
        for (var i = 0; i < 4; i++)
        {
            _penSwatches[i] = new Border { Width = 14, Height = 14, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) };
            _pens[i] = new RadioButton
            {
                GroupName = "charpen" + GetHashCode().ToString(CultureInfo.InvariantCulture),
                Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { _penSwatches[i], i == 0 ? _erasePenLabel : new TextBlock { Text = penNames[i] } } },
                IsChecked = i == 1,
            };
            penPanel.Children.Add(_pens[i]);
        }

        var second = new WrapPanel { Margin = new Thickness(8, 0, 8, 4) };
        Add(second, Labelled("Colour RAM", _charColour));
        Add(second, _mcChar);
        Add(second, _ecmShowPanel);
        Add(second, penPanel);

        var actions = new WrapPanel { Margin = new Thickness(8, 0, 8, 4) };
        void Action(string text, string tip, Action action)
        {
            var b = new Button { Content = text, Margin = new Thickness(0, 0, 4, 4) };
            ToolTip.SetTip(b, tip);
            b.Click += (_, _) => action();
            actions.Children.Add(b);
        }

        Action("Undo", "Ctrl+Z", Undo);
        Action("Redo", "Ctrl+Y", Redo);
        Action("Clear", "Clear this char", () => EditChar(i => _set.ClearChar(i)));
        Action("Invert", "Swap set and clear pixels", () => EditChar(i => _set.InvertChar(i)));
        Action("Flip ↔", "Mirror left to right", () => EditChar(i => _set.FlipHorizontal(i)));
        Action("Flip ↕", "Mirror top to bottom", () => EditChar(i => _set.FlipVertical(i)));
        Action("Rotate ↻", "Rotate a hires char 90° clockwise", () => EditChar(i => _set.RotateClockwise(i)));
        Action("←", "Shift left", () => EditChar(i => _set.Shift(i, -1, 0)));
        Action("→", "Shift right", () => EditChar(i => _set.Shift(i, 1, 0)));
        Action("↑", "Shift up", () => EditChar(i => _set.Shift(i, 0, -1)));
        Action("↓", "Shift down", () => EditChar(i => _set.Shift(i, 0, 1)));
        Action("Copy char", "Ctrl+C", CopyChar);
        Action("Paste char", "Ctrl+V", PasteChar);
        Action("ROM font (upper)", "Load the C64's built-in uppercase/graphics font from your VICE install", () => ImportRom(0));
        Action("ROM font (lower)", "Load the C64's built-in lowercase font from your VICE install", () => ImportRom(1));
        Action("Import .bin...", "Load raw charset bytes (8 per char) into the set, starting at the selected char", ImportBinaryFile);
        Action("Import PNG...", "Cut a picture into 8x8 chars and put them in the set from the selected char on (transparent or top-left colour = background)", ImportPictureAsync);

        var left = new StackPanel { Margin = new Thickness(8, 4), Spacing = 4 };
        left.Children.Add(new TextBlock { Text = "Chars", FontWeight = FontWeight.SemiBold });
        left.Children.Add(new Border { Child = _grid, HorizontalAlignment = HorizontalAlignment.Left });
        left.Children.Add(new TextBlock { Text = "Preview text", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
        left.Children.Add(_previewText);
        left.Children.Add(new Border { Child = _preview, HorizontalAlignment = HorizontalAlignment.Left, Background = Brushes.Black });
        var leftScroll = new ScrollViewer { Content = left, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(second, Dock.Top);
        DockPanel.SetDock(actions, Dock.Top);
        DockPanel.SetDock(_info, Dock.Bottom);
        DockPanel.SetDock(leftScroll, Dock.Left);
        root.Children.Add(top);
        root.Children.Add(second);
        root.Children.Add(actions);
        root.Children.Add(_info);
        root.Children.Add(leftScroll);
        root.Children.Add(_canvas);
        return root;
    }

    private static Control Labelled(string label, Control control) => new StackPanel
    {
        Orientation = Orientation.Horizontal,
        Spacing = 6,
        Children = { new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center }, control },
    };

    private static ComboBox ColourBox(int count = 16)
    {
        var box = new ComboBox { Width = 140 };
        for (var i = 0; i < count; i++)
        {
            box.Items.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children =
                {
                    new Border { Width = 14, Height = 14, Background = CharDrawing.Brush((byte)i), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) },
                    new TextBlock { Text = $"{i} {C64Palette.Names[i]}" },
                },
            });
        }

        return box;
    }

    // ----- Wiring -----

    private void Wire()
    {
        _canvas.Set = _grid.Set = _preview.Set = _set;
        _canvas.StrokeStarting += PushUndo;
        _canvas.PixelsChanged += () =>
        {
            SetDirty(true);
            _grid.InvalidateVisual();
            _preview.InvalidateVisual();
        };
        _canvas.Hover += p => UpdateInfo(p);
        _grid.SelectedChanged += SelectChar;
        _previewText.TextChanged += (_, _) =>
        {
            _preview.Text = _previewText.Text ?? string.Empty;
            _preview.InvalidateMeasure();
            _preview.InvalidateVisual();
        };

        _mode.SelectionChanged += (_, _) =>
        {
            if (!_updating && _mode.SelectedIndex >= 0 && (int)_set.Mode != _mode.SelectedIndex)
            {
                EditSet(s =>
                {
                    s.Mode = (CharSetMode)_mode.SelectedIndex;
                    if (s.Mode == CharSetMode.Ecm && s.Count > 64)
                    {
                        _info.Text = "ECM can only show chars 0-63; the rest stay in the file but the VIC won't use them.";
                    }
                });
            }
        };
        _background.SelectionChanged += (_, _) => SetColour(_background, () => _set.BackgroundColor, c => _set.BackgroundColor = c);
        _mc1.SelectionChanged += (_, _) => SetColour(_mc1, () => _set.MultiColor1, c => _set.MultiColor1 = c);
        _mc2.SelectionChanged += (_, _) => SetColour(_mc2, () => _set.MultiColor2, c => _set.MultiColor2 = c);
        _bg3.SelectionChanged += (_, _) => SetColour(_bg3, () => _set.Background3, c => _set.Background3 = c);
        _charColour.SelectionChanged += (_, _) =>
        {
            if (_updating || _charColour.SelectedIndex < 0)
            {
                return;
            }

            var value = (byte)_charColour.SelectedIndex;
            if (value != _set.Colors[SelectedChar])
            {
                EditSet(s => s.Colors[SelectedChar] = value);
            }
        };
        _mcChar.IsCheckedChanged += (_, _) =>
        {
            if (_updating)
            {
                return;
            }

            var value = (byte)((_set.Colors[SelectedChar] & 7) | (_mcChar.IsChecked == true ? 8 : 0));
            if (value != _set.Colors[SelectedChar])
            {
                EditSet(s => s.Colors[SelectedChar] = value);
            }
        };
        _count.ValueChanged += (_, _) =>
        {
            var count = (int)(_count.Value ?? _set.Count);
            if (!_updating && count != _set.Count)
            {
                EditSet(s => s.Resize(count));
            }
        };
        _address.LostFocus += (_, _) => ApplyAddress();
        _ecmShow.SelectionChanged += (_, _) => Refresh();
        foreach (var pen in _pens)
        {
            pen.IsCheckedChanged += (_, _) => ApplyPen();
        }

        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Z, KeyModifiers.Control), Command = new RelayCommand(Undo) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Y, KeyModifiers.Control), Command = new RelayCommand(Redo) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.C, KeyModifiers.Control), Command = new RelayCommand(CopyChar) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.V, KeyModifiers.Control), Command = new RelayCommand(PasteChar) });
    }

    private void SetColour(ComboBox box, Func<byte> get, Action<byte> set)
    {
        if (!_updating && box.SelectedIndex >= 0 && get() != box.SelectedIndex)
        {
            EditSet(_ => set((byte)box.SelectedIndex));
        }
    }

    // ----- State -----

    private void LoadFields()
    {
        _updating = true;
        _mode.SelectedIndex = (int)_set.Mode;
        _background.SelectedIndex = _set.BackgroundColor & 15;
        _mc1.SelectedIndex = _set.MultiColor1 & 15;
        _mc2.SelectedIndex = _set.MultiColor2 & 15;
        _bg3.SelectedIndex = _set.Background3 & 15;
        _address.Text = _set.Address ?? string.Empty;
        _count.Value = _set.Count;
        _updating = false;
        var ecm = _set.Mode == CharSetMode.Ecm;
        _mc1Label.Text = ecm ? "BG 1 ($d022)" : "MC 1 ($d022)";
        _mc2Label.Text = ecm ? "BG 2 ($d023)" : "MC 2 ($d023)";
        _bg3Panel.IsVisible = ecm;
        _ecmShowPanel.IsVisible = ecm;
        _erasePenLabel.Text = ecm ? "Background" : "Erase";
        _pens[2].IsVisible = _pens[3].IsVisible = !ecm;
        _mcChar.IsVisible = _set.Mode == CharSetMode.Multicolor;
    }

    /// <summary>Test hook: the ECM background the preview uses (0-3).</summary>
    internal int EcmPreviewBackground
    {
        get => Math.Max(0, _ecmShow.SelectedIndex);
        set => _ecmShow.SelectedIndex = value;
    }

    internal string ErasePenLabel => _erasePenLabel.Text ?? string.Empty;

    internal void SelectChar(int index)
    {
        index = Math.Clamp(index, 0, _set.Count - 1);
        _grid.Selected = index;
        _canvas.Index = index;
        _updating = true;
        _charColour.SelectedIndex = _set.Colors[index] & 15;
        _mcChar.IsChecked = (_set.Colors[index] & 8) != 0;
        _updating = false;
        var mc = _set.IsMulticolorChar(index);
        _pens[2].IsEnabled = mc;
        _pens[3].IsEnabled = mc;
        if (!mc && (_pens[2].IsChecked == true || _pens[3].IsChecked == true))
        {
            _pens[1].IsChecked = true;
        }

        ApplyPen();
        Refresh();
    }

    /// <summary>Pen roles to pixel values: in a multicolour char, char colour is 11, MC 1 is 01, MC 2 is 10.</summary>
    internal static int PenValue(int role, bool multicolorChar) => multicolorChar
        ? role switch { 1 => 3, 2 => 1, 3 => 2, _ => 0 }
        : role == 0 ? 0 : 1;

    private void ApplyPen()
    {
        var role = Math.Max(0, Array.FindIndex(_pens, p => p.IsChecked == true));
        _canvas.Pen = PenValue(role, _set.IsMulticolorChar(SelectedChar));
    }

    private void Refresh()
    {
        var i = SelectedChar;
        var ecmBackground = _set.Mode == CharSetMode.Ecm ? Math.Max(0, _ecmShow.SelectedIndex) : 0;
        _canvas.EcmBackground = _grid.EcmBackground = _preview.EcmBackground = ecmBackground;
        _penSwatches[0].Background = CharDrawing.Brush(_set.ColourOf(i, 0, ecmBackground));
        _penSwatches[1].Background = CharDrawing.Brush((byte)(_set.IsMulticolorChar(i) ? _set.Colors[i] & 7 : _set.Colors[i] & 15));
        _penSwatches[2].Background = CharDrawing.Brush(_set.MultiColor1);
        _penSwatches[3].Background = CharDrawing.Brush(_set.MultiColor2);
        _canvas.InvalidateVisual();
        _grid.InvalidateVisual();
        _preview.InvalidateVisual();
        UpdateInfo(null);
    }

    private void UpdateInfo((int X, int Y)? pixel)
    {
        var i = SelectedChar;
        var bytes = _set.Count * CharSet.BytesPerChar;
        var where = pixel is { } p ? $"x {p.X}, y {p.Y}   " : string.Empty;
        var place = AssetNames.TryParseAddress(_set.Address, out var a)
            ? string.Create(CultureInfo.InvariantCulture, $"at ${a:X4}-${a + bytes - 1:X4}")
            : "2 KB aligned where assets.asm is imported";
        _info.Text = string.Create(CultureInfo.InvariantCulture,
            $"{where}Char ${i:X2} ({i}){(_set.IsMulticolorChar(i) ? ", multicolour" : string.Empty)}{(_set.Mode == CharSetMode.Ecm ? $", ECM screen codes ${i:X2}/${i + 64:X2}/${i + 128:X2}/${i + 192:X2} = background 0/1/2/3" : string.Empty)}.   {_set.Count} chars, {bytes} bytes, {place}. Left click paints, right click erases.");
    }

    private void ApplyAddress()
    {
        var text = _address.Text?.Trim();
        var value = string.IsNullOrEmpty(text) ? null : text;
        if (value is not null && (!AssetNames.TryParseAddress(value, out var a) || a % 0x800 != 0))
        {
            _info.Text = "A charset must start on a 2 KB boundary, such as $2000, $2800 or $3000. Leave it empty to place it automatically.";
            return;
        }

        if (value != _set.Address)
        {
            EditSet(s => s.Address = value);
        }

        if (value is not null && AssetNames.TryParseAddress(value, out var shadow) && (shadow & 0x7000) == 0x1000)
        {
            _info.Text = "Warning: the VIC-II sees the character ROM at $1000-$1FFF and $9000-$9FFF, so graphics there won't show. Try $2000 or $3000.";
        }
    }

    // ----- Editing -----

    internal void EditChar(Action<int> change) => EditSet(_ => change(SelectedChar));

    private void EditSet(Action<CharSet> change)
    {
        PushUndo();
        change(_set);
        SetDirty(true);
        LoadFields();
        SelectChar(SelectedChar);
    }

    private void CopyChar()
    {
        _clipboard = _set.GetChar(SelectedChar);
        _clipboardColour = _set.Colors[SelectedChar];
        _info.Text = string.Create(CultureInfo.InvariantCulture, $"Copied char ${SelectedChar:X2}.");
    }

    private void PasteChar()
    {
        if (_clipboard is { } bytes)
        {
            var colour = _clipboardColour;
            EditChar(i =>
            {
                _set.SetChar(i, bytes);
                _set.Colors[i] = colour;
            });
        }
    }

    private async void ImportPictureAsync()
    {
        if (await PictureFile.PickAsync(this, "Import chars from a picture") is not { } path)
        {
            return;
        }

        try
        {
            var pixels = PictureFile.Decode(path, out var w, out var h);
            ImportPixels(pixels, w, h, Path.GetFileName(path));
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException or NotSupportedException or UnauthorizedAccessException)
        {
            _info.Text = $"Could not read {Path.GetFileName(path)}: {ex.Message}";
        }
    }

    /// <summary>Puts the chars cut from 0xAARRGGBB pixels into the set from the selected char on (Import PNG).</summary>
    internal void ImportPixels(int[] pixels, int width, int height, string name)
    {
        var start = SelectedChar;
        var count = 0;
        var mode = _set.Mode;

        // A charset with no multicolour art yet takes $d022/$d023 from the picture; otherwise it keeps them.
        var pick = mode == CharSetMode.Multicolor && !Enumerable.Range(0, _set.Count).Any(i => _set.IsMulticolorChar(i) && _set.GetChar(i).Any(b => b != 0));
        EditSet(s => count = PictureImporter.AddChars(s, pixels, width, height, start, pick));
        var how = mode switch
        {
            CharSetMode.Multicolor => " Each char is hires or multicolour, whichever matches better" + (pick ? "; $d022 and $d023 were taken from the picture." : "."),
            CharSetMode.Ecm => " ECM chars are hires shapes: pick their background with the char number (64-255).",
            _ => string.Empty,
        };
        _info.Text = string.Create(CultureInfo.InvariantCulture, $"Imported {count} char(s) from {name} at ${start:X2}.{how}");
    }

    private void ImportRom(int half)
    {
        var rom = _findRom();
        if (rom is null)
        {
            _info.Text = "The C64 character ROM wasn't found. Set up VICE in Tools > Settings first; the font comes from VICE's C64 folder.";
            return;
        }

        var bytes = File.ReadAllBytes(rom);
        EditSet(s => s.ImportBinary(bytes.AsSpan(half * 2048, 2048)));
        _info.Text = $"Loaded the {(half == 0 ? "uppercase/graphics" : "lowercase")} ROM font from {rom}.";
    }

    private async void ImportBinaryFile()
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
        {
            return;
        }

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Import charset bytes", AllowMultiple = false });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path)
        {
            return;
        }

        try
        {
            var bytes = await File.ReadAllBytesAsync(path);
            var skip = bytes.Length % 8 == 2 ? 2 : 0; // a .prg-style file with a load address
            var start = SelectedChar;
            var count = 0;
            EditSet(s => count = s.ImportBinary(bytes.AsSpan(skip), start));
            _info.Text = $"Imported {count} chars from {Path.GetFileName(path)} at char {start}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _info.Text = $"Could not read {Path.GetFileName(path)}: {ex.Message}";
        }
    }

    // ----- Undo -----

    private void PushUndo()
    {
        _undo.Add(_set.ToJson());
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

        to.Add(_set.ToJson());
        var json = from[^1];
        from.RemoveAt(from.Count - 1);
        _set = CharSet.FromJson(json);
        _canvas.Set = _grid.Set = _preview.Set = _set;
        SetDirty(true);
        LoadFields();
        SelectChar(SelectedChar);
    }

    private void SetDirty(bool dirty)
    {
        if (IsDirty != dirty)
        {
            IsDirty = dirty;
            DirtyChanged?.Invoke();
        }
    }

    /// <summary>For tests: load half of the ROM font.</summary>
    internal void ImportRomForTest(int half) => ImportRom(half);

    /// <summary>For tests: paint one pixel of the selected char through the canvas.</summary>
    internal void PaintForTest(int x, int y, int value) => _canvas.PaintPixel(x, y, value);
}
