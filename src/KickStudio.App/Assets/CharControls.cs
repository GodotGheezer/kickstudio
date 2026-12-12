using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using KickStudio.Core.Assets;

namespace KickStudio.App.Assets;

/// <summary>Shared drawing for chars in the charset editor.</summary>
internal static class CharDrawing
{
    private static readonly IBrush[] Brushes = Enumerable.Range(0, 16).Select(i => SpriteCanvas.BrushFor((byte)i)).ToArray();

    public static IBrush Brush(byte colour) => Brushes[colour & 15];

    /// <summary>Draws char <paramref name="index"/> with its top-left at (x, y), each hires pixel <paramref name="scale"/> units wide.</summary>
    public static void DrawChar(DrawingContext context, CharSet set, int index, double x, double y, double scale, int ecmBackground = 0)
    {
        context.FillRectangle(Brush(set.ColourOf(index, 0, ecmBackground)), new Rect(x, y, 8 * scale, 8 * scale));
        var width = set.PixelWidth(index);
        var pw = 8 * scale / width;
        for (var py = 0; py < 8; py++)
        {
            for (var px = 0; px < width; px++)
            {
                var value = set.GetPixel(index, px, py);
                if (value != 0)
                {
                    context.FillRectangle(Brush(set.ColourOf(index, value, ecmBackground)), new Rect(x + (px * pw), y + (py * scale), pw, scale));
                }
            }
        }
    }
}

/// <summary>The big editable view of one char. Left button paints with <see cref="Pen"/>, right button erases.</summary>
public sealed class CharCanvas : Control
{
    private static readonly IPen GridPen = new Pen(new SolidColorBrush(Color.FromArgb(0x50, 0x80, 0x80, 0x80)), 1);
    private bool _painting;
    private int _strokeValue;
    private (int X, int Y)? _last;

    public CharSet? Set { get; set; }

    /// <summary>In ECM mode, which of the four backgrounds ($d021-$d024) to draw clear pixels with.</summary>
    public int EcmBackground { get; set; }

    public int Index { get; set; }

    public int Pen { get; set; } = 1;

    public event Action? StrokeStarting;

    public event Action? PixelsChanged;

    public event Action<(int X, int Y)?>? Hover;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (double.IsInfinity(availableSize.Width) || double.IsInfinity(availableSize.Height))
        {
            return new Size(256, 256);
        }

        var side = Math.Max(8, Math.Floor(Math.Min(availableSize.Width, availableSize.Height) / 8) * 8);
        return new Size(side, side);
    }

    private (double Scale, double OffX, double OffY) Layout()
    {
        var scale = Math.Max(1, Math.Floor(Math.Min(Bounds.Width, Bounds.Height) / 8));
        return (scale, Math.Floor((Bounds.Width - (8 * scale)) / 2), Math.Floor((Bounds.Height - (8 * scale)) / 2));
    }

    public override void Render(DrawingContext context)
    {
        if (Set is null || Index >= Set.Count)
        {
            return;
        }

        var (scale, ox, oy) = Layout();
        CharDrawing.DrawChar(context, Set, Index, ox, oy, scale, EcmBackground);
        var width = Set.PixelWidth(Index);
        var pw = 8 * scale / width;
        for (var x = 0; x <= width; x++)
        {
            context.DrawLine(GridPen, new Point(ox + (x * pw) + 0.5, oy), new Point(ox + (x * pw) + 0.5, oy + (8 * scale)));
        }

        for (var y = 0; y <= 8; y++)
        {
            context.DrawLine(GridPen, new Point(ox, oy + (y * scale) + 0.5), new Point(ox + (8 * scale), oy + (y * scale) + 0.5));
        }
    }

    private (int X, int Y)? PixelAt(Point p)
    {
        if (Set is null)
        {
            return null;
        }

        var (scale, ox, oy) = Layout();
        var width = Set.PixelWidth(Index);
        var x = (int)Math.Floor((p.X - ox) / (8 * scale / width));
        var y = (int)Math.Floor((p.Y - oy) / scale);
        return x >= 0 && y >= 0 && x < width && y < 8 ? (x, y) : null;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Set is null)
        {
            return;
        }

        _strokeValue = e.GetCurrentPoint(this).Properties.IsRightButtonPressed ? 0 : Pen;
        _painting = true;
        _last = null;
        e.Pointer.Capture(this);
        StrokeStarting?.Invoke();
        Paint(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        Hover?.Invoke(PixelAt(e.GetPosition(this)));
        if (_painting)
        {
            Paint(e.GetPosition(this));
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _painting = false;
        e.Pointer.Capture(null);
    }

    private void Paint(Point p)
    {
        if (Set is null || PixelAt(p) is not { } pixel)
        {
            return;
        }

        var from = _last ?? pixel;
        _last = pixel;
        var changed = false;
        int x0 = from.X, y0 = from.Y, x1 = pixel.X, y1 = pixel.Y;
        int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1, dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1, err = dx + dy;
        while (true)
        {
            if (Set.GetPixel(Index, x0, y0) != _strokeValue)
            {
                Set.SetPixel(Index, x0, y0, _strokeValue);
                changed = true;
            }

            if (x0 == x1 && y0 == y1)
            {
                break;
            }

            var e2 = 2 * err;
            if (e2 >= dy)
            {
                err += dy;
                x0 += sx;
            }

            if (e2 <= dx)
            {
                err += dx;
                y0 += sy;
            }
        }

        if (changed)
        {
            InvalidateVisual();
            PixelsChanged?.Invoke();
        }
    }

    /// <summary>For tests: paints one pixel as a stroke would.</summary>
    internal void PaintPixel(int x, int y, int value)
    {
        StrokeStarting?.Invoke();
        Set?.SetPixel(Index, x, y, value);
        InvalidateVisual();
        PixelsChanged?.Invoke();
    }
}

