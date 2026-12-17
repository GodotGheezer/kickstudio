namespace KickStudio.Core.Editing;

/// <summary>Column arithmetic for tab stops every <c>tabSize</c> columns (columns count from 0).</summary>
public static class TabStops
{
    public const int DefaultSize = 4;
    public const int MinSize = 1;
    public const int MaxSize = 16;

    public static int Clamp(int tabSize) => Math.Clamp(tabSize, MinSize, MaxSize);

    /// <summary>The display column after <paramref name="text"/>, with each tab running to the next stop.</summary>
    public static int ColumnAfter(ReadOnlySpan<char> text, int tabSize)
    {
        tabSize = Clamp(tabSize);
        var column = 0;
        foreach (var c in text)
        {
            column += c == '\t' ? ColumnsToNextStop(column, tabSize) : 1;
        }

        return column;
    }

    /// <summary>How many columns from <paramref name="column"/> to the next tab stop (always at least 1).</summary>
    public static int ColumnsToNextStop(int column, int tabSize)
    {
        tabSize = Clamp(tabSize);
        return tabSize - (column % tabSize);
    }
}
