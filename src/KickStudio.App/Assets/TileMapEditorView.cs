using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using KickStudio.App.Views;
using KickStudio.Core.Assets;

namespace KickStudio.App.Assets;

/// <summary>
/// The tile map editor for one <c>.map.json</c> file: build metatiles from a charset's chars, then paint a map with them.
/// </summary>
public sealed class TileMapEditorView : UserControl, IAssetEditor
{
    private const int UndoLimit = 200;
    private const long MaxMapPixels = 16L * 1024 * 1024;
    private const string RomFontItem = "(C64 ROM font)";

    private readonly Func<string, CharSet?> _loadCharset;
    private readonly Func<IEnumerable<string>> _listCharsets;
    private readonly Func<CharSet?> _romFont;
    private readonly CharGrid _chars = new();
    private readonly CellImageControl _tileCanvas = new() { Zoom = 0, Width = 256, Height = 256, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly CellImageControl _palette = new() { Zoom = 2, ShowGrid = true };
    private readonly CellImageControl _mapCanvas = new() { Zoom = 2 };
    private readonly ComboBox _charset = new() { Width = 220 };
    private readonly NumericUpDown _tileW = Number(1, TileMap.MaxTileSide, 110);
    private readonly NumericUpDown _tileH = Number(1, TileMap.MaxTileSide, 110);
    private readonly NumericUpDown _tileCount = Number(1, TileMap.MaxTiles, 120);
    private readonly NumericUpDown _mapW = Number(1, TileMap.MaxMapSide, 125);
    private readonly NumericUpDown _mapH = Number(1, TileMap.MaxMapSide, 125);
    private readonly ComboBox _colorMode = new() { ItemsSource = new[] { "Charset colours", "Colour per cell" }, Width = 150 };
    private readonly ComboBox _layout = new() { ItemsSource = new[] { "Table per cell", "Tile by tile" }, Width = 150 };
    private readonly ComboBox _order = new() { ItemsSource = new[] { "Rows", "Columns" }, Width = 100 };
    private readonly TextBox _address = new() { Width = 90, PlaceholderText = "any" };
    private readonly ComboBox _zoom = new() { ItemsSource = new[] { "1x", "2x", "3x", "4x" }, SelectedIndex = 1, Width = 70 };
    private readonly CheckBox _grid = new() { Content = "Grid", IsChecked = true };
    private readonly ComboBox _cellColour = ColourBox();
    private readonly Control _cellColourPanel;
    private readonly ComboBox _ecmBackground = new() { ItemsSource = new[] { "0 ($d021)", "1 ($d022)", "2 ($d023)", "3 ($d024)" }, SelectedIndex = 0, Width = 110 };
    private readonly Control _ecmPanel;
    private readonly RadioButton _paintTool = new() { Content = "Paint", IsChecked = true, GroupName = "maptool" };
    private readonly RadioButton _fillTool = new() { Content = "Fill", GroupName = "maptool" };
    private readonly CheckBox[] _flags = new CheckBox[8];
    private readonly TextBlock _tileTitle = new() { FontWeight = FontWeight.SemiBold };
    private readonly TextBlock _info = new() { Opacity = 0.75, Margin = new Thickness(8, 4) };
    private readonly List<string> _undo = [];
    private readonly List<string> _redo = [];
    private TileMap _map;
    private CharSet _set = new();
    private PixelImage? _mapImage;
    private PixelImage? _paletteImage;
    private PixelImage? _tileImage;
    private Tile? _clipboard;
    private int _selectedTile;
    private bool _updating;
    private bool _strokeChanged;

    /// <param name="loadCharset">Gets a charset by full path: the open editor's copy if there is one, else the file.</param>
    /// <param name="listCharsets">Full paths of the project's charsets.</param>
    /// <param name="romFont">The C64 ROM font, used when the map has no charset, or null if it can't be found.</param>
    public TileMapEditorView(string path, Func<string, CharSet?> loadCharset, Func<IEnumerable<string>> listCharsets, Func<CharSet?> romFont)
    {
        FilePath = path;
        _loadCharset = loadCharset;
        _romFont = romFont;
        _listCharsets = listCharsets;
        _map = File.Exists(path) ? TileMap.Load(path) : TileMap.CreateDefault();
        _cellColourPanel = Labelled("Colour", _cellColour);
        _ecmPanel = Labelled("Background", _ecmBackground);
        ToolTip.SetTip(_ecmPanel, "ECM: chars placed now use this background (screen code + 64 per step).");
        _cellColour.SelectedIndex = 1;
        Content = BuildLayout();
        Wire();
        ReloadCharset();
        LoadFields();
        RebuildAll();
    }

    public string FilePath { get; }

    public bool IsDirty { get; private set; }

    public TileMap Map => _map;

    public int SelectedTile => _selectedTile;

    public int SelectedChar => _chars.Selected;

    public event Action? DirtyChanged;

    public void Save()
    {
        _map.Save(FilePath);
        SetDirty(false);
    }

    /// <summary>Picks up changes to the charset, such as edits in its own editor, when this editor is shown again.</summary>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        FillCharsetList();
        ReloadCharset();
        RebuildAll();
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
        Add(top, Labelled("Tile", _tileW));
        Add(top, Labelled("x", _tileH));
        Add(top, Labelled("Tiles", _tileCount));
        Add(top, Labelled("Map", _mapW));
        Add(top, Labelled("x", _mapH));
        Add(top, Labelled("Colours", _colorMode));
        Add(top, Labelled("Tile table", _layout));
        Add(top, Labelled("Map bytes by", _order));
        Add(top, Labelled("Address", _address));
        ToolTip.SetTip(_layout, "Table per cell: one table per tile cell, indexed by tile number (fast with lda table,x). Tile by tile: each tile's cells together.");
        ToolTip.SetTip(_order, "Columns suits sideways scrollers: each map column is together in memory.");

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
        Action("Copy tile", "Ctrl+C", CopyTile);
        Action("Paste tile", "Ctrl+V", PasteTile);
        Action("Clear tile", "Fill the selected tile with spaces", () => Edit(m => Array.Fill(m.Tiles[_selectedTile].Chars, (byte)32)));
        Action("Clear map", "Fill the whole map with tile 0", () => Edit(m => Array.Clear(m.Map)));
        actions.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(12, 0, 12, 4), Children = { _paintTool, _fillTool } });
        actions.Children.Add(Labelled("Zoom", _zoom));
        _grid.Margin = new Thickness(12, 0, 0, 4);
        actions.Children.Add(_grid);

        var flagsPanel = new WrapPanel { MaxWidth = 300 };
        for (var i = 0; i < 8; i++)
        {
            var bit = i;
            _flags[i] = new CheckBox { Content = bit.ToString(CultureInfo.InvariantCulture), Margin = new Thickness(0, 0, 6, 0), MinWidth = 0 };
            _flags[i].IsCheckedChanged += (_, _) =>
            {
                var tile = _map.Tiles[_selectedTile];
                var value = (byte)(_flags[bit].IsChecked == true ? tile.Flags | (1 << bit) : tile.Flags & ~(1 << bit));
                if (!_updating && value != tile.Flags)
                {
                    Edit(_ => tile.Flags = value);
                }
            };
            flagsPanel.Children.Add(_flags[i]);
        }

        ToolTip.SetTip(flagsPanel, "8 flag bits per tile for your game to use (solid, ladder, deadly...). Exported as NAME_tile_flags.");

        var left = new StackPanel { Margin = new Thickness(8, 4), Spacing = 4 };
        left.Children.Add(new TextBlock { Text = "1. Pick a char", FontWeight = FontWeight.SemiBold });
        left.Children.Add(new Border { Child = _chars, HorizontalAlignment = HorizontalAlignment.Left });
        left.Children.Add(_cellColourPanel);
        left.Children.Add(_ecmPanel);
        left.Children.Add(_tileTitle);
        left.Children.Add(new Border { Child = _tileCanvas, HorizontalAlignment = HorizontalAlignment.Left, Background = Brushes.Black });
        left.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new TextBlock { Text = "Flags", VerticalAlignment = VerticalAlignment.Center }, flagsPanel } });
        var leftScroll = new ScrollViewer { Content = left, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };

        var right = new DockPanel { Margin = new Thickness(4) };
        var paletteHeader = new TextBlock { Text = "3. Pick a tile, then paint the map with whole tiles (right click on the map picks a tile)", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
        var paletteScroll = new ScrollViewer { Content = _palette, MaxHeight = 160, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
        var mapScroll = new ScrollViewer
        {
            Content = new Border { Child = _mapCanvas, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top },
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Margin = new Thickness(0, 6, 0, 0),
        };
        DockPanel.SetDock(paletteHeader, Dock.Top);
        DockPanel.SetDock(paletteScroll, Dock.Top);
        right.Children.Add(paletteHeader);
        right.Children.Add(paletteScroll);
        right.Children.Add(mapScroll);

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(actions, Dock.Top);
        DockPanel.SetDock(_info, Dock.Bottom);
        DockPanel.SetDock(leftScroll, Dock.Left);
        root.Children.Add(top);
        root.Children.Add(actions);
        root.Children.Add(_info);
        root.Children.Add(leftScroll);
        root.Children.Add(right);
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
        var box = new ComboBox { Width = 190 };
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

    /// <summary>
    /// With a multicolour charset, colour RAM 8-15 makes a multicolour cell in colour 0-7, so label those entries that way.
    /// </summary>
    private void LabelColours(bool multicolor)
    {
        for (var i = 0; i < 16; i++)
        {
            if (_cellColour.Items[i] is StackPanel { Children: [Border swatch, TextBlock text] })
            {
                var shown = multicolor && i >= 8 ? i - 8 : i;
                swatch.Background = CharDrawing.Brush((byte)shown);
                text.Text = multicolor
                    ? (i < 8 ? $"{i} {C64Palette.Names[i]} (hires)" : $"{i} MC {C64Palette.Names[shown]}")
                    : $"{i} {C64Palette.Names[i]}";
            }
        }

        ToolTip.SetTip(_cellColour, multicolor
            ? "Multicolour charset: 0-7 are hires cells in that colour; 8-15 are multicolour cells whose own colour is 0-7 (the other colours come from $d021-$d023)."
            : null);
    }

    // ----- Wiring -----

    private void Wire()
    {
        _chars.SelectedChanged += _ => UpdateInfo(null);
        _tileCanvas.CellPressed += OnTileCell;
        _palette.CellPressed += (cell, _, _) => SelectTile((cell.Y * _palette.Columns) + cell.X);
        _mapCanvas.CellPressed += OnMapCell;
        _mapCanvas.Hover += UpdateInfo;
        _mapCanvas.PointerReleased += (_, _) => EndStroke();
        _tileCanvas.PointerReleased += (_, _) => EndStroke();

        _charset.SelectionChanged += (_, _) =>
        {
            if (_updating || _charset.SelectedItem is not string item)
            {
                return;
            }

            var value = item == RomFontItem ? null : item;
            if (value != _map.Charset)
            {
                Edit(m => m.Charset = value);
                ReloadCharset();
                RebuildAll();
            }
        };
        _tileW.ValueChanged += (_, _) => ApplyTileShape();
        _tileH.ValueChanged += (_, _) => ApplyTileShape();
        _tileCount.ValueChanged += (_, _) =>
        {
            var count = (int)(_tileCount.Value ?? _map.Tiles.Count);
            if (!_updating && count != _map.Tiles.Count)
            {
                Edit(m => m.ResizeTiles(count));
            }
        };
        _mapW.ValueChanged += (_, _) => ApplyMapSize();
        _mapH.ValueChanged += (_, _) => ApplyMapSize();
        _colorMode.SelectionChanged += (_, _) => SetEnum(_colorMode, (int)_map.ColorMode, m => SetColorMode((TileColorMode)_colorMode.SelectedIndex));
        _cellColour.SelectionChanged += (_, _) =>
        {
            if (!_updating && _map.ColorMode == TileColorMode.Charset)
            {
                Edit(_ => SetColorMode(TileColorMode.Cell));
                _info.Text = "Colours is now \"Colour per cell\": cells you click get this colour.";
            }
        };
        _layout.SelectionChanged += (_, _) => SetEnum(_layout, (int)_map.Layout, m => m.Layout = (TileLayout)_layout.SelectedIndex);
        _order.SelectionChanged += (_, _) => SetEnum(_order, (int)_map.Order, m => m.Order = (MapOrder)_order.SelectedIndex);
        _address.LostFocus += (_, _) => ApplyAddress();
        _zoom.SelectionChanged += (_, _) =>
        {
            _mapCanvas.Zoom = _zoom.SelectedIndex + 1;
            _mapCanvas.InvalidateMeasure();
            _mapCanvas.InvalidateVisual();
        };
        _grid.IsCheckedChanged += (_, _) =>
        {
            _mapCanvas.ShowGrid = _grid.IsChecked == true;
            _mapCanvas.InvalidateVisual();
        };

        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Z, KeyModifiers.Control), Command = new RelayCommand(Undo) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Y, KeyModifiers.Control), Command = new RelayCommand(Redo) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.C, KeyModifiers.Control), Command = new RelayCommand(CopyTile) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.V, KeyModifiers.Control), Command = new RelayCommand(PasteTile) });
    }

    private void SetEnum(ComboBox box, int current, Action<TileMap> change)
    {
        if (!_updating && box.SelectedIndex >= 0 && box.SelectedIndex != current)
        {
            Edit(change);
        }
    }

    /// <summary>Switching to per-cell colours starts each cell from the colour it shows now, so nothing changes on screen.</summary>
    private void SetColorMode(TileColorMode mode)
    {
        if (mode == TileColorMode.Cell && _map.ColorMode == TileColorMode.Charset)
        {
            for (var t = 0; t < _map.Tiles.Count; t++)
            {
                for (var k = 0; k < _map.TileSize; k++)
                {
                    _map.Tiles[t].Colors[k] = _map.CellColor(t, k, _set);
                }
            }
        }

        _map.ColorMode = mode;
    }

    private void ApplyTileShape()
    {
        var w = (int)(_tileW.Value ?? _map.TileWidth);
        var h = (int)(_tileH.Value ?? _map.TileHeight);
        if (_updating || (w == _map.TileWidth && h == _map.TileHeight))
        {
            return;
        }

        if (TooBig(_map.MapWidth, _map.MapHeight, w, h))
        {
            LoadFields();
            return;
        }

        Edit(m => m.ResizeTileShape(w, h));
    }

    private void ApplyMapSize()
    {
        var w = (int)(_mapW.Value ?? _map.MapWidth);
        var h = (int)(_mapH.Value ?? _map.MapHeight);
        if (_updating || (w == _map.MapWidth && h == _map.MapHeight))
        {
            return;
        }

        if (w * h > TileMap.MaxMapCells || TooBig(w, h, _map.TileWidth, _map.TileHeight))
        {
            _info.Text = string.Create(CultureInfo.InvariantCulture, $"A {w}x{h} map is too big: at most {TileMap.MaxMapCells} tiles, and {MaxMapPixels / (1024 * 1024)} million pixels for the preview.");
            LoadFields();
            return;
        }

        Edit(m => m.ResizeMap(w, h));
    }

    private bool TooBig(int mapW, int mapH, int tileW, int tileH)
    {
        if ((long)mapW * tileW * 8 * mapH * tileH * 8 <= MaxMapPixels)
        {
            return false;
        }

        _info.Text = $"That map would be too big to preview ({mapW}x{mapH} tiles of {tileW}x{tileH} chars). Use smaller tiles or a smaller map.";
        return true;
    }

    private void ApplyAddress()
    {
        var text = string.IsNullOrWhiteSpace(_address.Text) ? null : _address.Text.Trim();
        if (text == _map.Address)
        {
            return;
        }

        if (text is not null && !AssetNames.TryParseAddress(text, out _))
        {
            _info.Text = $"\"{text}\" is not an address. Use something like $4000, or leave it empty.";
            _address.Text = _map.Address;
            return;
        }

        Edit(m => m.Address = text);
    }

    // ----- Painting -----

    private void OnTileCell((int X, int Y) cell, bool right, bool start)
    {
        var k = (cell.Y * _map.TileWidth) + cell.X;
        var tile = _map.Tiles[_selectedTile];
        if (right)
        {
            var code = tile.Chars[k];
            if (_set.Mode == CharSetMode.Ecm)
            {
                _ecmBackground.SelectedIndex = code >> 6;
                code &= 63;
            }

            _chars.Selected = Math.Min(code, _set.Count - 1);
            _chars.InvalidateVisual();
            if (_map.ColorMode == TileColorMode.Cell)
            {
                _cellColour.SelectedIndex = tile.Colors[k] & 15;
            }

            UpdateInfo(null);
            return;
        }

        if (start)
        {
            PushUndo();
            _strokeChanged = false;
        }

        PlaceChar(_selectedTile, k);
    }

    private void PlaceChar(int tileIndex, int cell)
    {
        var tile = _map.Tiles[tileIndex];
        var code = (byte)(_set.Mode == CharSetMode.Ecm ? (_chars.Selected & 63) | (Math.Max(0, _ecmBackground.SelectedIndex) << 6) : _chars.Selected);
        var colour = (byte)Math.Max(0, _cellColour.SelectedIndex);
        var changed = tile.Chars[cell] != code || (_map.ColorMode == TileColorMode.Cell && tile.Colors[cell] != colour);
        if (!changed)
        {
            return;
        }

        tile.Chars[cell] = code;
        if (_map.ColorMode == TileColorMode.Cell)
        {
            tile.Colors[cell] = colour;
        }

        _strokeChanged = true;
        SetDirty(true);
        RedrawTile(tileIndex);
    }

    private void OnMapCell((int X, int Y) cell, bool right, bool start)
    {
        if (right)
        {
            SelectTile(_map.GetCell(cell.X, cell.Y));
            return;
        }

        if (_fillTool.IsChecked == true)
        {
            if (start)
            {
                PushUndo();
                if (_map.Fill(cell.X, cell.Y, (byte)_selectedTile) > 0)
                {
                    SetDirty(true);
                    DrawMap();
                }
                else
                {
                    _undo.RemoveAt(_undo.Count - 1);
                }
            }

            return;
        }

        if (start)
        {
            PushUndo();
            _strokeChanged = false;
        }

        PaintMapCell(cell.X, cell.Y);
    }

    private void PaintMapCell(int x, int y)
    {
        if (_map.GetCell(x, y) == _selectedTile)
        {
            return;
        }

        _map.SetCell(x, y, (byte)_selectedTile);
        _strokeChanged = true;
        SetDirty(true);
        if (_mapImage is not null)
        {
            TileRender.DrawTile(_mapImage, _map, _set, _selectedTile, x * _map.TileWidth * 8, y * _map.TileHeight * 8);
            _mapImage.Flush();
            _mapCanvas.InvalidateVisual();
        }
    }

    /// <summary>Drops the undo step of a click that changed nothing.</summary>
    private void EndStroke()
    {
        if (!_strokeChanged && _undo.Count > 0 && _undo[^1] == _map.ToJson())
        {
            _undo.RemoveAt(_undo.Count - 1);
        }

        _strokeChanged = true;
    }

    internal void SelectTile(int index)
    {
        _selectedTile = Math.Clamp(index, 0, _map.Tiles.Count - 1);
        _palette.Highlight = (_selectedTile % Math.Max(1, _palette.Columns), _selectedTile / Math.Max(1, _palette.Columns));
        _palette.InvalidateVisual();
        DrawTileEditor();
        _updating = true;
        var flags = _map.Tiles[_selectedTile].Flags;
        for (var i = 0; i < 8; i++)
        {
            _flags[i].IsChecked = (flags & (1 << i)) != 0;
        }

        _updating = false;
        _tileTitle.Text = string.Create(CultureInfo.InvariantCulture, $"2. Click cells of tile {_selectedTile} (${_selectedTile:X2}) to place it");
        UpdateInfo(null);
    }

    // ----- Test hooks -----

    internal void SelectCharForTest(int code) => _chars.Selected = code;

    internal void SetCellColourForTest(int colour) => _cellColour.SelectedIndex = colour;

    internal string ColourLabelForTest(int colour) =>
        _cellColour.Items[colour] is StackPanel { Children: [_, TextBlock text] } ? text.Text ?? string.Empty : string.Empty;

    internal void PaintTileCellForTest(int x, int y)
    {
        OnTileCell((x, y), false, true);
        EndStroke();
    }

    internal void PaintMapForTest(int x, int y, bool fill = false)
    {
        _fillTool.IsChecked = fill;
        _paintTool.IsChecked = !fill;
        OnMapCell((x, y), false, true);
        EndStroke();
    }

    internal void PickFromMapForTest(int x, int y) => OnMapCell((x, y), true, true);

    internal int MapImageWidth => _mapImage?.Width ?? 0;

    internal int MapPixel(int x, int y) => _mapImage?.Pixels[(y * _mapImage.Width) + x] ?? 0;

    // ----- Charset -----

    private void FillCharsetList()
    {
        _updating = true;
        var dir = Path.GetDirectoryName(Path.GetFullPath(FilePath)) ?? string.Empty;
        var items = new List<string> { RomFontItem };
        items.AddRange(_listCharsets().Select(p => Path.GetRelativePath(dir, p).Replace('\\', '/')).Order(StringComparer.OrdinalIgnoreCase));
        if (_map.Charset is { } current && !items.Contains(current))
        {
            items.Add(current);
        }

        _charset.ItemsSource = items;
        _charset.SelectedItem = _map.Charset ?? RomFontItem;
        _updating = false;
    }

    private void ReloadCharset()
    {
        var path = _map.CharsetPath(FilePath);
        _set = (path is null ? null : _loadCharset(path)) ?? _romFont() ?? new CharSet();
        _chars.Set = _set;
        _chars.Selected = Math.Min(_chars.Selected, _set.Count - 1);
        _ecmPanel.IsVisible = _set.Mode == CharSetMode.Ecm;
        LabelColours(_set.Mode == CharSetMode.Multicolor);
        _chars.InvalidateVisual();
        if (path is not null && !File.Exists(path))
        {
            _info.Text = $"Charset {_map.Charset} was not found; showing the ROM font.";
        }
    }

    // ----- Drawing -----

    private void RebuildAll()
    {
        DrawPalette();
        DrawMap();
        SelectTile(_selectedTile);
    }

    private void DrawMap()
    {
        var w = _map.MapWidth * _map.TileWidth * 8;
        var h = _map.MapHeight * _map.TileHeight * 8;
        if (_mapImage is null || _mapImage.Width != w || _mapImage.Height != h)
        {
            _mapImage?.Dispose();
            _mapImage = new PixelImage(w, h);
        }

        for (var y = 0; y < _map.MapHeight; y++)
        {
            for (var x = 0; x < _map.MapWidth; x++)
            {
                TileRender.DrawTile(_mapImage, _map, _set, _map.GetCell(x, y), x * _map.TileWidth * 8, y * _map.TileHeight * 8);
            }
        }

        _mapImage.Flush();
        _mapCanvas.Image = _mapImage;
        _mapCanvas.CellWidth = _map.TileWidth * 8;
        _mapCanvas.CellHeight = _map.TileHeight * 8;
        _mapCanvas.InvalidateMeasure();
        _mapCanvas.InvalidateVisual();
    }

    private void DrawPalette()
    {
        var columns = Math.Max(1, Math.Min(_map.Tiles.Count, 256 / (_map.TileWidth * 8)));
        var rows = (_map.Tiles.Count + columns - 1) / columns;
        var tw = _map.TileWidth * 8;
        var th = _map.TileHeight * 8;
        _paletteImage?.Dispose();
        _paletteImage = new PixelImage(columns * tw, rows * th);
        Array.Fill(_paletteImage.Pixels, unchecked((int)0xff202020));
        for (var t = 0; t < _map.Tiles.Count; t++)
        {
            TileRender.DrawTile(_paletteImage, _map, _set, t, t % columns * tw, t / columns * th);
        }

        _paletteImage.Flush();
        _palette.Image = _paletteImage;
        _palette.CellWidth = tw;
        _palette.CellHeight = th;
        _palette.InvalidateMeasure();
        _palette.InvalidateVisual();
    }

    private void DrawTileEditor()
    {
        var tw = _map.TileWidth * 8;
        var th = _map.TileHeight * 8;
        if (_tileImage is null || _tileImage.Width != tw || _tileImage.Height != th)
        {
            _tileImage?.Dispose();
            _tileImage = new PixelImage(tw, th);
        }

        TileRender.DrawTile(_tileImage, _map, _set, _selectedTile, 0, 0);
        _tileImage.Flush();
        _tileCanvas.Image = _tileImage;
        _tileCanvas.Width = 256.0 * tw / Math.Max(tw, th);
        _tileCanvas.Height = 256.0 * th / Math.Max(tw, th);
        _tileCanvas.InvalidateMeasure();
        _tileCanvas.InvalidateVisual();
    }

    /// <summary>After a tile's cells change: redraw it in the tile editor, the palette and wherever the map uses it.</summary>
    private void RedrawTile(int tile)
    {
        DrawTileEditor();
        if (_paletteImage is not null && _palette.Columns > 0)
        {
            TileRender.DrawTile(_paletteImage, _map, _set, tile, tile % _palette.Columns * _map.TileWidth * 8, tile / _palette.Columns * _map.TileHeight * 8);
            _paletteImage.Flush();
            _palette.InvalidateVisual();
        }

        if (_mapImage is not null)
        {
            for (var y = 0; y < _map.MapHeight; y++)
            {
                for (var x = 0; x < _map.MapWidth; x++)
                {
                    if (_map.GetCell(x, y) == tile)
                    {
                        TileRender.DrawTile(_mapImage, _map, _set, tile, x * _map.TileWidth * 8, y * _map.TileHeight * 8);
                    }
                }
            }

            _mapImage.Flush();
            _mapCanvas.InvalidateVisual();
        }
    }

    // ----- State -----

    private void LoadFields()
    {
        _updating = true;
        _tileW.Value = _map.TileWidth;
        _tileH.Value = _map.TileHeight;
        _tileCount.Value = _map.Tiles.Count;
        _mapW.Value = _map.MapWidth;
        _mapH.Value = _map.MapHeight;
        _colorMode.SelectedIndex = (int)_map.ColorMode;
        _layout.SelectedIndex = (int)_map.Layout;
        _order.SelectedIndex = (int)_map.Order;
        _address.Text = _map.Address ?? string.Empty;
        _updating = false;
        FillCharsetList();
    }

    private void UpdateInfo((int X, int Y)? cell)
    {
        var where = cell is { } c
            ? string.Create(CultureInfo.InvariantCulture, $"Map {c.X}, {c.Y}: tile {_map.GetCell(c.X, c.Y)}.   ")
            : string.Empty;
        var code = _chars.Selected;
        var bytes = (_map.Tiles.Count * _map.TileSize * 2) + _map.Tiles.Count + _map.Map.Length;
        _info.Text = string.Create(CultureInfo.InvariantCulture,
            $"{where}Char ${code:X2} ({code}).   {_map.Tiles.Count} tiles of {_map.TileWidth}x{_map.TileHeight}, map {_map.MapWidth}x{_map.MapHeight} ({_map.MapWidth * _map.TileWidth}x{_map.MapHeight * _map.TileHeight} chars), {bytes} bytes. Left click paints, right click picks.");
    }

    private void Edit(Action<TileMap> change)
    {
        PushUndo();
        change(_map);
        SetDirty(true);
        LoadFields();
        RebuildAll();
    }

    private void CopyTile()
    {
        var t = _map.Tiles[_selectedTile];
        _clipboard = new Tile { Chars = (byte[])t.Chars.Clone(), Colors = (byte[])t.Colors.Clone(), Flags = t.Flags };
        _info.Text = $"Copied tile {_selectedTile}.";
    }

    private void PasteTile()
    {
        if (_clipboard is null || _clipboard.Chars.Length != _map.TileSize)
        {
            _info.Text = _clipboard is null ? "Copy a tile first." : "The copied tile is a different size.";
            return;
        }

        var source = _clipboard;
        Edit(m => m.Tiles[_selectedTile] = new Tile { Chars = (byte[])source.Chars.Clone(), Colors = (byte[])source.Colors.Clone(), Flags = source.Flags });
    }

    private void PushUndo()
    {
        _undo.Add(_map.ToJson());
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

        to.Add(_map.ToJson());
        var json = from[^1];
        from.RemoveAt(from.Count - 1);
        var charset = _map.Charset;
        _map = TileMap.FromJson(json);
        SetDirty(true);
        LoadFields();
        if (charset != _map.Charset)
        {
            ReloadCharset();
        }

        RebuildAll();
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