/// <summary>All chars of the set in a 16-wide grid; click to select one.</summary>
public sealed class CharGrid : Control
{
    private const double Scale = 2;
    private const double Cell = (8 * Scale) + 2;
    private static readonly IPen SelectionPen = new Pen(Brushes.Yellow, 2);

    public CharSet? Set { get; set; }

    /// <summary>In ECM mode, which of the four backgrounds ($d021-$d024) to draw clear pixels with.</summary>
    public int EcmBackground { get; set; }

    public int Selected { get; set; }

    public event Action<int>? SelectedChanged;

    protected override Size MeasureOverride(Size availableSize) => new(16 * Cell, 16 * Cell);

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Black, new Rect(Bounds.Size));
        if (Set is null)
        {
            return;
        }

        for (var i = 0; i < Set.Count; i++)
        {
            CharDrawing.DrawChar(context, Set, i, ((i % 16) * Cell) + 1, ((i / 16) * Cell) + 1, Scale, EcmBackground);
        }

        if (Selected < Set.Count)
        {
            context.DrawRectangle(null, SelectionPen, new Rect(Selected % 16 * Cell, Selected / 16 * Cell, Cell, Cell));
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var p = e.GetPosition(this);
        var index = ((int)(p.Y / Cell) * 16) + (int)(p.X / Cell);
        if (Set is not null && p.X >= 0 && p.X < 16 * Cell && index >= 0 && index < Set.Count)
        {
            Selected = index;
            InvalidateVisual();
            SelectedChanged?.Invoke(index);
            e.Handled = true;
        }
    }
}

/// <summary>Renders text with the charset, converting letters, digits and punctuation to C64 screen codes.</summary>
public sealed class CharTextPreview : Control
{
    private const double Scale = 2;

    public CharSet? Set { get; set; }

    /// <summary>In ECM mode, which of the four backgrounds ($d021-$d024) to draw clear pixels with.</summary>
    public int EcmBackground { get; set; }

    public string Text { get; set; } = string.Empty;

    /// <summary>Screen code for a character: @ A-Z [ \ ] are 0-31, space to ? are 32-63, other values map to 0-255 modulo the set.</summary>
    public static int ScreenCode(char c) => c switch
    {
        >= 'a' and <= 'z' => c - 'a' + 1,
        >= 'A' and <= 'Z' => c - 'A' + 1,
        '@' => 0,
        '[' => 27,
        '£' => 28,
        ']' => 29,
        >= ' ' and <= '?' => c,
        _ => 32,
    };

    protected override Size MeasureOverride(Size availableSize)
    {
        var lines = Text.Split('\n');
        var width = Math.Max(1, lines.Max(l => l.Length));
        return new Size(Math.Min(40, width) * 8 * Scale, Math.Max(1, lines.Length) * 8 * Scale);
    }

    public override void Render(DrawingContext context)
    {
        if (Set is null)
        {
            return;
        }

        var lines = Text.Replace("\r", string.Empty).Split('\n');
        for (var row = 0; row < lines.Length; row++)
        {
            for (var col = 0; col < Math.Min(40, lines[row].Length); col++)
            {
                var code = ScreenCode(lines[row][col]) % Set.Count;
                CharDrawing.DrawChar(context, Set, code, col * 8 * Scale, row * 8 * Scale, Scale, EcmBackground);
            }
        }
    }
}
