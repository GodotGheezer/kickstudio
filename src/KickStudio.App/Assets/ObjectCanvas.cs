using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using KickStudio.Core.Assets;

namespace KickStudio.App.Assets;

/// <summary>How the layers other than the one being painted are drawn.</summary>
public enum OtherLayers
{
    Show,
    Dim,
    Hide,
}

/// <summary>
/// Draws a <see cref="SpriteObject"/> (panels and stacked layers) in hires pixels, and paints the active layer:
/// the click lands on whichever sprite of that layer is under the pointer. Left button paints, right button erases.
/// </summary>
public sealed class ObjectCanvas : Control
{
    private static readonly IPen GridPen = new Pen(new SolidColorBrush(Color.FromArgb(0x40, 0x80, 0x80, 0x80)), 1);
    private static readonly IPen CellPen = new Pen(new SolidColorBrush(Color.FromArgb(0x60, 0xa0, 0xa0, 0xa0)), 1);
    private static readonly IPen PanelPen = new Pen(new SolidColorBrush(Color.FromArgb(0xd0, 0xff, 0xc0, 0x40)), 1);
    private bool _painting;
    private (int X, int Y)? _last;
    private bool _erase;

    public SpriteSheet? Sheet { get; set; }

    public SpriteObject? Object { get; set; }

    public int ActiveLayer { get; set; }

    public OtherLayers Others { get; set; } = OtherLayers.Show;

    /// <summary>The pen as a role: 0 erase, 1 sprite colour, 2 multicolour 1, 3 multicolour 2.</summary>
    public int PenRole { get; set; } = 1;

    public bool Interactive { get; set; } = true;

    public bool ShowGrid { get; set; } = true;

    public event Action? StrokeStarting;

    public event Action? PixelsChanged;

    /// <summary>The sprite and pixel under the pointer on the active layer, or null.</summary>
    public event Action<(int Sprite, int X, int Y)?>? Hover;

    protected override Size MeasureOverride(Size availableSize)
    {
        var (w, h) = Object?.Size ?? (48, 42);
        if (double.IsInfinity(availableSize.Width) || double.IsInfinity(availableSize.Height))
        {
            return new Size(w * 4, h * 4);
        }

        var scale = Math.Max(1, Math.Floor(Math.Min(availableSize.Width / w, availableSize.Height / h)));
        return new Size(w * scale, h * scale);
    }

    private (double Scale, double OffsetX, double OffsetY) Layout()
    {
        var (w, h) = Object?.Size ?? (48, 42);
        var scale = Math.Max(1, Math.Floor(Math.Min(Bounds.Width / w, Bounds.Height / h)));
        return (scale, Math.Floor((Bounds.Width - (w * scale)) / 2), Math.Floor((Bounds.Height - (h * scale)) / 2));
    }

    public override void Render(DrawingContext context)
    {
        if (Sheet is null || Object is null)
        {
            return;
        }

        var (scale, offX, offY) = Layout();
        var (w, h) = Object.Size;
        var (originX, originY) = Object.Origin;
        context.FillRectangle(SpriteCanvas.BrushFor(Sheet.BackgroundColor), new Rect(offX, offY, w * scale, h * scale));

        // Back layer first, so the front layer (layer 0, the lowest hardware sprites) ends up on top.
        for (var layer = Object.Layers.Count - 1; layer >= 0; layer--)
        {
            if (layer != ActiveLayer && Others == OtherLayers.Hide)
            {
                continue;
            }

            using var opacity = layer != ActiveLayer && Others == OtherLayers.Dim ? context.PushOpacity(0.35) : (IDisposable?)null;
            DrawLayer(context, layer, scale, offX - (originX * scale), offY - (originY * scale));
        }

        if (!ShowGrid || ActiveLayer >= Object.Layers.Count)
        {
            return;
        }

        var active = Object.Layers[ActiveLayer];
        var lx = offX + ((active.OffsetX - originX) * scale);
        var ly = offY + ((active.OffsetY - originY) * scale);
        var lw = Object.Columns * Sprite.Width;
        var lh = Object.Rows * Sprite.Height;
        var multicolor = active.Sprites.Any(i => i >= 0 && i < Sheet.Sprites.Count && Sheet.Sprites[i].Multicolor);
        if (scale >= 4)
        {
            var step = multicolor ? 2 : 1;
            for (var x = 0; x <= lw; x += step)
            {
                var pen = x % Sprite.Width == 0 ? PanelPen : x % 8 == 0 ? CellPen : GridPen;
                context.DrawLine(pen, new Point(lx + (x * scale) + 0.5, ly), new Point(lx + (x * scale) + 0.5, ly + (lh * scale)));
            }

            for (var y = 0; y <= lh; y++)
            {
                var pen = y % Sprite.Height == 0 ? PanelPen : GridPen;
                context.DrawLine(pen, new Point(lx, ly + (y * scale) + 0.5), new Point(lx + (lw * scale), ly + (y * scale) + 0.5));
            }
        }
        else
        {
            for (var c = 0; c <= Object.Columns; c++)
            {
                context.DrawLine(PanelPen, new Point(lx + (c * Sprite.Width * scale) + 0.5, ly), new Point(lx + (c * Sprite.Width * scale) + 0.5, ly + (lh * scale)));
            }

            for (var r = 0; r <= Object.Rows; r++)
            {
                context.DrawLine(PanelPen, new Point(lx, ly + (r * Sprite.Height * scale) + 0.5), new Point(lx + (lw * scale), ly + (r * Sprite.Height * scale) + 0.5));
            }
        }
    }

