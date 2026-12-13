using Marshal = System.Runtime.InteropServices.Marshal;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using KickStudio.Core.Assets;

namespace KickStudio.App.Assets;

/// <summary>A managed BGRA pixel buffer with a bitmap that shows it.</summary>
public sealed class PixelImage : IDisposable
{
    private static readonly int[] Palette = C64Palette.Rgb.Select(c => unchecked((int)(0xff000000 | c))).ToArray();

    public PixelImage(int width, int height)
    {
        Width = Math.Max(1, width);
        Height = Math.Max(1, height);
        Pixels = new int[Width * Height];
        Bitmap = new WriteableBitmap(new PixelSize(Width, Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
    }

    public int Width { get; }

    public int Height { get; }

    public int[] Pixels { get; }

    public WriteableBitmap Bitmap { get; }

    public void Set(int x, int y, byte colour) => Pixels[(y * Width) + x] = Palette[colour & 15];

    public void Flush()
    {
        using var fb = Bitmap.Lock();
        if (fb.RowBytes == Width * 4)
        {
            Marshal.Copy(Pixels, 0, fb.Address, Pixels.Length);
            return;
        }

        for (var y = 0; y < Height; y++)
        {
            Marshal.Copy(Pixels, y * Width, fb.Address + (y * fb.RowBytes), Width);
        }
    }

    public void Dispose() => Bitmap.Dispose();
}

/// <summary>Draws tiles and screen cells into a <see cref="PixelImage"/> the way the VIC-II shows them.</summary>
public static class TileRender
{
    public static void DrawCell(PixelImage image, CharSet set, int screenCode, byte colour, int px, int py)
    {
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 8; x++)
            {
                image.Set(px + x, py + y, set.ScreenPixel(screenCode, colour, x, y));
            }
        }
    }

    public static void DrawTile(PixelImage image, TileMap map, CharSet set, int tile, int px, int py)
    {
        var t = map.Tiles[tile];
        for (var cy = 0; cy < map.TileHeight; cy++)
        {
            for (var cx = 0; cx < map.TileWidth; cx++)
            {
                var k = (cy * map.TileWidth) + cx;
                DrawCell(image, set, t.Chars[k], map.CellColor(tile, k, set), px + (cx * 8), py + (cy * 8));
            }
        }
    }
}

/// <summary>
/// Shows a <see cref="PixelImage"/> made of equal cells, zoomed with sharp pixels, with an optional grid and a highlighted cell.
/// Reports presses and drags by cell.
/// </summary>
public class CellImageControl : Control
{
    private static readonly IPen GridPen = new Pen(new SolidColorBrush(Color.FromArgb(0x60, 0x80, 0x80, 0x80)), 1);
    private static readonly IPen SelectionPen = new Pen(Brushes.Yellow, 2);
    private static readonly IPen RegionPen = new Pen(Brushes.White, 1, new DashStyle([3, 3], 0));
    private bool _dragging;

    public CellImageControl()
    {
        RenderOptions.SetBitmapInterpolationMode(this, Avalonia.Media.Imaging.BitmapInterpolationMode.None);
        ClipToBounds = true;
    }

    public PixelImage? Image { get; set; }

    /// <summary>Size of one cell in image pixels.</summary>
    public int CellWidth { get; set; } = 8;

    public int CellHeight { get; set; } = 8;

    /// <summary>Screen pixels per image pixel. 0 fits the control.</summary>
    public double Zoom { get; set; } = 2;

    public bool ShowGrid { get; set; } = true;

    /// <summary>Grid spacing in image pixels when it differs from the cell size, such as 8x8 attribute cells over single pixels. 0 uses the cell size.</summary>
    public int GridWidth { get; set; }

    public int GridHeight { get; set; }

    public (int X, int Y)? Highlight { get; set; }

    /// <summary>A rectangle of cells (inclusive corners) drawn with a dashed outline, such as a selection.</summary>
    public (int X0, int Y0, int X1, int Y1)? Region { get; set; }

