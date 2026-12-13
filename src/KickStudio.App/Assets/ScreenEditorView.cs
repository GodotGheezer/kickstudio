using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using KickStudio.App.Views;
using KickStudio.Core.Assets;

namespace KickStudio.App.Assets;

public enum ScreenTool
{
    Draw,
    Colour,
    Fill,
    Line,
    Box,
    FilledBox,
    Text,
    Select,
}

/// <summary>
/// The PETSCII screen editor for one <c>.screen.json</c> file: draw chars and colours on a 40x25 screen,
/// type text, draw lines and boxes, and copy and paste parts.
/// </summary>
public sealed class ScreenEditorView : UserControl, IAssetEditor
{
    private const int UndoLimit = 200;
    private const string RomUpperItem = "(C64 ROM, upper case)";
    private const string RomLowerItem = "(C64 ROM, lower case)";

    private static readonly (ScreenTool Tool, string Name, string Tip)[] Tools =
    [
        (ScreenTool.Draw, "Draw", "Paint the char in the colour (D)"),
        (ScreenTool.Colour, "Colour", "Paint only the colour, keeping the chars (C)"),
        (ScreenTool.Fill, "Fill", "Flood fill an area of the same char and colour (F)"),
        (ScreenTool.Line, "Line", "Drag a straight line (L)"),
        (ScreenTool.Box, "Box", "Drag a rectangle outline (B)"),
        (ScreenTool.FilledBox, "Filled box", "Drag a filled rectangle"),
        (ScreenTool.Text, "Text", "Click, then type. Enter goes to the next line, Esc stops typing (T)"),
        (ScreenTool.Select, "Select", "Drag a rectangle to copy (Ctrl+C); Ctrl+V pastes at the selection or cursor (S)"),
    ];