    private void DrawLayer(DrawingContext context, int layer, double scale, double baseX, double baseY)
    {
        var l = Object!.Layers[layer];
        for (var cell = 0; cell < Math.Min(l.Sprites.Count, Object.Columns * Object.Rows); cell++)
        {
            var index = l.Sprites[cell];
            if (index < 0 || index >= Sheet!.Sprites.Count)
            {
                continue;
            }

            var sprite = Sheet.Sprites[index];
            var sx = baseX + ((((cell % Object.Columns) * Sprite.Width) + l.OffsetX) * scale);
            var sy = baseY + ((((cell / Object.Columns) * Sprite.Height) + l.OffsetY) * scale);
            var pw = scale * (sprite.Multicolor ? 2 : 1);
            var brushes = new IBrush[4];
            for (var v = 1; v < 4; v++)
            {
                brushes[v] = SpriteCanvas.BrushFor(SpriteSheet.ColourOf(Sheet, sprite, v));
            }

            for (var y = 0; y < Sprite.Height; y++)
            {
                for (var x = 0; x < sprite.PixelWidth; x++)
                {
                    var value = sprite.GetPixel(x, y);
                    if (value != 0)
                    {
                        context.FillRectangle(brushes[value], new Rect(sx + (x * pw), sy + (y * scale), pw, scale));
                    }
                }
            }
        }
    }

    /// <summary>Object coordinates (hires pixels) under a point.</summary>
    private (int X, int Y)? PointAt(Point p)
    {
        if (Object is null)
        {
            return null;
        }

        var (scale, offX, offY) = Layout();
        var (originX, originY) = Object.Origin;
        var (w, h) = Object.Size;
        var x = (int)Math.Floor((p.X - offX) / scale);
        var y = (int)Math.Floor((p.Y - offY) / scale);
        return x >= 0 && y >= 0 && x < w && y < h ? (x + originX, y + originY) : null;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!Interactive || Object is null)
        {
            return;
        }

        _erase = e.GetCurrentPoint(this).Properties.IsRightButtonPressed;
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
        var point = PointAt(e.GetPosition(this));
        Hover?.Invoke(point is { } p && Sheet is not null ? Object?.Locate(Sheet, ActiveLayer, p.X, p.Y) : null);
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

    private void Paint(Point p)
    {
        if (PointAt(p) is not { } point)
        {
            return;
        }

        var from = _last ?? point;
        _last = point;
        var changed = false;
        int x0 = from.X, y0 = from.Y, x1 = point.X, y1 = point.Y;
        int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1, dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1, err = dx + dy;
        while (true)
        {
            changed |= SetAt(x0, y0, _erase ? 0 : PenRole);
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

    /// <summary>Sets the active layer's pixel at object coordinates to a pen role. Returns whether it changed.</summary>
    private bool SetAt(int x, int y, int role)
    {
        if (Sheet is null || Object?.Locate(Sheet, ActiveLayer, x, y) is not { } hit)
        {
            return false;
        }

        var sprite = Sheet.Sprites[hit.Sprite];
        var value = SpriteEditorView.PenValue(role, sprite.Multicolor);
        if (!sprite.Multicolor && role >= 2)
        {
            return false; // multicolour pens do nothing on a hires layer
        }

        if (sprite.GetPixel(hit.X, hit.Y) == value)
        {
            return false;
        }

        sprite.SetPixel(hit.X, hit.Y, value);
        return true;
    }

    /// <summary>For tests: paints one point (object coordinates) as a stroke would.</summary>
    internal void PaintPoint(int x, int y, int role)
    {
        StrokeStarting?.Invoke();
        if (SetAt(x, y, role))
        {
            InvalidateVisual();
            PixelsChanged?.Invoke();
        }
    }
}