    /// <summary>Takes keyboard focus when clicked, so the owner can handle typing.</summary>
    public bool TakesFocus { get; set; }

    public int Columns => Image is null ? 0 : Image.Width / CellWidth;

    public int Rows => Image is null ? 0 : Image.Height / CellHeight;

    /// <summary>Cell, right button, and whether this is the start of a drag.</summary>
    public event Action<(int X, int Y), bool, bool>? CellPressed;

    public event Action<(int X, int Y)?>? Hover;

    /// <summary>The end of a press or drag.</summary>
    public event Action? Released;

    protected double Scale => Zoom > 0 || Image is null
        ? Zoom
        : Math.Max(1, Math.Floor(Math.Min(Bounds.Width / Image.Width, Bounds.Height / Image.Height)));

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Image is null)
        {
            return new Size(16, 16);
        }

        if (Zoom > 0)
        {
            return new Size(Image.Width * Zoom, Image.Height * Zoom);
        }

        var w = double.IsInfinity(availableSize.Width) ? Image.Width * 8 : availableSize.Width;
        var h = double.IsInfinity(availableSize.Height) ? Image.Height * 8 : availableSize.Height;
        var s = Math.Max(1, Math.Floor(Math.Min(w / Image.Width, h / Image.Height)));
        return new Size(Image.Width * s, Image.Height * s);
    }

    public override void Render(DrawingContext context)
    {
        if (Image is null)
        {
            return;
        }

        var s = Scale;
        var size = new Rect(0, 0, Image.Width * s, Image.Height * s);
        context.DrawImage(Image.Bitmap, new Rect(0, 0, Image.Width, Image.Height), size);
        var cw = CellWidth * s;
        var ch = CellHeight * s;
        var gw = (GridWidth > 0 ? GridWidth : CellWidth) * s;
        var gh = (GridHeight > 0 ? GridHeight : CellHeight) * s;
        if (ShowGrid && gw >= 6 && gh >= 6)
        {
            for (var x = 0.0; x <= size.Width + 0.1; x += gw)
            {
                context.DrawLine(GridPen, new Point(x + 0.5, 0), new Point(x + 0.5, size.Height));
            }

            for (var y = 0.0; y <= size.Height + 0.1; y += gh)
            {
                context.DrawLine(GridPen, new Point(0, y + 0.5), new Point(size.Width, y + 0.5));
            }
        }

        if (Highlight is { } h && h.X < Columns && h.Y < Rows)
        {
            context.DrawRectangle(null, SelectionPen, new Rect(h.X * cw, h.Y * ch, cw, ch));
        }

        if (Region is { } r)
        {
            var left = Math.Min(r.X0, r.X1);
            var top = Math.Min(r.Y0, r.Y1);
            var rect = new Rect(left * cw, top * ch, (Math.Abs(r.X1 - r.X0) + 1) * cw, (Math.Abs(r.Y1 - r.Y0) + 1) * ch);
            context.DrawRectangle(null, new Pen(Brushes.Black, 1), rect);
            context.DrawRectangle(null, RegionPen, rect);
        }
    }

    public (int X, int Y)? CellAt(Point p)
    {
        if (Image is null)
        {
            return null;
        }

        var s = Scale;
        var x = (int)Math.Floor(p.X / (CellWidth * s));
        var y = (int)Math.Floor(p.Y / (CellHeight * s));
        return x >= 0 && y >= 0 && x < Columns && y < Rows ? (x, y) : null;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (CellAt(e.GetPosition(this)) is not { } cell)
        {
            return;
        }

        var right = e.GetCurrentPoint(this).Properties.IsRightButtonPressed;
        _dragging = !right;
        if (TakesFocus)
        {
            Focusable = true;
            Focus();
        }

        e.Pointer.Capture(this);
        CellPressed?.Invoke(cell, right, true);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var cell = CellAt(e.GetPosition(this));
        Hover?.Invoke(cell);
        if (_dragging && cell is { } c)
        {
            CellPressed?.Invoke(c, false, false);
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _dragging = false;
        Released?.Invoke();
        e.Pointer.Capture(null);
    }
}
