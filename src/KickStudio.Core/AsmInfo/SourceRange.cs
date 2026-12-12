using System.Globalization;

namespace KickStudio.Core.AsmInfo;

/// <summary>
/// A range of characters in a source file, as written by Kick Assembler's -asminfo output:
/// "startline,startposition,endline,endposition,fileindex". Lines and positions are 1-based.
/// </summary>
public readonly record struct SourceRange(int StartLine, int StartColumn, int EndLine, int EndColumn, int FileIndex)
{
    public static bool TryParse(string text, out SourceRange range)
    {
        range = default;
        var parts = text.Split(',');
        if (parts.Length != 5)
        {
            return false;
        }

        var values = new int[5];
        for (var i = 0; i < 5; i++)
        {
            if (!int.TryParse(parts[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out values[i]))
            {
                return false;
            }
        }

        range = new SourceRange(values[0], values[1], values[2], values[3], values[4]);
        return true;
    }

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{StartLine},{StartColumn},{EndLine},{EndColumn},{FileIndex}");
}
