using Avalonia.Input;
using Avalonia.Interactivity;
using AvaloniaEdit;
using KickStudio.Core.Editing;

namespace KickStudio.App.Editor;

/// <summary>
/// Makes Tab in the code editor jump to the next tab stop: it inserts spaces up to the next
/// multiple of the tab size, so comments line up however much code sits before them. Tab
/// characters already in a file are drawn up to the next stop too. A Tab over several selected
/// lines still indents them, and Shift+Tab still outdents.
/// </summary>
internal sealed class TabStopSupport
{
    private readonly TextEditor _editor;
    private readonly TabStopElementGenerator _generator = new();
    private readonly Func<bool> _isCompletionOpen;

    public TabStopSupport(TextEditor editor, Func<bool> isCompletionOpen)
    {
        _editor = editor;
        _isCompletionOpen = isCompletionOpen;
        editor.Options.ConvertTabsToSpaces = true;
        editor.TextArea.TextView.ElementGenerators.Insert(0, _generator);
        editor.TextArea.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        TabSize = TabStops.DefaultSize;
    }

    public int TabSize
    {
        get => _generator.TabSize;
        set
        {
            value = TabStops.Clamp(value);
            _generator.TabSize = value;
            _editor.Options.IndentationSize = value;
            _editor.TextArea.TextView.Redraw();
        }
    }

    /// <summary>Replaces the selection (or inserts at the caret) with spaces up to the next tab stop.</summary>
    public void InsertTab()
    {
        var area = _editor.TextArea;
        var document = area.Document;
        var start = area.Selection.IsEmpty ? area.Caret.Offset : area.Selection.SurroundingSegment.Offset;
        var line = document.GetLineByOffset(start);
        var column = TabStops.ColumnAfter(document.GetText(line.Offset, start - line.Offset), TabSize);
        area.Selection.ReplaceSelectionWithText(new string(' ', TabStops.ColumnsToNextStop(column, TabSize)));
        area.Caret.BringCaretToView();
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Tab || e.KeyModifiers != KeyModifiers.None || _isCompletionOpen()
            || _editor.IsReadOnly || _editor.TextArea.Selection.IsMultiline)
        {
            return;
        }

        InsertTab();
        e.Handled = true;
    }
}
