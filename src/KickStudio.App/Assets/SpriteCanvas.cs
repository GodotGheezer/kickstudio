using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using KickStudio.Core.Assets;

namespace KickStudio.App.Assets;

/// <summary>
/// Draws a sprite with real C64 colours and, when <see cref="Interactive"/>, lets you paint it:
/// left button paints with <see cref="Pen"/>, right button erases.
/// </summary>
public sealed class SpriteCanvas : Control
{
    private static readonly IPen GridPen = new Pen(new SolidColorBrush(Color.FromArgb(0x40, 0x80, 0x80, 0x80)), 1);
    private static readonly IPen CellPen = new Pen(new SolidColorBrush(Color.FromArgb(0x70, 0xa0, 0xa0, 0xa0)), 1);
    private bool _painting;
    private (int X, int Y)? _lastPixel;
    private int _strokeValue;

    public SpriteSheet? Sheet { get; set; }

    public Sprite? Sprite { get; set; }

    /// <summary>The pixel value to paint: 0-1 in hires, 0-3 in multicolour.</summary>
    public int Pen { get; set; } = 1;

    public bool Interactive { get; set; } = true;

    public bool ShowGrid { get; set; } = true;

    /// <summary>Preview the sprite as if $d017/$d01d expansion were on.</summary>
    public bool ExpandX { get; set; }

    public bool ExpandY { get; set; }

    /// <summary>Raised once at the start of each stroke, before the first pixel changes (for undo).</summary>
    public event Action? StrokeStarting;

    /// <summary>Raised after pixels change.</summary>
    public event Action? PixelsChanged;

    /// <summary>Raised with the pixel under the pointer, or null when it leaves.</summary>
    public event Action<(int X, int Y)?>? Hover;

    public static IBrush BrushFor(byte colour) =>
        new SolidColorBrush(Color.FromRgb((byte)(C64Palette.Rgb[colour & 15] >> 16), (byte)(C64Palette.Rgb[colour & 15] >> 8), (byte)C64Palette.Rgb[colour & 15]));

    public static byte ColourOf(SpriteSheet sheet, Sprite sprite, int value) => sprite.Multicolor
        ? value switch { 1 => sheet.MultiColor1, 2 => sprite.Color, 3 => sheet.MultiColor2, _ => sheet.BackgroundColor }
        : value != 0 ? sprite.Color : sheet.BackgroundColor;

    protected override Size MeasureOverride(Size availableSize)
    {
        var w = Sprite.Width * (ExpandX ? 2 : 1);
        var h = Sprite.Height * (ExpandY ? 2 : 1);
        if (double.IsInfinity(availableSize.Width) || double.IsInfinity(availableSize.Height))
        {
            return new Size(w * 4, h * 4);
        }

        var scale = Math.Max(1, Math.Floor(Math.Min(availableSize.Width / w, availableSize.Height / h)));
        return new Size(w * scale, h * scale);
    }

    private (double PixelW, double PixelH, double OffsetX, double OffsetY) Layout()
    {
        if (Sprite is null)
        {
            return (1, 1, 0, 0);
        }

        var w = Sprite.Width * (ExpandX ? 2 : 1);
        var h = Sprite.Height * (ExpandY ? 2 : 1);
        var scale = Math.Max(1, Math.Floor(Math.Min(Bounds.Width / w, Bounds.Height / h)));
        var pixelW = scale * (ExpandX ? 2 : 1) * (Sprite.Multicolor ? 2 : 1);
        var pixelH = scale * (ExpandY ? 2 : 1);
        var offX = Math.Floor((Bounds.Width - (w * scale)) / 2);
        var offY = Math.Floor((Bounds.Height - (h * scale)) / 2);
        return (pixelW, pixelH, offX, offY);
    }

    public override void Render(DrawingContext context)
    {
        if (Sheet is null || Sprite is null)
        {
            return;
        }

        var (pw, ph, ox, oy) = Layout();
        var width = Sprite.PixelWidth;
        context.FillRectangle(BrushFor(Sheet.BackgroundColor), new Rect(ox, oy, pw * width, ph * Sprite.Height));
        var brushes = new IBrush[4];
        for (var v = 0; v < 4; v++)
        {
            brushes[v] = BrushFor(ColourOf(Sheet, Sprite, v));
        }

        for (var y = 0; y < Sprite.Height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var value = Sprite.GetPixel(x, y);
                if (value != 0)
                {
                    context.FillRectangle(brushes[value], new Rect(ox + (x * pw), oy + (y * ph), pw, ph));
                }
            }
        }

        if (!ShowGrid || pw < 4)
        {
            return;
        }

        for (var x = 0; x <= width; x++)
        {
            var pen = x % (Sprite.Multicolor ? 4 : 8) == 0 ? CellPen : GridPen;
            context.DrawLine(pen, new Point(ox + (x * pw) + 0.5, oy), new Point(ox + (x * pw) + 0.5, oy + (ph * Sprite.Height)));
        }

        for (var y = 0; y <= Sprite.Height; y++)
        {
            context.DrawLine(GridPen, new Point(ox, oy + (y * ph) + 0.5), new Point(ox + (pw * width), oy + (y * ph) + 0.5));
        }
    }

    private (int X, int Y)? PixelAt(Point p)
    {
        if (Sprite is null)
        {
            return null;
        }

        var (pw, ph, ox, oy) = Layout();
        var x = (int)Math.Floor((p.X - ox) / pw);
        var y = (int)Math.Floor((p.Y - oy) / ph);
        return x >= 0 && y >= 0 && x < Sprite.PixelWidth && y < Sprite.Height ? (x, y) : null;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!Interactive || Sprite is null)
        {
            return;
        }

        var props = e.GetCurrentPoint(this).Properties;
        _strokeValue = props.IsRightButtonPressed ? 0 : Math.Clamp(Pen, 0, Sprite.Multicolor ? 3 : 1);
        _painting = true;
        _lastPixel = null;
        e.Pointer.Capture(this);
        StrokeStarting?.Invoke();
        Paint(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var pixel = PixelAt(e.GetPosition(this));
        Hover?.Invoke(pixel);
        if (_painting)
        {
            Paint(e.GetPosition(this));
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        Hover?.Invoke(null);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _painting = false;
        e.Pointer.Capture(null);
    }

    /// <summary>Paints the pixel under the pointer and every pixel on the line from the previous one, so fast drags leave no gaps.</summary>
    private void Paint(Point p)
    {
        if (Sprite is null || PixelAt(p) is not { } pixel)
        {
            return;
        }

        var from = _lastPixel ?? pixel;
        _lastPixel = pixel;
        var changed = false;
        int x0 = from.X, y0 = from.Y, x1 = pixel.X, y1 = pixel.Y;
        int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1, dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1, err = dx + dy;
        while (true)
        {
            if (Sprite.GetPixel(x0, y0) != _strokeValue)
            {
                Sprite.SetPixel(x0, y0, _strokeValue);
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
        Sprite?.SetPixel(x, y, value);
        InvalidateVisual();
        PixelsChanged?.Invoke();
    }
}
