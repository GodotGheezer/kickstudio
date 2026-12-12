using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;

namespace KickStudio.App.Editor;

/// <summary>
/// The gutter left of the line numbers: red dots for breakpoints, a yellow arrow for the line the debugger stopped on.
/// Breakpoints are text anchors, so they move with their line as you edit.
/// </summary>
public sealed class BreakpointMargin : AbstractMargin
{
    private const double Size = 16;
    private static readonly IBrush BreakpointBrush = new SolidColorBrush(Color.FromRgb(0xe5, 0x14, 0x00));
    private static readonly IBrush ArrowBrush = new SolidColorBrush(Color.FromRgb(0xff, 0xcc, 0x00));
    private static readonly IPen ArrowPen = new Pen(new SolidColorBrush(Color.FromRgb(0x80, 0x60, 0x00)), 1);

    private Func<IEnumerable<int>> _breakpointLines = () => [];
    private int? _currentLine;

    /// <summary>Raised with the 1-based line number when the gutter is clicked.</summary>
    public event Action<int>? LineClicked;

    public BreakpointMargin()
    {
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    public void SetSource(Func<IEnumerable<int>> breakpointLines)
    {
        _breakpointLines = breakpointLines;
        InvalidateVisual();
    }

    public int? CurrentLine
    {
        get => _currentLine;
        set
        {
            _currentLine = value;
            InvalidateVisual();
        }
    }

    protected override Size MeasureOverride(Size availableSize) => new(Size, 0);

    protected override void OnTextViewChanged(TextView oldTextView, TextView newTextView)
    {
        if (oldTextView is not null)
        {
            oldTextView.VisualLinesChanged -= OnVisualLinesChanged;
        }

        base.OnTextViewChanged(oldTextView, newTextView);
        if (newTextView is not null)
        {
            newTextView.VisualLinesChanged += OnVisualLinesChanged;
        }

        InvalidateVisual();
    }

    private void OnVisualLinesChanged(object? sender, EventArgs e) => InvalidateVisual();

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var textView = TextView;
        if (textView is not { VisualLinesValid: true })
        {
            return;
        }

        var lines = _breakpointLines().ToHashSet();
        foreach (var visualLine in textView.VisualLines)
        {
            var number = visualLine.FirstDocumentLine.LineNumber;
            var top = visualLine.GetTextLineVisualYPosition(visualLine.TextLines[0], VisualYPosition.LineTop) - textView.VerticalOffset;
            var height = visualLine.TextLines[0].Height;
            var centre = new Point(Size / 2, top + height / 2);
            if (lines.Contains(number))
            {
                var radius = Math.Min(Size, height) / 2 - 2;
                context.DrawEllipse(BreakpointBrush, null, centre, radius, radius);
            }

            if (number == _currentLine)
            {
                var half = Math.Min(Size, height) / 2 - 2;
                var arrow = new StreamGeometry();
                using (var g = arrow.Open())
                {
                    g.BeginFigure(new Point(2, centre.Y - half / 2), true);
                    g.LineTo(new Point(Size / 2, centre.Y - half / 2));
                    g.LineTo(new Point(Size / 2, centre.Y - half));
                    g.LineTo(new Point(Size - 1, centre.Y));
                    g.LineTo(new Point(Size / 2, centre.Y + half));
                    g.LineTo(new Point(Size / 2, centre.Y + half / 2));
                    g.LineTo(new Point(2, centre.Y + half / 2));
                    g.EndFigure(true);
                }

                context.DrawGeometry(ArrowBrush, ArrowPen, arrow);
            }
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (TextView is not { VisualLinesValid: true } textView || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var visualLine = textView.GetVisualLineFromVisualTop(e.GetPosition(this).Y + textView.VerticalOffset);
        if (visualLine is not null)
        {
            LineClicked?.Invoke(visualLine.FirstDocumentLine.LineNumber);
            e.Handled = true;
        }
    }
}

/// <summary>Highlights the line the debugger is stopped on.</summary>
public sealed class ExecutionLineRenderer : IBackgroundRenderer
{
    private static readonly IBrush Fill = new SolidColorBrush(Color.FromArgb(0x50, 0xff, 0xcc, 0x00));

    public int? Line { get; set; }

    public KnownLayer Layer => KnownLayer.Background;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (Line is not { } line || textView.Document is not { } document || line < 1 || line > document.LineCount || !textView.VisualLinesValid)
        {
            return;
        }

        if (textView.GetVisualLine(line) is not { } visualLine)
        {
            return;
        }

        var top = visualLine.VisualTop - textView.VerticalOffset;
        drawingContext.FillRectangle(Fill, new Rect(0, top, textView.Bounds.Width, visualLine.Height));
    }
}
