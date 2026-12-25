using System.Text.RegularExpressions;
using AvaloniaEdit.Document;
using KickStudio.Core.Basic;

namespace KickStudio.App.Editor;

/// <summary>Completion for KickStudio BASIC: its words, and the names of the project's assets.</summary>
public static partial class KsbCompletion
{
    private static readonly IReadOnlyList<(string Word, string Description)> Words =
    [
        ("BACKGROUND", "BACKGROUND colour\nSets the background colour, 0 to 15"),
        ("BORDER", "BORDER colour\nSets the border colour, 0 to 15"),
        ("DRAW", "DRAW map, row\nClears the screen and draws a tile map. The row is 0 without one"),
        ("FLAGS", "FLAGS(column, row)\nThe flags of the tile at a place on the screen"),
        ("HIT", "HIT(sprite)\nTrue when the sprite touches another sprite"),
        ("HITBG", "HITBG(sprite)\nTrue when the sprite touches the picture behind it"),
        ("JOY", "JOY(port, direction)\nTrue while the joystick is held. The port is 1 or 2, the direction UP, DOWN, LEFT, RIGHT or FIRE"),
        ("MUSIC", "MUSIC tune, or MUSIC OFF\nStarts a tune, or stops the music"),
        ("PRINT", "PRINT text; number\nPRINT AT column, row; text prints at a place on the screen"),
        ("RANDOM", "RANDOM(n)\nA random whole number from 0 to n - 1"),
        ("SHOW", "SHOW picture\nShows a PETSCII screen or a bitmap"),
        ("SOUND", "SOUND effect\nPlays a sound effect"),
        ("SPRITE", "SPRITE number, sprite, x, y\nShows hardware sprite 0 to 7. An animation takes a frame: SPRITE 1, SHEET.WALK(F), X, Y\nSPRITE number OFF hides it, and SPRITE OFF hides them all"),
        ("VSYNC", "VSYNC\nWaits for the next frame: 50 a second on PAL, 60 on NTSC"),
    ];

    /// <summary>What can go in place of <paramref name="prefix"/>. Small letters stay small.</summary>
    public static IEnumerable<KickAssCompletionData> For(string prefix, IEnumerable<(string Name, string Description)> assets)
    {
        var small = !prefix.Any(char.IsUpper);
        var described = Words.Select(w => w.Word).ToHashSet();
        return Words
            .Concat(KsbLanguage.Words.Where(w => !described.Contains(w)).Select(w => (w, "KickStudio BASIC")))
            .Where(w => w.Item1.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Concat(assets.Where(a => KickAssCompletionData.Matches(a.Name, prefix) || a.Name.Contains("." + prefix, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(w => w.Item1.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(w => w.Item1, StringComparer.Ordinal)
            .Select(w => new KickAssCompletionData(small ? w.Item1.ToLowerInvariant() : w.Item1, w.Item2));
    }

    /// <summary>True inside a text or a comment, where nothing needs completing.</summary>
    public static bool IsInTextOrComment(string lineBeforeCaret) =>
        TextOrComment().IsMatch(Quoted().Replace(lineBeforeCaret, string.Empty));

    /// <summary>True between ASM and END ASM, where the code is for Kick Assembler.</summary>
    public static bool IsInAsmBlock(TextDocument document, int offset)
    {
        for (var line = document.GetLineByOffset(offset).PreviousLine; line is not null; line = line.PreviousLine)
        {
            var match = AsmLine().Match(document.GetText(line));
            if (match.Success)
            {
                return !match.Groups["end"].Success;
            }
        }

        return false;
    }

    [GeneratedRegex("\"[^\"]*\"")]
    private static partial Regex Quoted();

    [GeneratedRegex(@"[""']|\bREM\b", RegexOptions.IgnoreCase)]
    private static partial Regex TextOrComment();

    [GeneratedRegex(@"^\s*(?<end>END\s+)?ASM\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex AsmLine();
}
