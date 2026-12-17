using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using KickStudio.App.Editor;

namespace KickStudio.App.Tests;

public class TabStopTests
{
    private static (Window Window, TextEditor Editor, TabStopSupport Tabs) Open(string text, int tabSize = 4)
    {
        var editor = new TextEditor { Document = new TextDocument(text), FontFamily = "monospace" };
        var tabs = new TabStopSupport(editor, () => false) { TabSize = tabSize };
        var window = new Window { Content = editor, Width = 600, Height = 300 };
        window.Show();
        editor.TextArea.Focus();
        return (window, editor, tabs);
    }

    [AvaloniaFact]
    public void TabPadsWithSpacesToTheNextStopWhereverTheCaretIs()
    {
        var (window, editor, _) = Open("lda #1\nsta $d020\nrts");
        var lines = editor.Document.Lines;

        editor.CaretOffset = lines[0].EndOffset;
        window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");
        editor.CaretOffset = lines[1].EndOffset;
        window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");
        editor.CaretOffset = lines[2].EndOffset;
        window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");
        window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");

        Assert.Equal("lda #1  \nsta $d020   \nrts     ", editor.Document.Text);
        Assert.Equal(editor.Document.TextLength, editor.CaretOffset);
    }

    [AvaloniaFact]
    public void TabOverSeveralLinesStillIndentsThem()
    {
        var (window, editor, _) = Open("a\nb\nc", tabSize: 2);
        editor.Select(0, editor.Document.TextLength);
        window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, "\t");
        Assert.Equal("  a\n  b\n  c", editor.Document.Text);
    }

    [AvaloniaFact]
    public void TabCharactersAreDrawnUpToTheNextStop()
    {
        var (window, editor, tabs) = Open("a\tx\nabc\tx\n\tx");
        window.UpdateLayout();
        foreach (var line in editor.Document.Lines)
        {
            var visual = editor.TextArea.TextView.GetOrConstructVisualLine(line);
            var x = editor.Document.GetText(line).IndexOf('x');
            Assert.Equal(4, visual.GetVisualColumn(x));
        }

        tabs.TabSize = 8;
        window.UpdateLayout();
        var first = editor.TextArea.TextView.GetOrConstructVisualLine(editor.Document.Lines[0]);
        Assert.Equal(8, first.GetVisualColumn(2));
    }
}
