using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using KickStudio.App.Views;
using KickStudio.Core.Assets;

namespace KickStudio.App.Assets;

/// <summary>The sprite editor for one <c>.sprites.json</c> file.</summary>
public sealed class SpriteEditorView : UserControl, IAssetEditor
{
    private const int UndoLimit = 200;

    private readonly SpriteCanvas _canvas = new();
    private readonly SpriteCanvas _preview = new() { Interactive = false, ShowGrid = false, Width = 192, Height = 168 };
    private readonly SpriteCanvas _animPreview = new() { Interactive = false, ShowGrid = false, Width = 96, Height = 84 };
    private readonly ListBox _spriteList = new();
    private readonly TextBox _nameBox = new() { PlaceholderText = "Sprite name" };
    private readonly CheckBox _multicolor = new() { Content = "Multicolor" };
    private readonly ComboBox _spriteColor = ColorBox();
    private readonly ComboBox _mc1 = ColorBox();
    private readonly ComboBox _mc2 = ColorBox();
    private readonly ComboBox _background = ColorBox();
    private readonly TextBox _address = new() { Width = 90, PlaceholderText = "any" };
    private readonly RadioButton[] _pens = new RadioButton[4];
    private readonly Border[] _penSwatches = new Border[4];
    private readonly TextBlock _info = new() { Opacity = 0.75, Margin = new Thickness(8, 4) };
    private readonly ListBox _animList = new() { Height = 90 };
    private readonly TextBox _animName = new() { PlaceholderText = "Animation name" };
    private readonly TextBox _animFrames = new() { PlaceholderText = "Frames, e.g. 0 1 2 1" };
    private readonly CheckBox _animObjects = new() { Content = "Frames are objects" };
    private readonly ObjectCanvas _animObjectPreview = new() { Interactive = false, ShowGrid = false, Width = 192, Height = 168 };
    private readonly ContentControl _animPreviewHost = new();
    private readonly NumericUpDown _animFps = new() { Minimum = 1, Maximum = 50, Value = 8, Increment = 1, FormatString = "0" };
    private readonly ToggleButton _play = new() { Content = "Play" };
    private readonly DispatcherTimer _animTimer = new();
    private readonly List<string> _undo = [];
    private readonly List<string> _redo = [];
    private readonly ObjectCanvas _objectCanvas = new();
    private readonly ObjectCanvas _objectPreview = new() { Interactive = false, ShowGrid = false, Width = 192, Height = 168 };
    private readonly ContentControl _canvasHost = new();
    private readonly ContentControl _previewHost = new();
    private readonly ListBox _objectList = new() { Height = 90 };
    private readonly TextBox _objectName = new() { PlaceholderText = "Object name" };
    private readonly NumericUpDown _objColumns = new() { Minimum = 1, Maximum = SpriteObject.MaxSide, Value = 2, Increment = 1, FormatString = "0", Width = 110 };
    private readonly NumericUpDown _objRows = new() { Minimum = 1, Maximum = SpriteObject.MaxSide, Value = 2, Increment = 1, FormatString = "0", Width = 110 };
    private readonly ComboBox _objKind = new() { ItemsSource = ObjectKinds.Select(k => k.Name).ToArray(), SelectedIndex = 0, Width = 220 };
    private readonly ComboBox _layer = new() { Width = 220 };
    private readonly ComboBox _others = new() { ItemsSource = new[] { "Show other layers", "Dim other layers", "Hide other layers" }, SelectedIndex = 0, Width = 220 };
    private readonly NumericUpDown _layerX = new() { Minimum = -Sprite.Width, Maximum = Sprite.Width, Value = 0, Increment = 1, FormatString = "0", Width = 110 };
    private readonly NumericUpDown _layerY = new() { Minimum = -Sprite.Height, Maximum = Sprite.Height, Value = 0, Increment = 1, FormatString = "0", Width = 110 };
    private readonly StackPanel _layerPanel = new() { Spacing = 4 };
    private SpriteSheet _sheet;
    private int _animFrame;
    private bool _updating;

    /// <summary>Kinds of object New creates: each layer's mode, front layer first.</summary>
    internal static readonly (string Name, bool[] Multicolor)[] ObjectKinds =
    [
        ("Hires", [false]),
        ("Multicolor", [true]),
        ("Hires over multicolor (stacked)", [false, true]),
        ("Hires over hires (stacked)", [false, false]),
        ("Multicolor over multicolor (stacked)", [true, true]),
    ];

    public SpriteEditorView(string path)
    {
        FilePath = path;
        _sheet = File.Exists(path) ? SpriteSheet.Load(path) : SpriteSheet.CreateDefault();
        if (_sheet.Sprites.Count == 0)
        {
            _sheet.Sprites.Add(new Sprite { Name = "frame0" });
        }

        Content = BuildLayout();
        Wire();
        RefreshSpriteList(0);
        RefreshAnimations(0);
        RefreshObjects(-1);
        LoadSheetFields();
    }

    public string FilePath { get; }

    public bool IsDirty { get; private set; }

    public SpriteSheet Sheet => _sheet;

    public int SelectedIndex => Math.Max(0, _spriteList.SelectedIndex);

    public Sprite CurrentSprite => _sheet.Sprites[SelectedIndex];

    /// <summary>Raised when the dirty state changes, so the window title can show a star.</summary>
    public event Action? DirtyChanged;

    public void Save()
    {
        _sheet.Save(FilePath);
        SetDirty(false);
    }

    // ----- Layout -----