    private readonly Func<string, CharSet?> _loadCharset;
    private readonly Func<IEnumerable<string>> _listCharsets;
    private readonly Func<bool, CharSet?> _romFont;
    private readonly CharGrid _chars = new();
    private readonly CellImageControl _colours = new() { Zoom = 1, ShowGrid = false, CellWidth = 20, CellHeight = 20 };
    private readonly CellImageControl _canvas = new() { Zoom = 2, ShowGrid = false, TakesFocus = true };
    private readonly Border _border = new() { Padding = new Thickness(24), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly ComboBox _charset = new() { Width = 220 };
    private readonly ComboBox _borderColour = ColourBox();
    private readonly ComboBox _backgroundColour = ColourBox();
    private readonly NumericUpDown _width = Number(1, PetsciiScreen.MaxSide, 110);
    private readonly NumericUpDown _height = Number(1, PetsciiScreen.MaxSide, 110);
    private readonly TextBox _address = new() { Width = 90, PlaceholderText = "any" };
    private readonly ComboBox _zoom = new() { ItemsSource = new[] { "1x", "2x", "3x", "4x" }, SelectedIndex = 1, Width = 70 };
    private readonly CheckBox _grid = new() { Content = "Grid" };
    private readonly CheckBox _reverse = new() { Content = "RVS" };
    private readonly RadioButton[] _toolButtons;
    private readonly TextBlock _penTitle = new() { FontWeight = FontWeight.SemiBold };
    private readonly TextBlock _info = new() { Opacity = 0.75, Margin = new Thickness(8, 4) };
    private readonly List<string> _undo = [];
    private readonly List<string> _redo = [];
    private PetsciiScreen _screen;
    private CharSet _set = new();
    private PixelImage? _image;
    private PixelImage? _colourImage;
    private PetsciiScreen? _clipboard;
    private ScreenTool _tool = ScreenTool.Draw;
    private int _colour = 14;
    private (int X, int Y)? _cursor;
    private (int X, int Y) _dragStart;
    private byte[]? _shapeChars;
    private byte[]? _shapeColors;
    private (int X0, int Y0, int X1, int Y1)? _selection;
    private bool _updating;
    private bool _strokeChanged;

    /// <param name="loadCharset">Gets a charset by full path: the open editor's copy if there is one, else the file.</param>
    /// <param name="listCharsets">Full paths of the project's charsets.</param>
    /// <param name="romFont">The C64 ROM font (true for the lower case half), or null if it can't be found.</param>
    public ScreenEditorView(string path, Func<string, CharSet?> loadCharset, Func<IEnumerable<string>> listCharsets, Func<bool, CharSet?> romFont)
    {
        FilePath = path;
        _loadCharset = loadCharset;
        _listCharsets = listCharsets;
        _romFont = romFont;
        _screen = File.Exists(path) ? PetsciiScreen.Load(path) : PetsciiScreen.CreateDefault();
        _toolButtons = Tools.Select(t =>
        {
            var b = new RadioButton { Content = t.Name, GroupName = "screentool", IsChecked = t.Tool == ScreenTool.Draw };
            ToolTip.SetTip(b, t.Tip);
            b.IsCheckedChanged += (_, _) =>
            {
                if (b.IsChecked == true)
                {
                    SetTool(t.Tool);
                }
            };
            return b;
        }).ToArray();
        _chars.Selected = 160; // a solid block: the usual PETSCII pen
        Content = BuildLayout();
        Wire();
        ReloadCharset();
        LoadFields();
        DrawColours();
        Redraw();
        UpdateInfo(null);
    }

    public string FilePath { get; }

    public bool IsDirty { get; private set; }

    public PetsciiScreen Screen => _screen;

    public ScreenTool Tool => _tool;

    public int Colour => _colour;

    public int SelectedChar => _chars.Selected;

    public event Action? DirtyChanged;

    public void Save()
    {
        _screen.Save(FilePath);
        SetDirty(false);
    }

    /// <summary>Picks up changes to the charset, such as edits in its own editor, when this editor is shown again.</summary>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        FillCharsetList();
        ReloadCharset();
        Redraw();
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

        Add(top, Labelled("Charset", _charset));
        Add(top, Labelled("Border", _borderColour));
        Add(top, Labelled("Background", _backgroundColour));
        Add(top, Labelled("Size", _width));
        Add(top, Labelled("x", _height));
        Add(top, Labelled("Address", _address));
        ToolTip.SetTip(_charset, "The ROM fonts need no charset in memory. Lower case is the C64's second font: switch with $d018 = $17.");
        ToolTip.SetTip(_width, "40x25 is one C64 screen. Other sizes export the data but no show macro.");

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
        Action("Copy", "Ctrl+C: copy the selection (Select tool)", CopySelection);
        Action("Paste", "Ctrl+V: paste at the selection or text cursor", Paste);
        Action("Clear", "Fill the screen with spaces in the current colour", () => Edit(s => s.Clear(32, (byte)_colour)));
        Action("◀", "Scroll the screen left (wraps around)", () => Edit(s => s.Scroll(-1, 0)));
        Action("▶", "Scroll the screen right", () => Edit(s => s.Scroll(1, 0)));
        Action("▲", "Scroll the screen up", () => Edit(s => s.Scroll(0, -1)));
        Action("▼", "Scroll the screen down", () => Edit(s => s.Scroll(0, 1)));
        Action("Import...", "Load a PETSCII editor .c file, or a raw 1000/2000-byte screen dump (.bin or .prg)", ImportAsync);
        actions.Children.Add(Labelled("Zoom", _zoom));
        _grid.Margin = new Thickness(12, 0, 0, 4);
        actions.Children.Add(_grid);

        var toolPanel = new WrapPanel { Margin = new Thickness(8, 0, 8, 4) };
        toolPanel.Children.Add(new TextBlock { Text = "Tool", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        foreach (var b in _toolButtons)
        {
            b.Margin = new Thickness(0, 0, 10, 0);
            toolPanel.Children.Add(b);
        }

        ToolTip.SetTip(_reverse, "Reverse: places char + 128. In the ROM fonts that is the same char in inverse video.");
        toolPanel.Children.Add(_reverse);

        var left = new StackPanel { Margin = new Thickness(8, 4), Spacing = 4 };
        left.Children.Add(_penTitle);
        left.Children.Add(new Border { Child = _chars, HorizontalAlignment = HorizontalAlignment.Left });
        left.Children.Add(new TextBlock { Text = "Colour", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 6, 0, 0) });
        left.Children.Add(new Border { Child = _colours, HorizontalAlignment = HorizontalAlignment.Left });
        left.Children.Add(new TextBlock
        {
            Text = "Left click draws, right click picks the char and colour under the mouse. Keys 0-9 pick colours 0-9 when not typing.",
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
        DockPanel.SetDock(toolPanel, Dock.Top);
        DockPanel.SetDock(_info, Dock.Bottom);
        DockPanel.SetDock(leftScroll, Dock.Left);
        root.Children.Add(top);
        root.Children.Add(actions);
        root.Children.Add(toolPanel);
        root.Children.Add(_info);
        root.Children.Add(leftScroll);
        root.Children.Add(canvasScroll);
        return root;
    }

    private static NumericUpDown Number(int min, int max, double width) =>
        new() { Minimum = min, Maximum = max, Increment = 1, FormatString = "0", Width = width };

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
        _chars.SelectedChanged += _ => UpdatePen();
        _colours.CellPressed += (cell, _, _) => SetColour((cell.Y * 8) + cell.X);
        _canvas.CellPressed += OnCanvasCell;
        _canvas.Hover += UpdateInfo;
        _canvas.Released += EndStroke;
        _canvas.KeyDown += OnCanvasKeyDown;
        _canvas.TextInput += OnCanvasTextInput;

        _charset.SelectionChanged += (_, _) =>
        {
            if (_updating || _charset.SelectedItem is not string item)
            {
                return;
            }

            var charset = item is RomUpperItem or RomLowerItem ? null : item;
            var rom = item == RomLowerItem ? RomCharset.Lower : RomCharset.Upper;
            if (charset != _screen.Charset || (charset is null && rom != _screen.RomFont))
            {
                Edit(s =>
                {
                    s.Charset = charset;
                    s.RomFont = rom;
                });
            }
        };
        _borderColour.SelectionChanged += (_, _) =>
        {
            if (!_updating && _borderColour.SelectedIndex >= 0 && _borderColour.SelectedIndex != _screen.BorderColor)
            {
                Edit(s => s.BorderColor = (byte)_borderColour.SelectedIndex);
            }
        };
        _backgroundColour.SelectionChanged += (_, _) =>
        {
            if (!_updating && _backgroundColour.SelectedIndex >= 0 && _backgroundColour.SelectedIndex != _screen.BackgroundColor)
            {
                Edit(s => s.BackgroundColor = (byte)_backgroundColour.SelectedIndex);
            }
        };
        _width.ValueChanged += (_, _) => ApplySize();
        _height.ValueChanged += (_, _) => ApplySize();
        _address.LostFocus += (_, _) => ApplyAddress();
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
        _reverse.IsCheckedChanged += (_, _) => UpdatePen();

        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Z, KeyModifiers.Control), Command = new RelayCommand(Undo) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Y, KeyModifiers.Control), Command = new RelayCommand(Redo) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.C, KeyModifiers.Control), Command = new RelayCommand(CopySelection) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.V, KeyModifiers.Control), Command = new RelayCommand(Paste) });
    }

    private void SetTool(ScreenTool tool)
    {
        _tool = tool;
        for (var i = 0; i < Tools.Length; i++)
        {
            if (Tools[i].Tool == tool && _toolButtons[i].IsChecked != true)
            {
                _toolButtons[i].IsChecked = true;
            }
        }

        if (tool != ScreenTool.Select)
        {
            _selection = null;
            _canvas.Region = null;
        }

        if (tool != ScreenTool.Text)
        {
            _cursor = null;
            _canvas.Highlight = null;
        }

        _canvas.InvalidateVisual();
        UpdateInfo(null);
    }

    internal void SetColour(int colour)
    {
        _colour = Math.Clamp(colour, 0, 15);
        _colours.Highlight = (_colour % 8, _colour / 8);
        _colours.InvalidateVisual();
        UpdatePen();
    }

    private void ApplySize()
    {
        var w = (int)(_width.Value ?? _screen.Width);
        var h = (int)(_height.Value ?? _screen.Height);
        if (!_updating && (w != _screen.Width || h != _screen.Height))
        {
            Edit(s => s.Resize(w, h));
        }
    }

    private void ApplyAddress()
    {
        var text = string.IsNullOrWhiteSpace(_address.Text) ? null : _address.Text.Trim();
        if (text == _screen.Address)
        {
            return;
        }

        if (text is not null && !AssetNames.TryParseAddress(text, out _))
        {
            _info.Text = $"\"{text}\" is not an address. Use something like $4000, or leave it empty.";
            _address.Text = _screen.Address;
            return;
        }

        Edit(s => s.Address = text);
    }

    // ----- Drawing on the screen -----

    /// <summary>The screen code the pen places: the selected char, plus 128 with RVS on.</summary>
    private byte PenChar => (byte)(_reverse.IsChecked == true ? _chars.Selected ^ 128 : _chars.Selected);

    private byte? ToolChar => _tool == ScreenTool.Colour ? null : PenChar;

    private void OnCanvasCell((int X, int Y) cell, bool right, bool start)
    {
        if (right)
        {
            PickFrom(cell.X, cell.Y);
            return;
        }

        switch (_tool)
        {
            case ScreenTool.Draw:
            case ScreenTool.Colour:
                if (start)
                {
                    PushUndo();
                    _strokeChanged = false;
                }

                if (_screen.Set(cell.X, cell.Y, ToolChar, (byte)_colour))
                {
                    _strokeChanged = true;
                    SetDirty(true);
                    DrawCell(cell.X, cell.Y);
                    _image?.Flush();
                    _canvas.InvalidateVisual();
                }

                break;

            case ScreenTool.Fill:
                if (start)
                {
                    PushUndo();
                    _strokeChanged = _screen.Fill(cell.X, cell.Y, PenChar, (byte)_colour) > 0;
                    if (_strokeChanged)
                    {
                        SetDirty(true);
                        Redraw();
                    }
                }

                break;

            case ScreenTool.Line:
            case ScreenTool.Box:
            case ScreenTool.FilledBox:
                if (start)
                {
                    PushUndo();
                    _dragStart = cell;
                    _shapeChars = (byte[])_screen.Chars.Clone();
                    _shapeColors = (byte[])_screen.Colors.Clone();
                }

                DrawShape(cell);
                break;

            case ScreenTool.Text:
                _cursor = cell;
                _canvas.Highlight = cell;
                _canvas.InvalidateVisual();
                break;

            case ScreenTool.Select:
                if (start)
                {
                    _dragStart = cell;
                }

                _selection = (_dragStart.X, _dragStart.Y, cell.X, cell.Y);
                _canvas.Region = _selection;
                _canvas.InvalidateVisual();
                break;
        }

        UpdateInfo(cell);
    }

    /// <summary>Puts the screen back as it was when the drag started, then draws the shape to the current cell.</summary>
    private void DrawShape((int X, int Y) end)
    {
        if (_shapeChars is null || _shapeColors is null)
        {
            return;
        }

        _shapeChars.CopyTo(_screen.Chars, 0);
        _shapeColors.CopyTo(_screen.Colors, 0);
        if (_tool == ScreenTool.Line)
        {
            _screen.Line(_dragStart.X, _dragStart.Y, end.X, end.Y, PenChar, (byte)_colour);
        }
        else
        {
            _screen.Box(_dragStart.X, _dragStart.Y, end.X, end.Y, PenChar, (byte)_colour, _tool == ScreenTool.FilledBox);
        }

        _strokeChanged = !_screen.Chars.AsSpan().SequenceEqual(_shapeChars) || !_screen.Colors.AsSpan().SequenceEqual(_shapeColors);
        SetDirty(true);
        Redraw();
    }

    private void PickFrom(int x, int y)
    {
        var code = _screen.GetChar(x, y);
        _reverse.IsChecked = false;
        _chars.Selected = Math.Min(code, _set.Count - 1);
        _chars.InvalidateVisual();
        SetColour(_screen.GetColor(x, y));
    }

    /// <summary>Drops the undo step of a press that changed nothing.</summary>
    private void EndStroke()
    {
        _shapeChars = null;
        _shapeColors = null;
        if (!_strokeChanged && _undo.Count > 0 && _undo[^1] == _screen.ToJson())
        {
            _undo.RemoveAt(_undo.Count - 1);
        }

        _strokeChanged = true;
    }

    // ----- Typing -----

    private void OnCanvasTextInput(object? sender, TextInputEventArgs e)
    {
        if (_tool != ScreenTool.Text || _cursor is null || string.IsNullOrEmpty(e.Text))
        {
            return;
        }

        TypeText(e.Text);
        e.Handled = true;
    }

    /// <summary>Types text at the cursor in the current colour, moving right and wrapping at the edge.</summary>
    internal void TypeText(string text)
    {
        if (_cursor is null)
        {
            return;
        }

        var lower = _screen.Charset is null && _screen.RomFont == RomCharset.Lower;
        PushUndo();
        var changed = false;
        foreach (var c in text)
        {
            if (c == '\n')
            {
                NewLine();
                continue;
            }

            if (PetsciiScreen.ScreenCode(c, lower) is not { } code || _cursor is not { } at)
            {
                continue;
            }

            if (_reverse.IsChecked == true)
            {
                code ^= 128;
            }

            changed |= _screen.Set(at.X, at.Y, code, (byte)_colour);
            MoveCursor(1, 0, wrap: true);
        }

        FinishTyping(changed);
    }

    private void OnCanvasKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            return;
        }

        if (_tool == ScreenTool.Text && _cursor is { } at)
        {
            switch (e.Key)
            {
                case Key.Left: MoveCursor(-1, 0, wrap: false); break;
                case Key.Right: MoveCursor(1, 0, wrap: false); break;
                case Key.Up: MoveCursor(0, -1, wrap: false); break;
                case Key.Down: MoveCursor(0, 1, wrap: false); break;
                case Key.Enter: NewLine(); break;
                case Key.Home: _cursor = (0, at.Y); break;
                case Key.Escape:
                    _cursor = null;
                    break;
                case Key.Back:
                    PushUndo();
                    MoveCursor(-1, 0, wrap: true);
                    FinishTyping(_cursor is { } b && _screen.Set(b.X, b.Y, 32, (byte)_colour));
                    break;
                case Key.Delete:
                    PushUndo();
                    FinishTyping(_screen.Set(at.X, at.Y, 32, (byte)_colour));
                    break;
                default:
                    return;
            }

            _canvas.Highlight = _cursor;
            _canvas.InvalidateVisual();
            e.Handled = true;
            return;
        }

        // Shortcuts when not typing.
        if (e.Key is >= Key.D0 and <= Key.D9)
        {
            SetColour(e.Key - Key.D0 + (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 8 : 0));
        }
        else if (e.Key == Key.R)
        {
            _reverse.IsChecked = _reverse.IsChecked != true;
        }
        else if (ToolForKey(e.Key) is { } tool)
        {
            SetTool(tool);
        }
        else
        {
            return;
        }

        e.Handled = true;
    }

    private static ScreenTool? ToolForKey(Key key) => key switch
    {
        Key.D => ScreenTool.Draw,
        Key.C => ScreenTool.Colour,
        Key.F => ScreenTool.Fill,
        Key.L => ScreenTool.Line,
        Key.B => ScreenTool.Box,
        Key.T => ScreenTool.Text,
        Key.S => ScreenTool.Select,
        _ => null,
    };

    private void MoveCursor(int dx, int dy, bool wrap)
    {
        if (_cursor is not { } at)
        {
            return;
        }

        var x = at.X + dx;
        var y = at.Y + dy;
        if (wrap && x >= _screen.Width)
        {
            x = 0;
            y++;
        }
        else if (wrap && x < 0)
        {
            x = _screen.Width - 1;
            y--;
        }

        _cursor = (Math.Clamp(x, 0, _screen.Width - 1), Math.Clamp(y, 0, _screen.Height - 1));
    }

    private void NewLine()
    {
        if (_cursor is { } at)
        {
            _cursor = (0, Math.Min(at.Y + 1, _screen.Height - 1));
        }
    }

    private void FinishTyping(bool changed)
    {
        if (changed)
        {
            SetDirty(true);
            Redraw();
        }
        else if (_undo.Count > 0)
        {
            _undo.RemoveAt(_undo.Count - 1);
        }

        _canvas.Highlight = _cursor;
        _canvas.InvalidateVisual();
    }

    // ----- Copy and paste -----

    private void CopySelection()
    {
        if (_selection is not { } s)
        {
            _info.Text = "Use the Select tool to drag a rectangle first.";
            return;
        }

        _clipboard = _screen.Copy(s.X0, s.Y0, s.X1, s.Y1);
        _info.Text = string.Create(CultureInfo.InvariantCulture, $"Copied {_clipboard.Width}x{_clipboard.Height} cells. Ctrl+V pastes at the selection or the text cursor.");
    }

    private void Paste()
    {
        if (_clipboard is null)
        {
            _info.Text = "Copy something first: Select tool, drag, then Ctrl+C.";
            return;
        }

        var at = _selection is { } s ? (Math.Min(s.X0, s.X1), Math.Min(s.Y0, s.Y1)) : _cursor ?? (0, 0);
        var part = _clipboard;
        Edit(screen => screen.Paste(part, at.Item1, at.Item2));
        _selection = (at.Item1, at.Item2, Math.Min(at.Item1 + part.Width, _screen.Width) - 1, Math.Min(at.Item2 + part.Height, _screen.Height) - 1);
        _canvas.Region = _tool == ScreenTool.Select ? _selection : null;
        _canvas.InvalidateVisual();
    }

    private async void ImportAsync()
    {
        if (TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import a PETSCII screen",
            FileTypeFilter =
            [
                new FilePickerFileType("PETSCII screens") { Patterns = ["*.c", "*.bin", "*.prg", "*.raw"] },
                new FilePickerFileType("All files") { Patterns = ["*"] },
            ],
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path)
        {
            return;
        }

        ImportFile(path);
    }

    internal void ImportFile(string path)
    {
        try
        {
            var imported = PetsciiScreen.Import(path);
            Edit(s =>
            {
                s.Resize(imported.Width, imported.Height);
                imported.Chars.CopyTo(s.Chars, 0);
                imported.Colors.CopyTo(s.Colors, 0);
                if (path.EndsWith(".c", StringComparison.OrdinalIgnoreCase))
                {
                    s.BorderColor = imported.BorderColor;
                    s.BackgroundColor = imported.BackgroundColor;
                }
            });
            _info.Text = $"Imported {Path.GetFileName(path)}.";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _info.Text = $"Could not import {Path.GetFileName(path)}: {ex.Message}";
        }
    }

    // ----- Test hooks -----

    internal void SelectCharForTest(int code) => _chars.Selected = code;

    internal void SetToolForTest(ScreenTool tool) => SetTool(tool);

    internal void SetReverseForTest(bool on) => _reverse.IsChecked = on;

    internal void PressForTest(int x, int y, bool right = false)
    {
        OnCanvasCell((x, y), right, true);
        EndStroke();
    }

    internal void DragForTest(int x0, int y0, int x1, int y1)
    {
        OnCanvasCell((x0, y0), false, true);
        OnCanvasCell((x1, y1), false, false);
        EndStroke();
    }

    internal void CopyForTest() => CopySelection();

    internal void PasteForTest() => Paste();

    internal int ImageWidth => _image?.Width ?? 0;

    internal int Pixel(int x, int y) => _image?.Pixels[(y * _image.Width) + x] ?? 0;

    internal IBrush? BorderBrushForTest => _border.Background;

    // ----- Charset -----

    private void FillCharsetList()
    {
        _updating = true;
        var dir = Path.GetDirectoryName(Path.GetFullPath(FilePath)) ?? string.Empty;
        var items = new List<string> { RomUpperItem, RomLowerItem };
        items.AddRange(_listCharsets().Select(p => Path.GetRelativePath(dir, p).Replace('\\', '/')).Order(StringComparer.OrdinalIgnoreCase));
        if (_screen.Charset is { } current && !items.Contains(current))
        {
            items.Add(current);
        }

        _charset.ItemsSource = items;
        _charset.SelectedItem = _screen.Charset ?? (_screen.RomFont == RomCharset.Lower ? RomLowerItem : RomUpperItem);
        _updating = false;
    }

    private void ReloadCharset()
    {
        var path = _screen.CharsetPath(FilePath);
        var source = (path is null ? null : _loadCharset(path)) ?? _romFont(_screen.RomFont == RomCharset.Lower) ?? new CharSet();

        // Share the char data, but draw with the screen's own background colour.
        _set = new CharSet
        {
            Mode = source.Mode,
            BackgroundColor = _screen.BackgroundColor,
            MultiColor1 = source.MultiColor1,
            MultiColor2 = source.MultiColor2,
            Background3 = source.Background3,
            Data = source.Data,
            Colors = source.Colors,
        };
        _chars.Set = _set;
        _chars.Selected = Math.Min(_chars.Selected, _set.Count - 1);
        _chars.InvalidateVisual();
        UpdatePen();
        if (path is not null && !File.Exists(path))
        {
            _info.Text = $"Charset {_screen.Charset} was not found; showing the ROM font.";
        }
    }

    // ----- Rendering -----

    private void Redraw()
    {
        var w = _screen.Width * 8;
        var h = _screen.Height * 8;
        if (_image is null || _image.Width != w || _image.Height != h)
        {
            _image?.Dispose();
            _image = new PixelImage(w, h);
        }

        for (var y = 0; y < _screen.Height; y++)
        {
            for (var x = 0; x < _screen.Width; x++)
            {
                DrawCell(x, y);
            }
        }

        _image.Flush();
        _canvas.Image = _image;
        _border.Background = CharDrawing.Brush(_screen.BorderColor);
        _canvas.InvalidateMeasure();
        _canvas.InvalidateVisual();
    }

    private void DrawCell(int x, int y)
    {
        if (_image is not null)
        {
            TileRender.DrawCell(_image, _set, _screen.GetChar(x, y), _screen.GetColor(x, y), x * 8, y * 8);
        }
    }

    private void DrawColours()
    {
        _colourImage = new PixelImage(160, 40);
        for (var i = 0; i < 16; i++)
        {
            for (var y = 0; y < 20; y++)
            {
                for (var x = 0; x < 20; x++)
                {
                    _colourImage.Set((i % 8 * 20) + x, (i / 8 * 20) + y, (byte)i);
                }
            }
        }

        _colourImage.Flush();
        _colours.Image = _colourImage;
        _colours.Zoom = 1.75;
        _colours.InvalidateMeasure();
        SetColour(_colour);
    }

    // ----- State -----

    private void LoadFields()
    {
        _updating = true;
        _borderColour.SelectedIndex = _screen.BorderColor;
        _backgroundColour.SelectedIndex = _screen.BackgroundColor;
        _width.Value = _screen.Width;
        _height.Value = _screen.Height;
        _address.Text = _screen.Address ?? string.Empty;
        _updating = false;
        FillCharsetList();
    }

    private void UpdatePen()
    {
        var code = PenChar;
        _penTitle.Text = string.Create(CultureInfo.InvariantCulture, $"Char ${code:X2} ({code}){(_reverse.IsChecked == true ? " reversed" : string.Empty)}");
        if (!_updating)
        {
            UpdateInfo(null);
        }
    }

    private void UpdateInfo((int X, int Y)? cell)
    {
        var where = string.Empty;
        if (cell is { } c && _screen.Contains(c.X, c.Y))
        {
            var offset = (c.Y * _screen.Width) + c.X;
            var code = _screen.GetChar(c.X, c.Y);
            where = string.Create(CultureInfo.InvariantCulture,
                $"Column {c.X}, row {c.Y} (+{offset}, ${0x0400 + offset:X4}): char ${code:X2}, colour {_screen.GetColor(c.X, c.Y)} {C64Palette.Names[_screen.GetColor(c.X, c.Y)]}.   ");
        }

        var multicolour = _set.Mode == CharSetMode.Multicolor
            ? " Multicolour charset: colours 8-15 make a cell multicolour in colour 0-7."
            : string.Empty;
        _info.Text = string.Create(CultureInfo.InvariantCulture,
            $"{where}{Tools.First(t => t.Tool == _tool).Tip}. Pen colour {_colour} {C64Palette.Names[_colour]}. {_screen.Width}x{_screen.Height}, {_screen.ByteCount} bytes.{multicolour}");
    }

    private void Edit(Action<PetsciiScreen> change)
    {
        PushUndo();
        var charset = (_screen.Charset, _screen.RomFont, _screen.BackgroundColor);
        change(_screen);
        SetDirty(true);
        LoadFields();
        if (charset != (_screen.Charset, _screen.RomFont, _screen.BackgroundColor))
        {
            ReloadCharset();
        }

        ClampMarks();
        Redraw();
    }

    /// <summary>Keeps the cursor and selection on the screen after a resize.</summary>
    private void ClampMarks()
    {
        if (_cursor is { } c)
        {
            _cursor = (Math.Min(c.X, _screen.Width - 1), Math.Min(c.Y, _screen.Height - 1));
            _canvas.Highlight = _cursor;
        }

        if (_selection is { } s)
        {
            int Cx(int v) => Math.Min(v, _screen.Width - 1);
            int Cy(int v) => Math.Min(v, _screen.Height - 1);
            _selection = (Cx(s.X0), Cy(s.Y0), Cx(s.X1), Cy(s.Y1));
            _canvas.Region = _tool == ScreenTool.Select ? _selection : null;
        }
    }

    private void PushUndo()
    {
        _undo.Add(_screen.ToJson());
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

        to.Add(_screen.ToJson());
        var json = from[^1];
        from.RemoveAt(from.Count - 1);
        _screen = PetsciiScreen.FromJson(json);
        SetDirty(true);
        LoadFields();
        ReloadCharset();
        ClampMarks();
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
