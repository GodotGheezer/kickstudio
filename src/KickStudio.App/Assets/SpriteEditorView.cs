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
    private readonly CheckBox _multicolor = new() { Content = "Multicolour" };
    private readonly ComboBox _spriteColour = ColourBox();
    private readonly ComboBox _mc1 = ColourBox();
    private readonly ComboBox _mc2 = ColourBox();
    private readonly ComboBox _background = ColourBox();
    private readonly TextBox _address = new() { Width = 90, PlaceholderText = "any" };
    private readonly RadioButton[] _pens = new RadioButton[4];
    private readonly Border[] _penSwatches = new Border[4];
    private readonly TextBlock _info = new() { Opacity = 0.75, Margin = new Thickness(8, 4) };
    private readonly ListBox _animList = new() { Height = 90 };
    private readonly TextBox _animName = new() { PlaceholderText = "Animation name" };
    private readonly TextBox _animFrames = new() { PlaceholderText = "Frames, e.g. 0 1 2 1" };
    private readonly NumericUpDown _animFps = new() { Minimum = 1, Maximum = 50, Value = 8, Increment = 1, FormatString = "0" };
    private readonly ToggleButton _play = new() { Content = "Play" };
    private readonly DispatcherTimer _animTimer = new();
    private readonly List<string> _undo = [];
    private readonly List<string> _redo = [];
    private SpriteSheet _sheet;
    private int _animFrame;
    private bool _updating;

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
        AddTool(Labelled("Sprite colour", _spriteColour));
        AddTool(Labelled("MC 1 ($d025)", _mc1));
        AddTool(Labelled("MC 2 ($d026)", _mc2));
        AddTool(Labelled("Background", _background));
        AddTool(Labelled("Address", _address));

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
        AddAction("Clear", "Clear this sprite", () => Edit(s => s.Clear()));
        AddAction("Flip ↔", "Mirror left to right", () => Edit(s => s.FlipHorizontal()));
        AddAction("Flip ↕", "Mirror top to bottom", () => Edit(s => s.FlipVertical()));
        AddAction("←", "Shift left", () => Edit(s => s.Shift(-1, 0)));
        AddAction("→", "Shift right", () => Edit(s => s.Shift(1, 0)));
        AddAction("↑", "Shift up", () => Edit(s => s.Shift(0, -1)));
        AddAction("↓", "Shift down", () => Edit(s => s.Shift(0, 1)));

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
        right.Children.Add(new Border { Child = _preview, HorizontalAlignment = HorizontalAlignment.Left });
        right.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { expandX, expandY } });
        right.Children.Add(new TextBlock { Text = "Animations", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
        right.Children.Add(_animList);
        right.Children.Add(_animName);
        right.Children.Add(_animFrames);
        right.Children.Add(Labelled("Frames per second", _animFps));
        right.Children.Add(animButtons);
        right.Children.Add(new Border { Child = _animPreview, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4) });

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
        _canvas.Margin = new Thickness(8);
        root.Children.Add(_canvas);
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
        _animPreview.Sheet = _sheet;
        _canvas.StrokeStarting += PushUndo;
        _canvas.PixelsChanged += () =>
        {
            SetDirty(true);
            _preview.InvalidateVisual();
            _animPreview.InvalidateVisual();
        };
        _canvas.Hover += p => UpdateInfo(p);

        _spriteList.SelectionChanged += (_, _) =>
        {
            if (!_updating && _spriteList.SelectedIndex >= 0)
            {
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
            pen.IsCheckedChanged += (_, _) =>
            {
                if (pen.IsChecked == true)
                {
                    ApplyPen();
                }
            };
        }

        _spriteColour.SelectionChanged += (_, _) => SetColour(_spriteColour, c => CurrentSprite.Color != c, c => CurrentSprite.Color = c);
        _mc1.SelectionChanged += (_, _) => SetColour(_mc1, c => _sheet.MultiColor1 != c, c => _sheet.MultiColor1 = c);
        _mc2.SelectionChanged += (_, _) => SetColour(_mc2, c => _sheet.MultiColor2 != c, c => _sheet.MultiColor2 = c);
        _background.SelectionChanged += (_, _) => SetColour(_background, c => _sheet.BackgroundColor != c, c => _sheet.BackgroundColor = c);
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
    /// The pen buttons are roles (erase, sprite colour, MC 1, MC 2); the pixel value depends on the mode:
    /// in multicolour the sprite colour is bit pair 10, MC 1 is 01 and MC 2 is 11.
    /// </summary>
    internal static int PenValue(int role, bool multicolor) => multicolor
        ? role switch { 1 => 2, 2 => 1, 3 => 3, _ => 0 }
        : role == 0 ? 0 : 1;

    private void ApplyPen()
    {
        var role = Array.FindIndex(_pens, p => p.IsChecked == true);
        _canvas.Pen = PenValue(Math.Max(0, role), CurrentSprite.Multicolor);
    }

    private void SetColour(ComboBox box, Func<byte, bool> differs, Action<byte> set)
    {
        if (_updating || box.SelectedIndex < 0)
        {
            return;
        }

        var colour = (byte)box.SelectedIndex;
        if (differs(colour))
        {
            PushUndo();
            set(colour);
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
        _spriteColour.SelectedIndex = sprite.Color & 15;
        _updating = false;
        _pens[2].IsEnabled = sprite.Multicolor;
        _pens[3].IsEnabled = sprite.Multicolor;
        if (!sprite.Multicolor && (_pens[2].IsChecked == true || _pens[3].IsChecked == true))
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
        UpdateInfo(null);
    }

    private void UpdateInfo((int X, int Y)? pixel)
    {
        var bytes = _sheet.Sprites.Count * 64;
        var where = pixel is { } p ? $"x {p.X}, y {p.Y}   " : string.Empty;
        var address = AssetNames.TryParseAddress(_sheet.Address, out var a)
            ? string.Create(CultureInfo.InvariantCulture, $"at ${a:X4}-${a + bytes - 1:X4}")
            : "placed where assets.asm is imported";
        _info.Text = $"{where}{_sheet.Sprites.Count} sprites, {bytes} bytes, {address}. Left click paints, right click erases.";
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
        _sheet.Sprites.RemoveAt(index);
        foreach (var anim in _sheet.Animations)
        {
            anim.Frames = anim.Frames.Where(f => f != index).Select(f => f > index ? f - 1 : f).ToList();
        }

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
        (_sheet.Sprites[from], _sheet.Sprites[to]) = (_sheet.Sprites[to], _sheet.Sprites[from]);
        foreach (var anim in _sheet.Animations)
        {
            anim.Frames = anim.Frames.Select(f => f == from ? to : f == to ? from : f).ToList();
        }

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

    /// <summary>Applies an operation to the current sprite as one undo step.</summary>
    internal void Edit(Action<Sprite> change)
    {
        PushUndo();
        change(CurrentSprite);
        SetDirty(true);
        RefreshSpriteList(SelectedIndex);
    }

    // ----- Animations -----

    private void RefreshAnimations(int select)
    {
        _updating = true;
        _animList.ItemsSource = _sheet.Animations.Select(a => $"{a.Name} ({a.Frames.Count} frames)").ToList();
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
        _animFps.Value = anim?.Fps ?? 8;
        _updating = false;
        _animName.IsEnabled = _animFrames.IsEnabled = _animFps.IsEnabled = _play.IsEnabled = anim is not null;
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

        var frames = (_animFrames.Text ?? string.Empty)
            .Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries)
            .Select(t => int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out var f) ? f : -1)
            .Where(f => f >= 0 && f < _sheet.Sprites.Count)
            .ToList();
        var name = string.IsNullOrWhiteSpace(_animName.Text) ? anim.Name : _animName.Text.Trim();
        var fps = (int)(_animFps.Value ?? 8);
        if (frames.SequenceEqual(anim.Frames) && name == anim.Name && fps == anim.Fps)
        {
            return;
        }

        PushUndo();
        anim.Frames = frames;
        anim.Name = name;
        anim.Fps = fps;
        SetDirty(true);
        RefreshAnimations(_animList.SelectedIndex);
    }

    private void AddAnimation()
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
        _animPreview.Sprite = CurrentAnimation is { Frames.Count: > 0 } anim
            ? _sheet.Sprites[Math.Clamp(anim.Frames[_animFrame % anim.Frames.Count], 0, _sheet.Sprites.Count - 1)]
            : null;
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
        _sheet = SpriteSheet.FromJson(json);
        _canvas.Sheet = _preview.Sheet = _animPreview.Sheet = _sheet;
        SetDirty(true);
        RefreshSpriteList(index);
        RefreshAnimations(animIndex);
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
}
