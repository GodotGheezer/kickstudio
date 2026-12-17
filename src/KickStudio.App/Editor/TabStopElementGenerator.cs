using Avalonia.Media.TextFormatting;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using KickStudio.Core.Editing;

namespace KickStudio.App.Editor;

/// <summary>
/// Draws each tab character as blank space up to the next tab stop, the way other editors and
/// printouts show it. AvaloniaEdit 12.0 draws every tab the same fixed width wherever it sits,
/// so text after a tab did not line up with text after spaces.
/// </summary>
internal sealed class TabStopElementGenerator : VisualLineElementGenerator
{
    public int TabSize { get; set; } = TabStops.DefaultSize;

    public override int GetFirstInterestedOffset(int startOffset)
    {
        var end = CurrentContext.VisualLine.LastDocumentLine.EndOffset;
        return startOffset < end ? CurrentContext.Document.IndexOf('\t', startOffset, end - startOffset) : -1;
    }

    public override VisualLineElement? ConstructElement(int offset)
    {
        var document = CurrentContext.Document;
        if (document.GetCharAt(offset) != '\t')
        {
            return null;
        }

        var line = document.GetLineByOffset(offset);
        var column = TabStops.ColumnAfter(document.GetText(line.Offset, offset - line.Offset), TabSize);
        return new TabElement(TabStops.ColumnsToNextStop(column, TabSize));
    }

    private sealed class TabElement(int width) : VisualLineElement(width, 1)
    {
        public override TextRun CreateTextRun(int startVisualColumn, ITextRunConstructionContext context) =>
            new TextCharacters(new string(' ', VisualColumn + VisualLength - startVisualColumn), TextRunProperties);

        public override bool IsWhitespace(int visualColumn) => true;
    }
}
