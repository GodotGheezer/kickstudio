using Avalonia;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using KickStudio.Core.Build;

namespace KickStudio.App.Editor;

/// <summary>Draws wavy underlines under the source ranges of build diagnostics.</summary>
public sealed class DiagnosticRenderer : IBackgroundRenderer
{
    private readonly List<(TextSegment Segment, DiagnosticSeverity Severity)> _markers = [];

    public KnownLayer Layer => KnownLayer.Selection;

    public void SetDiagnostics(TextDocument document, IEnumerable<Diagnostic> diagnostics)
    {
        _markers.Clear();
        foreach (var d in diagnostics)
        {
            if (d.Line < 1 || d.Line > document.LineCount)
            {
                continue;
            }

            var line = document.GetLineByNumber(d.Line);
            var start = line.Offset + Math.Clamp(d.Column - 1, 0, line.Length);
            var endLine = document.GetLineByNumber(Math.Clamp(d.EndLine, d.Line, document.LineCount));
            var end = endLine.Offset + Math.Clamp(d.EndColumn, 0, endLine.Length);
            if (end <= start)
            {
                // Underline at least the rest of the word, or one character.
                end = Math.Min(line.EndOffset, start + 1);
                if (end <= start && start > line.Offset)
                {
                    start--;
                }
            }

            _markers.Add((new TextSegment { StartOffset = start, EndOffset = Math.Max(end, start) }, d.Severity));
        }
    }

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (_markers.Count == 0 || !textView.VisualLinesValid)
        {
            return;
        }

        foreach (var (segment, severity) in _markers)
        {
            var color = severity switch
            {
                DiagnosticSeverity.Error => Color.FromRgb(0xF1, 0x4C, 0x4C),
                DiagnosticSeverity.Warning => Color.FromRgb(0xCC, 0xA7, 0x00),
                _ => Color.FromRgb(0x3E, 0x9C, 0xF0),
            };
            var pen = new Pen(new SolidColorBrush(color), 1);
            foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
            {
                var geometry = new StreamGeometry();
                using (var ctx = geometry.Open())
                {
                    var y = rect.Bottom - 1;
                    var x = rect.Left;
                    ctx.BeginFigure(new Point(x, y), false);
                    var up = true;
                    while (x < rect.Right)
                    {
                        x += 2;
                        ctx.LineTo(new Point(x, up ? y - 2 : y));
                        up = !up;
                    }

                    ctx.EndFigure(false);
                }

                drawingContext.DrawGeometry(null, pen, geometry);
            }
        }
    }
}