    private Control BuildLayout()
    {
        var penPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        string[] penNames = ["Erase", "Sprite", "MC 1", "MC 2"];
        for (var i = 0; i < 4; i++)
        {
            _penSwatches[i] = new Border { Width = 14, Height = 14, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) };
            _pens[i] = new RadioButton
            {
                GroupName = "pen" + GetHashCode().ToString(CultureInfo.InvariantCulture),
                Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { _penSwatches[i], new TextBlock { Text = penNames[i] } } },
                IsChecked = i == 1,
                Tag = i,
            };
            penPanel.Children.Add(_pens[i]);
        }

        var tools = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 4) };
        void AddTool(Control c)
        {
            c.Margin = new Thickness(0, 2, 10, 2);
            c.VerticalAlignment = VerticalAlignment.Center;
            tools.Children.Add(c);
        }

        AddTool(_multicolor);
        AddTool(penPanel);
        AddTool(Labeled("Sprite color", _spriteColor));
        AddTool(Labeled("MC 1 ($d025)", _mc1));
        AddTool(Labeled("MC 2 ($d026)", _mc2));
        AddTool(Labeled("Background", _background));
        AddTool(Labeled("Address", _address));

        var actions = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 8, 4) };
        void AddAction(string text, string tip, Action action)
        {
            var b = new Button { Content = text, Margin = new Thickness(0, 0, 4, 0) };
            ToolTip.SetTip(b, tip);
            b.Click += (_, _) => action();
            actions.Children.Add(b);
        }

        AddAction("Undo", "Ctrl+Z", Undo);
        AddAction("Redo", "Ctrl+Y", Redo);
        AddAction("Clear", "Clear this sprite (or the object's active layer)", () => Edit(s => s.Clear()));
        AddAction("Flip ↔", "Mirror left to right", () => Edit(s => s.FlipHorizontal(), o => MirrorObject(o, horizontal: true)));
        AddAction("Flip ↕", "Mirror top to bottom", () => Edit(s => s.FlipVertical(), o => MirrorObject(o, horizontal: false)));
        AddAction("←", "Shift left", () => Edit(s => s.Shift(-1, 0), o => ShiftLayer(o, ActiveLayer, -1, 0)));
        AddAction("→", "Shift right", () => Edit(s => s.Shift(1, 0), o => ShiftLayer(o, ActiveLayer, 1, 0)));
        AddAction("↑", "Shift up", () => Edit(s => s.Shift(0, -1), o => ShiftLayer(o, ActiveLayer, 0, -1)));
        AddAction("↓", "Shift down", () => Edit(s => s.Shift(0, 1), o => ShiftLayer(o, ActiveLayer, 0, 1)));

        var listButtons = new WrapPanel();
        void AddListButton(string text, string tip, Action action)
        {
            var b = new Button { Content = text, Margin = new Thickness(0, 4, 4, 0) };
            ToolTip.SetTip(b, tip);
            b.Click += (_, _) => action();
            listButtons.Children.Add(b);
        }

        AddListButton("Add", "New empty sprite", AddSprite);
        AddListButton("Copy", "Duplicate this sprite", DuplicateSprite);
        AddListButton("Delete", "Delete this sprite", DeleteSprite);
        AddListButton("▲", "Move up", () => MoveSprite(-1));
        AddListButton("▼", "Move down", () => MoveSprite(1));
        AddListButton("Import PNG...", "Cut a picture into 24x21 sprites and add them after the others (transparent or top-left color = background)", ImportPictureAsync);

        var left = new DockPanel { Width = 190, Margin = new Thickness(8, 4) };
        DockPanel.SetDock(_nameBox, Dock.Top);
        DockPanel.SetDock(listButtons, Dock.Bottom);
        left.Children.Add(new TextBlock { Text = "Sprites", FontWeight = FontWeight.SemiBold, [DockPanel.DockProperty] = Dock.Top, Margin = new Thickness(0, 0, 0, 4) });
        left.Children.Add(_nameBox);
        left.Children.Add(listButtons);
        left.Children.Add(_spriteList);

        var expandX = new CheckBox { Content = "Expand X" };
        var expandY = new CheckBox { Content = "Expand Y" };
        expandX.IsCheckedChanged += (_, _) => { _preview.ExpandX = expandX.IsChecked == true; _preview.InvalidateMeasure(); _preview.InvalidateVisual(); };
        expandY.IsCheckedChanged += (_, _) => { _preview.ExpandY = expandY.IsChecked == true; _preview.InvalidateMeasure(); _preview.InvalidateVisual(); };

        var animButtons = new WrapPanel();
        var addAnim = new Button { Content = "Add", Margin = new Thickness(0, 4, 4, 0) };
        addAnim.Click += (_, _) => AddAnimation();
        var deleteAnim = new Button { Content = "Delete", Margin = new Thickness(0, 4, 4, 0) };
        deleteAnim.Click += (_, _) => DeleteAnimation();
        _play.Margin = new Thickness(0, 4, 4, 0);
        animButtons.Children.Add(addAnim);
        animButtons.Children.Add(deleteAnim);
        animButtons.Children.Add(_play);

        var right = new StackPanel { Width = 230, Margin = new Thickness(8, 4), Spacing = 4 };
        right.Children.Add(new TextBlock { Text = "Preview", FontWeight = FontWeight.SemiBold });
        _previewHost.Content = _preview;
        right.Children.Add(new Border { Child = _previewHost, HorizontalAlignment = HorizontalAlignment.Left });
        right.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { expandX, expandY } });
        right.Children.Add(BuildObjectPanel());
        right.Children.Add(new TextBlock { Text = "Animations", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
        right.Children.Add(_animList);
        right.Children.Add(_animName);
        ToolTip.SetTip(_animFrames, "The numbers of the frames in the order they play. They are the numbers in the list of sprites, or of objects.");
        right.Children.Add(_animFrames);
        ToolTip.SetTip(_animObjects, "Each frame is an object with all its sprites, for a figure that is bigger than one sprite");
        right.Children.Add(_animObjects);
        right.Children.Add(Labeled("Frames per second", _animFps));
        right.Children.Add(animButtons);
        right.Children.Add(new Border { Child = _animPreviewHost, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4) });

        var root = new DockPanel();
        DockPanel.SetDock(tools, Dock.Top);
        DockPanel.SetDock(actions, Dock.Top);
        DockPanel.SetDock(_info, Dock.Bottom);
        DockPanel.SetDock(left, Dock.Left);
        root.Children.Add(tools);
        root.Children.Add(actions);
        root.Children.Add(_info);
        root.Children.Add(left);
        var rightScroll = new ScrollViewer { Content = right };
        DockPanel.SetDock(rightScroll, Dock.Right);
        root.Children.Add(rightScroll);
        _canvasHost.Margin = new Thickness(8);
        _canvasHost.Content = _canvas;
        root.Children.Add(_canvasHost);
        return root;
    }

    private Control BuildObjectPanel()
    {
        var panel = new StackPanel { Spacing = 4 };
        panel.Children.Add(new TextBlock { Text = "Objects (panels and stacked sprites)", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
        panel.Children.Add(_objectList);
        panel.Children.Add(_objectName);
        panel.Children.Add(Labeled("Columns", _objColumns));
        panel.Children.Add(Labeled("Rows", _objRows));
        panel.Children.Add(_objKind);
        ToolTip.SetTip(_objKind, "Stacked layers put sprites on top of each other for more colors: a hires outline over a multicolor body is the classic. Add more layers (up to 4) with + Hires and + Multi below. Each layer costs Columns x Rows of the 8 hardware sprites.");
        var buttons = new WrapPanel();
        void Add(string text, string tip, Action action)
        {
            var b = new Button { Content = text, Margin = new Thickness(0, 4, 4, 0) };
            ToolTip.SetTip(b, tip);
            b.Click += (_, _) => action();
            buttons.Children.Add(b);
        }

        Add("New", "Make an object of new sprites with the columns, rows and kind above", AddObject);
        Add("Copy", "Copy the object and its sprites (for its next animation frame)", CopyObject);
        Add("Delete", "Delete the object and its sprites", DeleteObject);
        panel.Children.Add(buttons);

        _layerPanel.Children.Add(_layer);
        _layerPanel.Children.Add(_others);
        _layerPanel.Children.Add(Labeled("Layer X offset", _layerX));
        _layerPanel.Children.Add(Labeled("Layer Y offset", _layerY));
        var layerButtons = new WrapPanel();
        void AddLayerButton(string text, string tip, Action action)
        {
            var b = new Button { Content = text, Margin = new Thickness(0, 0, 4, 4) };
            ToolTip.SetTip(b, tip);
            b.Click += (_, _) => action();
            layerButtons.Children.Add(b);
        }

        AddLayerButton("+ Hires", "Add a hires layer behind the others (up to 4 layers)", () => AddLayer(multicolor: false));
        AddLayerButton("+ Multi", "Add a multicolor layer behind the others (up to 4 layers)", () => AddLayer(multicolor: true));
        AddLayerButton("Remove", "Remove this layer and its sprites", RemoveLayer);
        AddLayerButton("Forward", "Move this layer one step to the front", () => MoveLayer(-1));
        AddLayerButton("Back", "Move this layer one step to the back", () => MoveLayer(1));
        _layerPanel.Children.Add(layerButtons);
        ToolTip.SetTip(_layer, "The layer you paint on. Layer 1 is the front: give it the lowest hardware sprite numbers.");
        ToolTip.SetTip(_layerX, "Moves this layer against the others, in hires pixels.");
        panel.Children.Add(_layerPanel);
        return panel;
    }

    private static Control Labeled(string label, Control control) => new StackPanel
    {
        Orientation = Orientation.Horizontal,
        Spacing = 6,
        Children = { new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center }, control },
    };

    private static ComboBox ColorBox()
    {
        var box = new ComboBox { Width = 140 };
        for (var i = 0; i < 16; i++)
        {
            box.Items.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children =
                {
                    new Border { Width = 14, Height = 14, Background = SpriteCanvas.BrushFor((byte)i), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) },
                    new TextBlock { Text = $"{i} {C64Palette.Names[i]}" },
                },
            });
        }

        return box;
    }

    // ----- Wiring -----

    private void Wire()
    {
        _canvas.Sheet = _sheet;
        _preview.Sheet = _sheet;
        _animPreview.Sheet = _animObjectPreview.Sheet = _sheet;
        _canvas.StrokeStarting += PushUndo;
        _canvas.PixelsChanged += () =>
        {
            SetDirty(true);
            _preview.InvalidateVisual();
            _animPreview.InvalidateVisual();
            _animObjectPreview.InvalidateVisual();
        };
        _canvas.Hover += p => UpdateInfo(p);
        _objectCanvas.Sheet = _sheet;
        _objectPreview.Sheet = _sheet;
        _objectCanvas.StrokeStarting += PushUndo;
        _objectCanvas.PixelsChanged += () =>
        {
            SetDirty(true);
            _objectPreview.InvalidateVisual();
            _preview.InvalidateVisual();
            _animPreview.InvalidateVisual();
            _animObjectPreview.InvalidateVisual();
        };
        _objectCanvas.Hover += hit => UpdateInfo(hit is { } h ? (h.X, h.Y) : null, hit?.Sprite);
        _objectList.SelectionChanged += (_, _) =>
        {
            if (!_updating && _objectList.SelectedIndex >= 0)
            {
                ShowObject();
            }
        };
        _objectName.LostFocus += (_, _) => RenameObject();
        _layer.SelectionChanged += (_, _) =>
        {
            if (!_updating)
            {
                ShowLayer();
            }
        };
        _others.SelectionChanged += (_, _) =>
        {
            _objectCanvas.Others = (OtherLayers)Math.Max(0, _others.SelectedIndex);
            _objectCanvas.InvalidateVisual();
        };
        _layerX.ValueChanged += (_, _) => SetLayerOffset();
        _layerY.ValueChanged += (_, _) => SetLayerOffset();

        _spriteList.SelectionChanged += (_, _) =>
        {
            if (!_updating && _spriteList.SelectedIndex >= 0)
            {
                LeaveObject();
                ShowSprite();
            }
        };
        _nameBox.LostFocus += (_, _) => RenameSprite();
        _nameBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                RenameSprite();
            }
        };

        _multicolor.IsCheckedChanged += (_, _) =>
        {
            if (!_updating && CurrentSprite.Multicolor != (_multicolor.IsChecked == true))
            {
                Edit(s => s.Multicolor = _multicolor.IsChecked == true);
            }
        };

        foreach (var pen in _pens)
        {
            // The new pen is checked before the old one is unchecked, so apply on both: only after
            // the second change is exactly one pen checked.
            pen.IsCheckedChanged += (_, _) => ApplyPen();
        }

        _spriteColor.SelectionChanged += (_, _) => SetColor(_spriteColor, c => CurrentSprite.Color != c, c =>
        {
            // With an object open the color goes to the whole active layer.
            foreach (var i in CurrentObject is { } obj ? LayerSprites(obj, ActiveLayer).ToList() : [SelectedIndex])
            {
                _sheet.Sprites[i].Color = c;
            }
        });
        _mc1.SelectionChanged += (_, _) => SetColor(_mc1, c => _sheet.MultiColor1 != c, c => _sheet.MultiColor1 = c);
        _mc2.SelectionChanged += (_, _) => SetColor(_mc2, c => _sheet.MultiColor2 != c, c => _sheet.MultiColor2 = c);
        _background.SelectionChanged += (_, _) => SetColor(_background, c => _sheet.BackgroundColor != c, c => _sheet.BackgroundColor = c);
        _address.LostFocus += (_, _) => ApplyAddress();

        _animList.SelectionChanged += (_, _) =>
        {
            if (!_updating)
            {
                ShowAnimation();
            }
        };
        _animName.LostFocus += (_, _) => ApplyAnimation();
        _animFrames.LostFocus += (_, _) => ApplyAnimation();
        _animObjects.IsCheckedChanged += (_, _) => ApplyAnimation();
        _animFps.ValueChanged += (_, _) => ApplyAnimation();
        _play.IsCheckedChanged += (_, _) =>
        {
            if (_play.IsChecked == true)
            {
                _animFrame = 0;
                _animTimer.Start();
            }
            else
            {
                _animTimer.Stop();
            }
        };
        _animTimer.Tick += (_, _) => StepAnimation();

        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Z, KeyModifiers.Control), Command = new RelayCommand(Undo) });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Y, KeyModifiers.Control), Command = new RelayCommand(Redo) });
    }

    /// <summary>
    /// The pen buttons are roles (erase, sprite color, MC 1, MC 2); the pixel value depends on the mode:
    /// in multicolor the sprite color is bit pair 10, MC 1 is 01 and MC 2 is 11.
    /// </summary>
    internal static int PenValue(int role, bool multicolor) => multicolor
        ? role switch { 1 => 2, 2 => 1, 3 => 3, _ => 0 }
        : role == 0 ? 0 : 1;

    private void ApplyPen()
    {
        var role = Array.FindIndex(_pens, p => p.IsChecked == true);
        _canvas.Pen = PenValue(Math.Max(0, role), CurrentSprite.Multicolor);
        _objectCanvas.PenRole = Math.Max(0, role);
    }

    private void SetColor(ComboBox box, Func<byte, bool> differs, Action<byte> set)
    {
        if (_updating || box.SelectedIndex < 0)
        {
            return;
        }

        var color = (byte)box.SelectedIndex;
        if (differs(color))
        {
            PushUndo();
            set(color);
            SetDirty(true);
            RefreshVisuals();
        }
    }

    // ----- Sprites -----

    private void RefreshSpriteList(int select)
    {
        _updating = true;
        _spriteList.ItemsSource = _sheet.Sprites.Select((s, i) => $"{i}: {s.Name}{(s.Multicolor ? " (mc)" : string.Empty)}").ToList();
        _spriteList.SelectedIndex = Math.Clamp(select, 0, _sheet.Sprites.Count - 1);
        _updating = false;
        ShowSprite();
    }

    private void ShowSprite()
    {
        var sprite = CurrentSprite;
        _updating = true;
        _canvas.Sprite = sprite;
        _preview.Sprite = sprite;
        _nameBox.Text = sprite.Name;
        _multicolor.IsChecked = sprite.Multicolor;
        _spriteColor.SelectedIndex = sprite.Color & 15;
        _updating = false;
        var multicolorPens = CurrentObject is { } obj ? LayerSprites(obj, ActiveLayer).Any(i => _sheet.Sprites[i].Multicolor) : sprite.Multicolor;
        _pens[2].IsEnabled = multicolorPens;
        _pens[3].IsEnabled = multicolorPens;
        if (!multicolorPens && (_pens[2].IsChecked == true || _pens[3].IsChecked == true))
        {
            _pens[1].IsChecked = true;
        }

        ApplyPen();
        RefreshVisuals();
    }

    private void LoadSheetFields()
    {
        _updating = true;
        _mc1.SelectedIndex = _sheet.MultiColor1 & 15;
        _mc2.SelectedIndex = _sheet.MultiColor2 & 15;
        _background.SelectedIndex = _sheet.BackgroundColor & 15;
        _address.Text = _sheet.Address ?? string.Empty;
        _updating = false;
        RefreshVisuals();
    }

    private void RefreshVisuals()
    {
        var sprite = CurrentSprite;
        _penSwatches[0].Background = SpriteCanvas.BrushFor(_sheet.BackgroundColor);
        _penSwatches[1].Background = SpriteCanvas.BrushFor(sprite.Color);
        _penSwatches[2].Background = SpriteCanvas.BrushFor(_sheet.MultiColor1);
        _penSwatches[3].Background = SpriteCanvas.BrushFor(_sheet.MultiColor2);

        _canvas.InvalidateVisual();
        _preview.InvalidateVisual();
        _animPreview.InvalidateVisual();
        _animObjectPreview.InvalidateVisual();
        _objectCanvas.InvalidateVisual();
        _objectPreview.InvalidateVisual();
        UpdateInfo(null);
    }

    private void UpdateInfo((int X, int Y)? pixel, int? sprite = null)
    {
        var bytes = _sheet.Sprites.Count * 64;
        var where = pixel is { } p ? $"{(sprite is { } si ? $"sprite {si} ({_sheet.Sprites[si].Name}), " : string.Empty)}x {p.X}, y {p.Y}   " : string.Empty;
        if (CurrentObject is { } obj)
        {
            where += $"object {obj.Name}: {obj.SpriteCount} sprites ({obj.Columns}x{obj.Rows}, {obj.Layers.Count} layer{(obj.Layers.Count == 1 ? "" : "s")}). ";
        }

        var address = AssetNames.TryParseAddress(_sheet.Address, out var a)
            ? string.Create(CultureInfo.InvariantCulture, $"at ${a:X4}-${a + bytes - 1:X4}")
            : "placed where assets.asm is imported";
        _info.Text = $"{where}{_sheet.Sprites.Count} sprites, {bytes} bytes, {address}. Left click paints, right click erases.";
    }

    private async void ImportPictureAsync()
    {
        if (await PictureFile.PickAsync(this, "Import sprites from a picture") is not { } path)
        {
            return;
        }

        try
        {
            var pixels = PictureFile.Decode(path, out var w, out var h);
            ImportPixels(pixels, w, h, Path.GetFileNameWithoutExtension(path));
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException or NotSupportedException or UnauthorizedAccessException)
        {
            _info.Text = $"Could not read {Path.GetFileName(path)}: {ex.Message}";
        }
    }

    /// <summary>Adds the sprites cut from 0xAARRGGBB pixels after the existing ones (Import PNG).</summary>
    internal void ImportPixels(int[] pixels, int width, int height, string name)
    {
        PushUndo();
        var first = _sheet.Sprites.Count;

        // A sheet without multicolor art yet takes its shared colors from the picture; otherwise it keeps them.
        var pick = !_sheet.Sprites.Any(s => s.Multicolor && s.Data.Any(b => b != 0));
        var added = PictureImporter.AddSprites(_sheet, pixels, width, height, name, pick);
        if (added == 0)
        {
            _undo.RemoveAt(_undo.Count - 1);
            _info.Text = "The picture has nothing but background, so no sprites were added.";
            return;
        }

        SetDirty(true);
        LoadSheetFields();
        RefreshSpriteList(first);
        _info.Text = string.Create(CultureInfo.InvariantCulture,
            $"Added {added} sprite(s) from {name}: each is hires or multicolor, whichever matches better.{(pick ? " Shared colors were taken from the picture." : string.Empty)}");
    }

    private void AddSprite()
    {
        PushUndo();
        _sheet.Sprites.Insert(SelectedIndex + 1, new Sprite
        {
            Name = "frame" + _sheet.Sprites.Count.ToString(CultureInfo.InvariantCulture),
            Multicolor = CurrentSprite.Multicolor,
            Color = CurrentSprite.Color,
        });
        SetDirty(true);
        RefreshSpriteList(SelectedIndex + 1);
    }

    private void DuplicateSprite()
    {
        PushUndo();
        var copy = CurrentSprite.Clone();
        copy.Name += "_copy";
        _sheet.Sprites.Insert(SelectedIndex + 1, copy);
        SetDirty(true);
        RefreshSpriteList(SelectedIndex + 1);
    }

    private void DeleteSprite()
    {
        if (_sheet.Sprites.Count <= 1)
        {
            return;
        }

        PushUndo();
        var index = SelectedIndex;
        _sheet.RemoveSprites([index]);

        SetDirty(true);
        RefreshSpriteList(index - 1);
        RefreshAnimations(_animList.SelectedIndex);
    }

    private void MoveSprite(int delta)
    {
        var from = SelectedIndex;
        var to = from + delta;
        if (to < 0 || to >= _sheet.Sprites.Count)
        {
            return;
        }

        PushUndo();
        _sheet.SwapSprites(from, to);

        SetDirty(true);
        RefreshSpriteList(to);
        RefreshAnimations(_animList.SelectedIndex);
    }

    private void RenameSprite()
    {
        var name = _nameBox.Text?.Trim();
        if (!string.IsNullOrEmpty(name) && name != CurrentSprite.Name)
        {
            PushUndo();
            CurrentSprite.Name = name;
            SetDirty(true);
            RefreshSpriteList(SelectedIndex);
        }
    }

    private void ApplyAddress()
    {
        var text = _address.Text?.Trim();
        var value = string.IsNullOrEmpty(text) ? null : text;
        if (value is not null && !AssetNames.TryParseAddress(value, out _))
        {
            _info.Text = "Address must look like $2000, 2000 or #8192. Leave it empty to place the sprites where assets.asm is imported.";
            return;
        }

        if (value is not null && AssetNames.TryParseAddress(value, out var a) && a % 64 != 0)
        {
            _info.Text = "Sprites must start on a 64-byte boundary, such as $2000 or $2040.";
            return;
        }

        if (value != _sheet.Address)
        {
            PushUndo();
            _sheet.Address = value;
            SetDirty(true);
            UpdateInfo(null);
        }

        if (value is not null && AssetNames.TryParseAddress(value, out var shadow) && (shadow & 0x7000) == 0x1000)
        {
            _info.Text = "Warning: the VIC-II sees the character ROM at $1000-$1FFF and $9000-$9FFF, so graphics there won't show. Try $2000 or $3000.";
        }
    }

    /// <summary>
    /// Applies an operation to the current sprite as one undo step. With an object open, <paramref name="objectChange"/>
    /// works on the whole object when given; otherwise the change goes to every sprite of the active layer.
    /// </summary>
    internal void Edit(Action<Sprite> change, Action<SpriteObject>? objectChange = null)
    {
        if (CurrentObject is { } obj)
        {
            PushUndo();
            if (objectChange is not null)
            {
                objectChange(obj);
            }
            else
            {
                foreach (var i in LayerSprites(obj, ActiveLayer).ToList())
                {
                    change(_sheet.Sprites[i]);
                }
            }

            SetDirty(true);
            RefreshSpriteList(SelectedIndex);
            ShowObject(ActiveLayer);
            return;
        }

        PushUndo();
        change(CurrentSprite);
        SetDirty(true);
        RefreshSpriteList(SelectedIndex);
    }

    // ----- Animations -----

    private void RefreshAnimations(int select)
    {
        _updating = true;
        _animList.ItemsSource = _sheet.Animations.Select(a => $"{a.Name} ({a.Frames.Count} {(a.OfObjects ? "objects" : "frames")})").ToList();
        _animList.SelectedIndex = _sheet.Animations.Count == 0 ? -1 : Math.Clamp(select, 0, _sheet.Animations.Count - 1);
        _updating = false;
        ShowAnimation();
    }

    private SpriteAnimation? CurrentAnimation =>
        _animList.SelectedIndex >= 0 && _animList.SelectedIndex < _sheet.Animations.Count ? _sheet.Animations[_animList.SelectedIndex] : null;

    private void ShowAnimation()
    {
        var anim = CurrentAnimation;
        _updating = true;
        _animName.Text = anim?.Name ?? string.Empty;
        _animFrames.Text = anim is null ? string.Empty : string.Join(' ', anim.Frames);
        _animObjects.IsChecked = anim?.OfObjects == true;
        _animFps.Value = anim?.Fps ?? 8;
        _updating = false;
        _animName.IsEnabled = _animFrames.IsEnabled = _animFps.IsEnabled = _play.IsEnabled = anim is not null;
        _animObjects.IsEnabled = anim is not null && (anim.OfObjects || _sheet.Objects.Count > 0);
        if (anim is null)
        {
            _play.IsChecked = false;
        }

        _animFrame = 0;
        _animTimer.Interval = TimeSpan.FromSeconds(1.0 / Math.Max(1, anim?.Fps ?? 8));
        ShowAnimationFrame();
    }

    private void ApplyAnimation()
    {
        if (_updating || CurrentAnimation is not { } anim)
        {
            return;
        }

        var ofObjects = _animObjects.IsChecked == true;
        var count = ofObjects ? _sheet.Objects.Count : _sheet.Sprites.Count;
        var frames = ofObjects != anim.OfObjects ? Enumerable.Range(0, count).ToList() : (_animFrames.Text ?? string.Empty)
            .Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries)
            .Select(t => int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out var f) ? f : -1)
            .Where(f => f >= 0 && f < count)
            .ToList();
        var name = string.IsNullOrWhiteSpace(_animName.Text) ? anim.Name : _animName.Text.Trim();
        var fps = (int)(_animFps.Value ?? 8);
        if (frames.SequenceEqual(anim.Frames) && name == anim.Name && fps == anim.Fps && ofObjects == anim.OfObjects)
        {
            return;
        }

        PushUndo();
        anim.Frames = frames;
        anim.Name = name;
        anim.Fps = fps;
        anim.OfObjects = ofObjects;
        SetDirty(true);
        RefreshAnimations(_animList.SelectedIndex);
    }

    internal void AddAnimation()
    {
        PushUndo();
        _sheet.Animations.Add(new SpriteAnimation
        {
            Name = "anim" + _sheet.Animations.Count.ToString(CultureInfo.InvariantCulture),
            Frames = Enumerable.Range(0, _sheet.Sprites.Count).ToList(),
        });
        SetDirty(true);
        RefreshAnimations(_sheet.Animations.Count - 1);
    }

    private void DeleteAnimation()
    {
        if (CurrentAnimation is null)
        {
            return;
        }

        PushUndo();
        _sheet.Animations.RemoveAt(_animList.SelectedIndex);
        SetDirty(true);
        RefreshAnimations(_animList.SelectedIndex - 1);
    }

    private void StepAnimation()
    {
        if (CurrentAnimation is not { Frames.Count: > 0 } anim)
        {
            return;
        }

        _animFrame = (_animFrame + 1) % anim.Frames.Count;
        ShowAnimationFrame();
    }

    private void ShowAnimationFrame()
    {
        var anim = CurrentAnimation;
        int? frame = anim is { Frames.Count: > 0 } ? anim.Frames[_animFrame % anim.Frames.Count] : null;
        if (anim?.OfObjects == true)
        {
            _animPreviewHost.Content = _animObjectPreview;
            _animObjectPreview.Object = frame is { } o ? _sheet.Objects.ElementAtOrDefault(o) : null;
            _animObjectPreview.InvalidateVisual();
            return;
        }

        _animPreviewHost.Content = _animPreview;
        _animPreview.Sprite = frame is { } f ? _sheet.Sprites[Math.Clamp(f, 0, _sheet.Sprites.Count - 1)] : null;
        _animPreview.InvalidateVisual();
    }

    // ----- Undo -----

    private void PushUndo()
    {
        _undo.Add(_sheet.ToJson());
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

        to.Add(_sheet.ToJson());
        var json = from[^1];
        from.RemoveAt(from.Count - 1);
        var index = SelectedIndex;
        var animIndex = _animList.SelectedIndex;
        var objectIndex = _objectList.SelectedIndex;
        var layer = ActiveLayer;
        _sheet = SpriteSheet.FromJson(json);
        _canvas.Sheet = _preview.Sheet = _animPreview.Sheet = _animObjectPreview.Sheet = _sheet;
        _objectCanvas.Sheet = _objectPreview.Sheet = _sheet;
        SetDirty(true);
        var inObject = CurrentObjectIndexValid(objectIndex) && _canvasHost.Content == _objectCanvas;
        RefreshSpriteList(index);
        RefreshAnimations(animIndex);
        RefreshObjects(inObject ? objectIndex : -1, layer);
        LoadSheetFields();
    }

    private void SetDirty(bool dirty)
    {
        if (IsDirty != dirty)
        {
            IsDirty = dirty;
            DirtyChanged?.Invoke();
        }
    }

    /// <summary>For tests: paint one pixel through the canvas.</summary>
    internal void PaintForTest(int x, int y, int value) => _canvas.PaintPixel(x, y, value);

    // ----- Objects -----

    private SpriteObject? CurrentObject =>
        _canvasHost.Content == _objectCanvas && _objectList.SelectedIndex >= 0 && _objectList.SelectedIndex < _sheet.Objects.Count ? _sheet.Objects[_objectList.SelectedIndex] : null;

    private bool CurrentObjectIndexValid(int index) => index >= 0 && index < _sheet.Objects.Count;

    public int ActiveLayer => _objectCanvas.ActiveLayer;

    private IEnumerable<int> LayerSprites(SpriteObject obj, int layer) =>
        layer >= 0 && layer < obj.Layers.Count ? obj.Layers[layer].Sprites.Where(i => i >= 0 && i < _sheet.Sprites.Count) : [];

    private void RefreshObjects(int select, int layer = 0)
    {
        _updating = true;
        _objectList.ItemsSource = _sheet.Objects.Select((o, i) => $"{i}  {o.Name} ({o.Columns}x{o.Rows}{(o.Layers.Count > 1 ? $", {o.Layers.Count} layers" : "")})").ToList();
        _objectList.SelectedIndex = CurrentObjectIndexValid(select) ? select : -1;
        _updating = false;
        if (_objectList.SelectedIndex >= 0)
        {
            ShowObject(layer);
        }
        else
        {
            LeaveObject();
        }
    }

    private void ShowObject(int layer = 0)
    {
        if (!CurrentObjectIndexValid(_objectList.SelectedIndex))
        {
            return;
        }

        var obj = _sheet.Objects[_objectList.SelectedIndex];
        _canvasHost.Content = _objectCanvas;
        _previewHost.Content = _objectPreview;
        _objectCanvas.Object = obj;
        _objectPreview.Object = obj;
        _objectCanvas.ActiveLayer = Math.Clamp(layer, 0, Math.Max(0, obj.Layers.Count - 1));
        _objectPreview.ActiveLayer = _objectCanvas.ActiveLayer;
        _updating = true;
        _objectName.Text = obj.Name;
        _layer.ItemsSource = obj.Layers.Select((l, i) =>
        {
            var first = LayerSprites(obj, i).Cast<int?>().FirstOrDefault();
            var mode = first is { } f && _sheet.Sprites[f].Multicolor ? "multicolor" : "hires";
            return $"Layer {i + 1}{(i == 0 && obj.Layers.Count > 1 ? " (front)" : "")}: {mode}";
        }).ToList();
        _layer.SelectedIndex = _objectCanvas.ActiveLayer;
        _updating = false;
        _layerPanel.IsVisible = true;
        _objectCanvas.InvalidateMeasure();
        _objectPreview.InvalidateMeasure();
        ShowLayer();
    }

    /// <summary>Selects the active layer's first sprite in the sprite list, so its name, mode and color can be edited there.</summary>
    private void ShowLayer()
    {
        if (CurrentObject is not { } obj)
        {
            return;
        }

        _objectCanvas.ActiveLayer = Math.Clamp(_layer.SelectedIndex, 0, Math.Max(0, obj.Layers.Count - 1));
        _objectPreview.ActiveLayer = _objectCanvas.ActiveLayer;
        var layer = obj.Layers.Count > 0 ? obj.Layers[_objectCanvas.ActiveLayer] : null;
        _updating = true;
        _layerX.Value = layer?.OffsetX ?? 0;
        _layerY.Value = layer?.OffsetY ?? 0;
        if (LayerSprites(obj, _objectCanvas.ActiveLayer).Cast<int?>().FirstOrDefault() is { } first)
        {
            _spriteList.SelectedIndex = first;
        }

        _updating = false;
        var sprite = CurrentSprite;
        _canvas.Sprite = sprite;
        _preview.Sprite = sprite;
        _updating = true;
        _nameBox.Text = sprite.Name;
        _multicolor.IsChecked = sprite.Multicolor;
        _spriteColor.SelectedIndex = sprite.Color & 15;
        _updating = false;
        var multicolorPens = LayerSprites(obj, _objectCanvas.ActiveLayer).Any(i => _sheet.Sprites[i].Multicolor);
        _pens[2].IsEnabled = _pens[3].IsEnabled = multicolorPens;
        if (!multicolorPens && (_pens[2].IsChecked == true || _pens[3].IsChecked == true))
        {
            _pens[1].IsChecked = true;
        }

        ApplyPen();
        RefreshVisuals();
    }

    private void LeaveObject()
    {
        _canvasHost.Content = _canvas;
        _previewHost.Content = _preview;
        _layerPanel.IsVisible = false;
        if (_objectList.SelectedIndex >= 0)
        {
            _updating = true;
            _objectList.SelectedIndex = -1;
            _updating = false;
        }
    }

    private void SetLayerOffset()
    {
        if (_updating || CurrentObject is not { } obj || obj.Layers.Count == 0)
        {
            return;
        }

        var layer = obj.Layers[_objectCanvas.ActiveLayer];
        var x = (int)(_layerX.Value ?? 0);
        var y = (int)(_layerY.Value ?? 0);
        if (x == layer.OffsetX && y == layer.OffsetY)
        {
            return;
        }

        PushUndo();
        layer.OffsetX = x;
        layer.OffsetY = y;
        SetDirty(true);
        _objectCanvas.InvalidateMeasure();
        _objectPreview.InvalidateMeasure();
        RefreshVisuals();
    }

    internal void AddObject()
    {
        var kind = ObjectKinds[Math.Max(0, _objKind.SelectedIndex)];
        var name = string.IsNullOrWhiteSpace(_objectName.Text) || _sheet.Objects.Any(o => o.Name == _objectName.Text.Trim())
            ? "object" + _sheet.Objects.Count.ToString(CultureInfo.InvariantCulture)
            : _objectName.Text.Trim();
        if (_canvasHost.Content == _objectCanvas)
        {
            name = "object" + _sheet.Objects.Count.ToString(CultureInfo.InvariantCulture);
        }

        PushUndo();
        _sheet.AddObject(name, (int)(_objColumns.Value ?? 2), (int)(_objRows.Value ?? 2), kind.Multicolor, kind.Multicolor.Length > 1 ? [0, 1] : [CurrentSprite.Color]);
        SetDirty(true);
        RefreshSpriteList(SelectedIndex);
        RefreshObjects(_sheet.Objects.Count - 1);
    }

    private void CopyObject()
    {
        if (CurrentObject is not { } obj)
        {
            return;
        }

        PushUndo();
        _sheet.CopyObject(obj, obj.Name + "_copy");
        SetDirty(true);
        RefreshSpriteList(SelectedIndex);
        RefreshObjects(_sheet.Objects.Count - 1, ActiveLayer);
    }

    private void DeleteObject()
    {
        if (CurrentObject is null)
        {
            return;
        }

        PushUndo();
        _sheet.RemoveObject(_objectList.SelectedIndex);
        SetDirty(true);
        LeaveObject();
        RefreshSpriteList(0);
        RefreshAnimations(_animList.SelectedIndex);
        RefreshObjects(-1);
    }

    private void RenameObject()
    {
        var name = _objectName.Text?.Trim();
        if (CurrentObject is { } obj && !string.IsNullOrEmpty(name) && name != obj.Name)
        {
            PushUndo();
            obj.Name = name;
            SetDirty(true);
            RefreshObjects(_objectList.SelectedIndex, ActiveLayer);
        }
    }

    internal void AddLayer(bool multicolor)
    {
        if (CurrentObject is not { } obj || obj.Layers.Count >= SpriteObject.MaxLayers)
        {
            return;
        }

        PushUndo();
        _sheet.AddLayer(obj, multicolor, (byte)(obj.Layers.Count + 1));
        SetDirty(true);
        RefreshSpriteList(SelectedIndex);
        RefreshObjects(_objectList.SelectedIndex, obj.Layers.Count - 1);
    }

    private void RemoveLayer()
    {
        if (CurrentObject is not { } obj || obj.Layers.Count <= 1)
        {
            return;
        }

        var index = _objectList.SelectedIndex;
        PushUndo();
        _sheet.RemoveLayer(obj, ActiveLayer);
        SetDirty(true);
        RefreshSpriteList(0);
        RefreshAnimations(_animList.SelectedIndex);
        RefreshObjects(index, Math.Max(0, ActiveLayer - 1));
    }

    internal void MoveLayer(int step)
    {
        var to = ActiveLayer + step;
        if (CurrentObject is not { } obj || to < 0 || to >= obj.Layers.Count)
        {
            return;
        }

        PushUndo();
        (obj.Layers[ActiveLayer], obj.Layers[to]) = (obj.Layers[to], obj.Layers[ActiveLayer]);
        SetDirty(true);
        RefreshObjects(_objectList.SelectedIndex, to);
    }

    internal void MirrorObject(SpriteObject obj, bool horizontal)
    {
        foreach (var layer in obj.Layers)
        {
            var cells = new List<int>(layer.Sprites);
            for (var r = 0; r < obj.Rows; r++)
            {
                for (var c = 0; c < obj.Columns; c++)
                {
                    var from = horizontal ? (r * obj.Columns) + (obj.Columns - 1 - c) : ((obj.Rows - 1 - r) * obj.Columns) + c;
                    layer.Sprites[(r * obj.Columns) + c] = cells[from];
                }
            }

            foreach (var i in layer.Sprites.Where(i => i >= 0 && i < _sheet.Sprites.Count))
            {
                if (horizontal)
                {
                    _sheet.Sprites[i].FlipHorizontal();
                }
                else
                {
                    _sheet.Sprites[i].FlipVertical();
                }
            }

            if (horizontal)
            {
                layer.OffsetX = -layer.OffsetX;
            }
            else
            {
                layer.OffsetY = -layer.OffsetY;
            }
        }
    }

    /// <summary>Moves a layer's pixels by one step across all its sprites, wrapping around the layer's edges.</summary>
    internal void ShiftLayer(SpriteObject obj, int layerIndex, int dx, int dy)
    {
        var w = obj.Columns * Sprite.Width;
        var h = obj.Rows * Sprite.Height;
        var layer = obj.Layers[layerIndex];
        int Value(int x, int y)
        {
            var cell = ((y / Sprite.Height) * obj.Columns) + (x / Sprite.Width);
            var i = layer.Sprites[cell];
            if (i < 0 || i >= _sheet.Sprites.Count)
            {
                return 0;
            }

            var s = _sheet.Sprites[i];
            return s.GetPixel(s.Multicolor ? (x % Sprite.Width) / 2 : x % Sprite.Width, y % Sprite.Height);
        }

        var multicolor = LayerSprites(obj, layerIndex).Any(i => _sheet.Sprites[i].Multicolor);
        var step = multicolor ? 2 : 1;
        var values = new int[w, h];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x += step)
            {
                values[x, y] = Value(x, y);
            }
        }

        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x += step)
            {
                var sx = (((x - (dx * step)) % w) + w) % w;
                var sy = (((y - dy) % h) + h) % h;
                var cell = ((y / Sprite.Height) * obj.Columns) + (x / Sprite.Width);
                var i = layer.Sprites[cell];
                if (i < 0 || i >= _sheet.Sprites.Count)
                {
                    continue;
                }

                var s = _sheet.Sprites[i];
                s.SetPixel(s.Multicolor ? (x % Sprite.Width) / 2 : x % Sprite.Width, y % Sprite.Height, values[sx, sy]);
            }
        }
    }

    /// <summary>For tests: the object canvas.</summary>
    internal ObjectCanvas ObjectCanvasForTest => _objectCanvas;

    internal SpriteObject? AnimatedObjectForTest => _animPreviewHost.Content == _animObjectPreview ? _animObjectPreview.Object : null;

    internal void SetAnimationOfObjects(bool objects) => _animObjects.IsChecked = objects;

    internal void DeleteObjectForTest() => DeleteObject();

    internal SpriteObject? CurrentObjectForTest => CurrentObject;

    internal int ObjectListCountForTest => (_objectList.ItemsSource as System.Collections.ICollection)?.Count ?? 0;

    internal void SetObjectKind(int kind, int columns, int rows)
    {
        _objKind.SelectedIndex = kind;
        _objColumns.Value = columns;
        _objRows.Value = rows;
    }

    internal void SelectLayer(int layer) => _layer.SelectedIndex = layer;
}
