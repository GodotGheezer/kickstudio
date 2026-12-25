using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using KickStudio.Core.Build;

namespace KickStudio.App.Editor;

/// <summary>Draws the 64 KB address space with the program's memory blocks and the C64's special areas.</summary>
public sealed class MemoryBar : Control
{
    private static readonly IBrush[] BlockBrushes =
    [
        new SolidColorBrush(Color.FromRgb(0x3E, 0x9C, 0xF0)),
        new SolidColorBrush(Color.FromRgb(0x4E, 0xC9, 0xB0)),
        new SolidColorBrush(Color.FromRgb(0xC5, 0x86, 0xC0)),
        new SolidColorBrush(Color.FromRgb(0xDC, 0xDC, 0xAA)),
        new SolidColorBrush(Color.FromRgb(0xCE, 0x91, 0x78)),
    ];

    private static readonly IBrush AreaBrush = new SolidColorBrush(Color.FromArgb(0x40, 0x80, 0x80, 0x80));
    private static readonly IBrush TextBrush = new SolidColorBrush(Color.FromRgb(0xA0, 0xA0, 0xA0));
    private static readonly IPen OverlapPen = new Pen(new SolidColorBrush(Color.FromRgb(0xF1, 0x4C, 0x4C)), 2);

    private IReadOnlyList<MemoryBlock> _blocks = [];
    private IReadOnlySet<MemoryBlock> _overlapping = MemoryCheck.Empty.Overlapping;

    /// <param name="blocks">The blocks to draw.</param>
    /// <param name="overlapping">Those to outline, from <see cref="MemoryMap.Check"/>.</param>
    public void Show(IReadOnlyList<MemoryBlock> blocks, IReadOnlySet<MemoryBlock> overlapping)
    {
        _blocks = blocks;
        _overlapping = overlapping;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        const double barTop = 4, barHeight = 28;
        var width = Bounds.Width;
        double X(int address) => address / 65536.0 * width;

        context.FillRectangle(new SolidColorBrush(Color.FromRgb(0x25, 0x25, 0x26)), new Rect(0, barTop, width, barHeight));
        foreach (var area in MemoryMap.SpecialAreas)
        {
            context.FillRectangle(AreaBrush, new Rect(X(area.Start), barTop, Math.Max(1, X(area.End + 1) - X(area.Start)), barHeight));
        }

        var real = _blocks.Where(b => !b.IsEmpty).ToList();
        for (var i = 0; i < real.Count; i++)
        {
            var b = real[i];
            var rect = new Rect(X(b.Start), barTop + (b.IsVirtual ? barHeight / 2 : 0), Math.Max(2, X(b.End + 1) - X(b.Start)), b.IsVirtual ? barHeight / 2 : barHeight);
            context.FillRectangle(BlockBrushes[i % BlockBrushes.Length], rect);
            if (_overlapping.Contains(b))
            {
                context.DrawRectangle(null, OverlapPen, rect);
            }
        }

        for (var address = 0; address <= 0x10000; address += 0x1000)
        {
            var x = Math.Min(X(address), width - 1);
            context.DrawLine(new Pen(TextBrush, 0.5), new Point(x, barTop + barHeight), new Point(x, barTop + barHeight + 4));
            if (address % 0x4000 == 0 && address < 0x10000)
            {
                var label = new FormattedText(string.Create(CultureInfo.InvariantCulture, $"${address:x4}"), CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight, Typeface.Default, 11, TextBrush);
                context.DrawText(label, new Point(x + 2, barTop + barHeight + 4));
            }
        }
    }

    protected override Size MeasureOverride(Size availableSize) => new(0, 52);
}
