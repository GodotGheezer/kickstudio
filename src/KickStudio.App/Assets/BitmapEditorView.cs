using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using KickStudio.App.Views;
using KickStudio.Core.Assets;

namespace KickStudio.App.Assets;

public enum BitmapTool
{
    Pen,
    Fill,

    /// <summary>Changes the colour of the clicked pixel's slot in its cell, so every pixel of that slot in the cell changes.</summary>
    Recolour,
}

/// <summary>
/// The bitmap editor for one <c>.bitmap.json</c> file: hires or multicolour, painting with the C64's per-cell colour rules,
/// and the image converter (PNG, JPG, BMP, Koala, Art Studio).
/// </summary>
public sealed class BitmapEditorView : UserControl, IAssetEditor
{
    private const int UndoLimit = 100;
    private static readonly string[] Addresses = ["$6000", "$2000", "$a000", "$e000"];

    private readonly CellImageControl _canvas = new() { Zoom = 2, GridWidth = 8, GridHeight = 8, ShowGrid = false };
    private readonly CellImageControl _palette = new() { Zoom = 1.75, ShowGrid = false, CellWidth = 20, CellHeight = 20 };
    private readonly Border _border = new() { Padding = new Thickness(24), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly ComboBox _mode = new() { ItemsSource = new[] { "Hires (320x200)", "Multicolour (160x200)", "FLI (multicolour)", "AFLI (hires FLI)" }, Width = 190 };
    private readonly ComboBox _background = ColourBox();
    private readonly Control _backgroundPanel;
    private readonly ComboBox _borderColour = ColourBox();
    private readonly ComboBox _address = new() { ItemsSource = Addresses, Width = 90 };
    private Control? _addressPanel;
    private readonly ComboBox _timing = new() { ItemsSource = new[] { "Auto", "PAL", "NTSC" }, Width = 90 };
    private Control? _timingPanel;
    private readonly ComboBox _zoom = new() { ItemsSource = new[] { "1x", "2x", "3x", "4x" }, SelectedIndex = 1, Width = 70 };
    private readonly CheckBox _grid = new() { Content = "Cell grid" };
    private readonly ComboBox _dither = new() { ItemsSource = new[] { "No dithering", "Ordered", "Floyd-Steinberg" }, SelectedIndex = 1, Width = 150 };
    private readonly ComboBox _fit = new() { ItemsSource = new[] { "Fit", "Fill (crop)", "Stretch" }, SelectedIndex = 0, Width = 110 };
    private readonly ComboBox _convertBackground = new() { Width = 150 };
    private readonly RadioButton _penTool = new() { Content = "Pen", IsChecked = true, GroupName = "bmptool" };
    private readonly RadioButton _fillTool = new() { Content = "Fill", GroupName = "bmptool" };
    private readonly RadioButton _recolourTool = new() { Content = "Recolour cell", GroupName = "bmptool" };
    private readonly CheckBox _lockColours = new() { Content = "Lock cell colours" };
    private readonly StackPanel _cellColours = new() { Orientation = Orientation.Horizontal, Spacing = 4 };
    private readonly TextBlock _cellTitle = new() { FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBlock _info = new() { Opacity = 0.75, Margin = new Thickness(8, 4) };
    private readonly List<string> _undo = [];
    private readonly List<string> _redo = [];
    private C64Bitmap _bitmap;
    private PixelImage? _image;
    private PixelImage? _paletteImage;
    private int _colour = 1;
    private bool _updating;
    private bool _strokeChanged;
    private int _clashes;

    public BitmapEditorView(string path)
    {
        FilePath = path;
        _bitmap = File.Exists(path) ? C64Bitmap.Load(path) : C64Bitmap.CreateDefault();
        _backgroundPanel = Labelled("Background", _background);
        _convertBackground.Items.Add("Auto background");
        for (var i = 0; i < 16; i++)
        {
            _convertBackground.Items.Add($"{i} {C64Palette.Names[i]}");
        }

        _convertBackground.SelectedIndex = 0;
        ToolTip.SetTip(_convertBackground, "Multicolour only: the shared background ($d021) the converter must use. Auto tries the likely ones.");
        Content = BuildLayout();
        Wire();
        LoadFields();
        DrawPalette();
        Redraw();
        UpdateInfo(null);
    }

    public string FilePath { get; }

    public bool IsDirty { get; private set; }

    public C64Bitmap Bitmap => _bitmap;

    public int Colour => _colour;

    public event Action? DirtyChanged;

    public void Save()
    {
        _bitmap.Save(FilePath);
        SetDirty(false);
    }

    // ----- Layout -----

    private Control BuildLayout()
    {
        var top = new WrapPanel { Margin = new Thickness(8, 4) };
        void Add(Panel panel, Control c)
        {
            c.Margin = new Thickness(0, 2, 12, 2);
            c.VerticalAlignment = VerticalAlignment.Center;
            panel.Children.Add(c);
        }

        Add(top, Labelled("Mode", _mode));
        Add(top, _backgroundPanel);
        Add(top, Labelled("Border", _borderColour));
        _addressPanel = Labelled("Bitmap at", _address);
        Add(top, _addressPanel);
        _timingPanel = Labelled("Timing", _timing);
        Add(top, _timingPanel);
        ToolTip.SetTip(_timing, "The FLI interrupt is timed to the cycle, and PAL (63 cycles a line) and NTSC (65) machines differ. Auto detects the machine when the picture starts; PAL or NTSC leaves out the other routine.");
        Add(top, Labelled("Zoom", _zoom));
        Add(top, _grid);
        ToolTip.SetTip(_address, "The VIC-II reads a bitmap from an 8 KB boundary in its 16 KB bank. $6000 (bank 1) leaves bank 0 for text, charsets and sprites; the show macro puts the colours at bank + $0400.");
        ToolTip.SetTip(_mode, "Switching mode repaints the picture with the new mode's colour rules. FLI and AFLI change screen RAM on every raster line (an interrupt does it), so colours are per 4x1 or 8x1 strip; the leftmost 3 columns can't be used.");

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
        Action("Clear", "Fill the bitmap with the pen colour", () => Edit(b =>
        {
            var mode = b.Mode;
            var fresh = C64Bitmap.CreateDefault(mode);
            fresh.Bitmap.CopyTo(b.Bitmap, 0);
            Array.Fill(b.Screen, (byte)((_colour << 4) | _colour));
            if (b.FliScreens is { } screens)
            {
                Array.Fill(screens, (byte)((_colour << 4) | _colour));
            }
            Array.Fill(b.ColorRam, (byte)_colour);
            if (b.IsMulticolorLayout)
            {
                b.BackgroundColor = (byte)_colour;
            }
        }));
        Action("Import picture...", "Convert a PNG, JPG or BMP with the options on the right", ImportPictureAsync);
        Action("Import Koala / Art Studio...", "Load a Koala Painter (.kla, .koa) or Art Studio (.art, .aas) file", ImportC64Async);
        Action("Export Koala / Art Studio...", "Save as Koala (multicolour) or Art Studio (hires) for other C64 tools", ExportC64Async);
        var convert = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(12, 0, 0, 4) };
        convert.Children.Add(new TextBlock { Text = "Converter", VerticalAlignment = VerticalAlignment.Center });
        convert.Children.Add(_dither);
        convert.Children.Add(_fit);
        convert.Children.Add(_convertBackground);
        actions.Children.Add(convert);

        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(8, 0, 8, 4) };
        tools.Children.Add(new TextBlock { Text = "Tool", VerticalAlignment = VerticalAlignment.Center });
        tools.Children.Add(_penTool);
        tools.Children.Add(_fillTool);
        tools.Children.Add(_recolourTool);
        tools.Children.Add(_lockColours);
        ToolTip.SetTip(_lockColours, "Pen and Fill only paint where the cell already shows the pen colour, so no other pixel changes colour. Handy for touching up a converted picture.");
        ToolTip.SetTip(_penTool, "Paint pixels. A cell can only hold 2 colours (hires) or 3 plus the background (multicolour): a 4th colour replaces the cell's least-used one.");
        ToolTip.SetTip(_recolourTool, "Click a pixel to change that colour in its whole cell to the pen colour: the quick fix for colour clash.");

        var left = new StackPanel { Margin = new Thickness(8, 4), Spacing = 4 };
        left.Children.Add(new TextBlock { Text = "Pen colour", FontWeight = FontWeight.SemiBold });
        left.Children.Add(new Border { Child = _palette, HorizontalAlignment = HorizontalAlignment.Left });
        left.Children.Add(_cellTitle);
        left.Children.Add(_cellColours);
        left.Children.Add(new TextBlock
        {
            Text = "Left click paints, right click picks a colour. Keys 0-9 (Shift for 8-15) pick colours.",
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 290,
            Opacity = 0.75,
        });
        var leftScroll = new ScrollViewer { Content = left, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };

        _border.Child = _canvas;
        var canvasScroll = new ScrollViewer
        {
            Content = _border,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Margin = new Thickness(4),
        };

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(actions, Dock.Top);
        DockPanel.SetDock(tools, Dock.Top);
        DockPanel.SetDock(_info, Dock.Bottom);
        DockPanel.SetDock(leftScroll, Dock.Left);
        root.Children.Add(top);
        root.Children.Add(actions);
        root.Children.Add(tools);
        root.Children.Add(_info);
        root.Children.Add(leftScroll);
        root.Children.Add(canvasScroll);
        return root;
    }

    private static Control Labelled(string label, Control control) => new StackPanel
    {
        Orientation = Orientation.Horizontal,
        Spacing = 6,
        Children = { new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center }, control },
    };

    private static ComboBox ColourBox()
    {
        var box = new ComboBox { Width = 150 };
        for (var i = 0; i < 16; i++)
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
        _palette.CellPressed += (cell, _, _) => SetColour((cell.Y * 8) + cell.X);
        _canvas.CellPressed += OnCanvasCell;
        _canvas.Hover += UpdateInfo;
        _canvas.Released += EndStroke;
        _canvas.TakesFocus = true;
        _canvas.KeyDown += OnKeyDown;

        _mode.SelectionChanged += (_, _) =>
        {
            var mode = (BitmapMode)Math.Max(0, _mode.SelectedIndex);
            if (!_updating && mode != _bitmap.Mode)
            {
                Edit(b => b.ChangeMode(mode));
            }
        };
        _background.SelectionChanged += (_, _) =>
        {
            if (!_updating && _background.SelectedIndex >= 0 && _background.SelectedIndex != _bitmap.BackgroundColor)
            {
                Edit(b => b.BackgroundColor = (byte)_background.SelectedIndex);
            }
        };
        _borderColour.SelectionChanged += (_, _) =>
        {
            if (!_updating && _borderColour.SelectedIndex >= 0 && _borderColour.SelectedIndex != _bitmap.BorderColor)
            {
                Edit(b => b.BorderColor = (byte)_borderColour.SelectedIndex);
            }
        };
        _address.SelectionChanged += (_, _) =>
        {
            if (!_updating && _address.SelectedItem is string a)
            {
                var value = a == Addresses[0] ? null : a;
                if (value != _bitmap.Address)
                {
                    Edit(b => b.Address = value);
                }
            }
        };
        _timing.SelectionChanged += (_, _) =>
        {
            if (!_updating && _timing.SelectedIndex >= 0 && (VideoTiming)_timing.SelectedIndex != _bitmap.Timing)
            {
                Edit(b => b.Timing = (VideoTiming)_timing.SelectedIndex);
            }
        };
        _zoom.SelectionChanged += (_, _) =>
        {
            _canvas.Zoom = _zoom.SelectedIndex + 1;
            _border.Padding = new Thickness(12 * _canvas.Zoom);
            _canvas.InvalidateMeasure();
            _canvas.InvalidateVisual();
        };
        _grid.IsCheckedChanged += (_, _) =>
        {
            _canvas.ShowGrid = _grid.IsChecked == true;
            _canvas.InvalidateVisual();
        };

        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Z, KeyModifiers.Control), Command = new RelayCommand(Undo) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Y, KeyModifiers.Control), Command = new RelayCommand(Redo) });
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.Key is < Key.D0 or > Key.D9)
        {
            return;
        }

        SetColour(e.Key - Key.D0 + (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 8 : 0));
        e.Handled = true;
    }

    internal void SetColour(int colour)
    {
        _colour = Math.Clamp(colour, 0, 15);
        _palette.Highlight = (_colour % 8, _colour / 8);
        _palette.InvalidateVisual();
        UpdateInfo(null);
    }

    internal BitmapTool Tool
    {
        get => _fillTool.IsChecked == true ? BitmapTool.Fill : _recolourTool.IsChecked == true ? BitmapTool.Recolour : BitmapTool.Pen;
        set
        {
            _penTool.IsChecked = value == BitmapTool.Pen;
            _fillTool.IsChecked = value == BitmapTool.Fill;
            _recolourTool.IsChecked = value == BitmapTool.Recolour;
        }
    }

    // ----- Painting -----

    private void OnCanvasCell((int X, int Y) pixel, bool right, bool start)
    {
        if (right)
        {
            SetColour(_bitmap.GetColor(pixel.X, pixel.Y));
            return;
        }

        if (start)
        {
            PushUndo();
            _strokeChanged = false;
            _clashes = 0;
        }

        var colour = (byte)_colour;
        var locked = _lockColours.IsChecked == true;
        if (_bitmap.InFliBug(pixel.X))
        {
            _info.Text = "The leftmost 3 columns of an FLI picture show light grey on a real C64 (the FLI bug), so they can't be painted.";
            return;
        }

        switch (Tool)
        {
            case BitmapTool.Pen:
                bool changed;
                if (locked)
                {
                    if (!_bitmap.PaintLocked(pixel.X, pixel.Y, colour, out changed))
                    {
                        _info.Text = $"Lock cell colours: {C64Palette.Names[colour]} isn't in this cell, so it wasn't painted. Pick one of the cell's colours (right click).";
                    }
                }
                else if (_bitmap.Paint(pixel.X, pixel.Y, colour, out changed))
                {
                    _clashes++;
                }

                if (changed)
                {
                    _strokeChanged = true;
                    SetDirty(true);
                    RedrawCell(_bitmap.CellOf(pixel.X, pixel.Y));
                }

                break;

            case BitmapTool.Fill:
                if (start && _bitmap.Fill(pixel.X, pixel.Y, colour, locked) > 0)
                {
                    _strokeChanged = true;
                    SetDirty(true);
                    Redraw();
                }

                break;

            case BitmapTool.Recolour:
                var cell = _bitmap.CellOf(pixel.X, pixel.Y);
                var slot = _bitmap.GetSlot(pixel.X, pixel.Y);
                if (_bitmap.IsMulticolorLayout && slot == 0)
                {
                    _info.Text = "That pixel is the shared background ($d021): change it with Background at the top, which changes it everywhere.";
                    return;
                }

                if (_bitmap.SlotColor(cell, pixel.Y, slot) != colour)
                {
                    _bitmap.SetSlotColor(cell, pixel.Y, slot, colour);
                    _strokeChanged = true;
                    SetDirty(true);
                    RedrawCell(cell);
                }

                break;
        }

        UpdateInfo(pixel);
    }

    private void EndStroke()
    {
        if (!_strokeChanged && _undo.Count > 0 && _undo[^1] == _bitmap.ToJson())
        {
            _undo.RemoveAt(_undo.Count - 1);
        }

        if (_clashes > 0)
        {
            _info.Text = $"Colour clash in {_clashes} place(s): {RuleText()} The least-used colour was replaced.";
        }

        _strokeChanged = true;
        _clashes = 0;
    }

    // ----- Import and export -----

    private async void ImportPictureAsync()
    {
        if (await PickFile("Import a picture", ["*.png", "*.jpg", "*.jpeg", "*.bmp", "*.gif"]) is not { } path)
        {
            return;
        }

        int[] pixels;
        int w, h;
        try
        {
            pixels = DecodePicture(path, out w, out h);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException or NotSupportedException or UnauthorizedAccessException)
        {
            _info.Text = $"Could not read {Path.GetFileName(path)}: {ex.Message}";
            return;
        }

        _info.Text = $"Converting {Path.GetFileName(path)}...";
        var options = ConvertOptionsFromUi();
        var converted = await Task.Run(() => BitmapConverter.Convert(pixels, w, h, options));
        Dispatcher.UIThread.Post(() => ApplyConverted(converted, Path.GetFileName(path)));
    }

    internal ConvertOptions ConvertOptionsFromUi() => new()
    {
        Mode = _bitmap.Mode,
        Dither = (DitherMode)Math.Max(0, _dither.SelectedIndex),
        Fit = (FitMode)Math.Max(0, _fit.SelectedIndex),
        Background = _convertBackground.SelectedIndex > 0 ? (byte)(_convertBackground.SelectedIndex - 1) : null,
    };

    /// <summary>Converts raw 0xRRGGBB pixels with the current options, as Import picture does.</summary>
    internal void ImportPixels(int[] pixels, int width, int height, string name) =>
        ApplyConverted(BitmapConverter.Convert(pixels, width, height, ConvertOptionsFromUi()), name);

    private void ApplyConverted(C64Bitmap converted, string name)
    {
        Edit(b =>
        {
            converted.Bitmap.CopyTo(b.Bitmap, 0);
            converted.Screen.CopyTo(b.Screen, 0);
            converted.ColorRam.CopyTo(b.ColorRam, 0);
            if (converted.FliScreens is { } screens)
            {
                b.FliScreens = (byte[])screens.Clone();
            }

            b.BackgroundColor = converted.BackgroundColor;
        });
        _info.Text = string.Create(CultureInfo.InvariantCulture,
            $"Converted {name}.{(_bitmap.IsMulticolorLayout ? $" Background: {C64Palette.Names[_bitmap.BackgroundColor]}." : string.Empty)} Fix stray cells with Recolour cell.");
    }

    /// <summary>Reads a PNG, JPG or BMP as 0xRRGGBB pixels on black.</summary>
    private static int[] DecodePicture(string path, out int width, out int height)
    {
        using var source = new Avalonia.Media.Imaging.Bitmap(path);
        width = source.PixelSize.Width;
        height = source.PixelSize.Height;
        var pixels = new int[width * height];
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            source.CopyPixels(new PixelRect(0, 0, width, height), handle.AddrOfPinnedObject(), pixels.Length * 4, width * 4);
        }
        finally
        {
            handle.Free();
        }

        var rgba = source.Format == PixelFormat.Rgba8888;
        var premultiplied = source.AlphaFormat != AlphaFormat.Unpremul;
        for (var i = 0; i < pixels.Length; i++)
        {
            var p = pixels[i];
            int a = (p >> 24) & 255, c0 = (p >> 16) & 255, c1 = (p >> 8) & 255, c2 = p & 255;

            // Little-endian Bgra8888 reads as 0xAARRGGBB; Rgba8888 as 0xAABBGGRR.
            var (r, g, b) = rgba ? (c2, c1, c0) : (c0, c1, c2);
            if (!premultiplied)
            {
                r = r * a / 255;
                g = g * a / 255;
                b = b * a / 255;
            }

            pixels[i] = (r << 16) | (g << 8) | b;
        }

        return pixels;
    }

    private async void ImportC64Async()
    {
        if (await PickFile("Import a Koala or Art Studio picture", ["*.kla", "*.koa", "*.art", "*.aas", "*.hpi", "*.prg"]) is { } path)
        {
            ImportC64File(path);
        }
    }

    internal void ImportC64File(string path)
    {
        try
        {
            var loaded = C64Bitmap.FromC64File(File.ReadAllBytes(path));
            Edit(b =>
            {
                b.Mode = loaded.Mode;
                b.FliScreens = null;
                loaded.Bitmap.CopyTo(b.Bitmap, 0);
                loaded.Screen.CopyTo(b.Screen, 0);
                loaded.ColorRam.CopyTo(b.ColorRam, 0);
                b.BackgroundColor = loaded.BackgroundColor;
                if (loaded.Mode == BitmapMode.Hires)
                {
                    b.BorderColor = loaded.BorderColor;
                }
            });
            _info.Text = $"Imported {Path.GetFileName(path)} ({(loaded.Mode == BitmapMode.Hires ? "hires" : "multicolour")}).";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _info.Text = $"Could not import {Path.GetFileName(path)}: {ex.Message}";
        }
    }

    private async void ExportC64Async()
    {
        if (TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        if (_bitmap.IsFli)
        {
            _info.Text = "Koala and Art Studio can't hold FLI pictures. Switch the mode to multicolour or hires first (the picture is repainted).";
            return;
        }

        var koala = _bitmap.Mode == BitmapMode.Multicolor;
        var name = Path.GetFileName(FilePath)[..^C64Bitmap.Extension.Length];
        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = koala ? "Export as Koala Painter" : "Export as Art Studio",
            SuggestedFileName = name + (koala ? ".kla" : ".art"),
            FileTypeChoices = [new FilePickerFileType(koala ? "Koala Painter" : "Art Studio") { Patterns = [koala ? "*.kla" : "*.art"] }],
        });
        if (file?.TryGetLocalPath() is not { } path)
        {
            return;
        }

        try
        {
            File.WriteAllBytes(path, koala ? _bitmap.ToKoala() : _bitmap.ToArtStudio());
            _info.Text = $"Exported {Path.GetFileName(path)}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _info.Text = $"Could not export: {ex.Message}";
        }
    }

    private async Task<string?> PickFile(string title, string[] patterns)
    {
        if (TopLevel.GetTopLevel(this) is not { } top)
        {
            return null;
        }

        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            FileTypeFilter =
            [
                new FilePickerFileType("Pictures") { Patterns = patterns },
                new FilePickerFileType("All files") { Patterns = ["*"] },
            ],
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    // ----- Test hooks -----

    internal void PaintForTest(int x, int y)
    {
        OnCanvasCell((x, y), false, true);
        EndStroke();
    }

    internal void PickForTest(int x, int y) => OnCanvasCell((x, y), true, true);

    internal bool LockColoursForTest
    {
        set => _lockColours.IsChecked = value;
    }

    internal void SetModeForTest(BitmapMode mode) => _mode.SelectedIndex = (int)mode;

    internal void SetDitherForTest(DitherMode dither) => _dither.SelectedIndex = (int)dither;

    internal int Pixel(int x, int y) => _image?.Pixels[(y * _image.Width) + x] ?? 0;

    internal string InfoText => _info.Text ?? string.Empty;

    // ----- Rendering -----

    private void Redraw()
    {
        _image ??= new PixelImage(320, 200);
        for (var cell = 0; cell < C64Bitmap.Cells; cell++)
        {
            DrawCell(cell);
        }

        _image.Flush();
        _canvas.Image = _image;
        _canvas.CellWidth = _bitmap.IsMulticolorLayout ? 2 : 1;
        _canvas.CellHeight = 1;
        _border.Background = CharDrawing.Brush(_bitmap.BorderColor);
        _canvas.InvalidateMeasure();
        _canvas.InvalidateVisual();
    }

    private void RedrawCell(int cell)
    {
        DrawCell(cell);
        _image?.Flush();
        _canvas.InvalidateVisual();
    }

    private void DrawCell(int cell)
    {
        if (_image is null)
        {
            return;
        }

        var cw = _bitmap.CellWidth;
        var px = cell % C64Bitmap.Columns * 8;
        var py = cell / C64Bitmap.Columns * 8;
        var scale = 8 / cw;
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 8; x++)
            {
                _image.Set(px + x, py + y, _bitmap.GetColor((px / scale) + (x / scale), py + y));
            }
        }
    }

    private void DrawPalette()
    {
        _paletteImage = new PixelImage(160, 40);
        for (var i = 0; i < 16; i++)
        {
            for (var y = 0; y < 20; y++)
            {
                for (var x = 0; x < 20; x++)
                {
                    _paletteImage.Set((i % 8 * 20) + x, (i / 8 * 20) + y, (byte)i);
                }
            }
        }

        _paletteImage.Flush();
        _palette.Image = _paletteImage;
        _palette.InvalidateMeasure();
        SetColour(_colour);
    }

    // ----- State -----

    private void LoadFields()
    {
        _updating = true;
        _mode.SelectedIndex = (int)_bitmap.Mode;
        _background.SelectedIndex = _bitmap.BackgroundColor;
        _borderColour.SelectedIndex = _bitmap.BorderColor;
        _address.SelectedItem = Addresses.FirstOrDefault(a => C64Bitmap.TryParseBitmapAddress(a, out var v)
            && C64Bitmap.TryParseBitmapAddress(_bitmap.Address, out var current) && v == current) ?? Addresses[0];
        _backgroundPanel.IsVisible = _bitmap.IsMulticolorLayout;
        if (_addressPanel is not null)
        {
            _addressPanel.IsVisible = !_bitmap.IsFli;
        }

        _timing.SelectedIndex = (int)_bitmap.Timing;
        if (_timingPanel is not null)
        {
            _timingPanel.IsVisible = _bitmap.IsFli;
        }
        _updating = false;
    }

    private void UpdateInfo((int X, int Y)? pixel)
    {
        var cell = pixel is { } p && p.X >= 0 && p.Y >= 0 && p.X < _bitmap.Width && p.Y < _bitmap.Height ? _bitmap.CellOf(p.X, p.Y) : -1;
        _cellColours.Children.Clear();
        if (cell >= 0)
        {
            var y = pixel!.Value.Y;
            var use = _bitmap.SlotUse(cell, y);
            _cellTitle.Text = _bitmap.IsFli
                ? string.Create(CultureInfo.InvariantCulture, $"Cell {cell % C64Bitmap.Columns}, {cell / C64Bitmap.Columns}, line {y & 7} (FLI screen {C64Bitmap.FliScreenOf(y)})")
                : string.Create(CultureInfo.InvariantCulture, $"Cell {cell % C64Bitmap.Columns}, {cell / C64Bitmap.Columns}");
            for (var s = 0; s < _bitmap.SlotCount; s++)
            {
                var colour = _bitmap.SlotColor(cell, y, s);
                var swatch = new Border
                {
                    Width = 22,
                    Height = 22,
                    Background = CharDrawing.Brush(colour),
                    BorderBrush = Brushes.Gray,
                    BorderThickness = new Thickness(1),
                };
                ToolTip.SetTip(swatch, string.Create(CultureInfo.InvariantCulture, $"{SlotName(s)}: {C64Palette.Names[colour]}, {use[s]} pixels"));
                _cellColours.Children.Add(swatch);
            }
        }
        else if (string.IsNullOrEmpty(_cellTitle.Text))
        {
            _cellTitle.Text = "Cell colours (hover the picture)";
        }

        var where = pixel is { } q && cell >= 0
            ? string.Create(CultureInfo.InvariantCulture, $"Pixel {q.X}, {q.Y}, cell {cell % C64Bitmap.Columns}, {cell / C64Bitmap.Columns}: {C64Palette.Names[_bitmap.GetColor(q.X, q.Y)]}.   ")
            : string.Empty;
        _info.Text = $"{where}Pen {_colour} {C64Palette.Names[_colour]}. {RuleText()}";
    }

    private string RuleText() => _bitmap.Mode switch
    {
        BitmapMode.Hires => "Hires: 2 colours per 8x8 cell.",
        BitmapMode.Multicolor => "Multicolour: 3 colours per 4x8 cell plus the shared background.",
        BitmapMode.Fli => "FLI: 2 colours per 4x1 strip, 1 per 4x8 cell (colour RAM), plus the shared background.",
        _ => "AFLI: 2 colours per 8x1 strip.",
    };

    private string SlotName(int slot) => !_bitmap.IsMulticolorLayout
        ? slot == 0 ? "Bit 0 (screen RAM low nibble)" : "Bit 1 (screen RAM high nibble)"
        : slot switch
        {
            0 => "00 background ($d021)",
            1 => "01 (screen RAM high nibble)",
            2 => "10 (screen RAM low nibble)",
            _ => "11 (colour RAM)",
        };

    private void Edit(Action<C64Bitmap> change)
    {
        PushUndo();
        change(_bitmap);
        SetDirty(true);
        LoadFields();
        Redraw();
    }

    private void PushUndo()
    {
        _undo.Add(_bitmap.ToJson());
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

        to.Add(_bitmap.ToJson());
        var json = from[^1];
        from.RemoveAt(from.Count - 1);
        _bitmap = C64Bitmap.FromJson(json);
        SetDirty(true);
        LoadFields();
        Redraw();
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
