using System.Text.RegularExpressions;
using AvaloniaEdit.Document;
using KickStudio.Core.Assets;
using KickStudio.Core.Basic;
using KickStudio.Core.Projects;

namespace KickStudio.App.Editor;

/// <summary>Completion for KickStudio BASIC: its words, the names of the project's assets, and those of the C64's hardware.</summary>
public static partial class KsbCompletion
{
    private static readonly IReadOnlyList<(string Word, string Description)> Words =
    [
        ("ASC", "ASC(text)\nThe code of the first character"),
        ("BEHIND", "SPRITE number BEHIND ON\nPuts a sprite behind the picture. OFF brings it back to the front"),
        ("COLOR", "SPRITE number COLOR color\nGives a sprite a color of its own, 0 to 15. SPRITE number COLOR OFF goes back to the one from the sheet"),
        ("COLORS", "SPRITE COLORS first, second\nSets the two colors that all multicolor sprites share"),
        ("SIZE", "SPRITE number SIZE width, height\nThe size of a sprite: 1 is normal and 2 is double"),
        ("ATN", "ATN(n)\nThe angle that has this tangent"),
        ("BACKGROUND", "BACKGROUND color\nSets the background color, 0 to 15\nBACKGROUND color, second, third, fourth also sets the colors that multicolor characters share"),
        ("BORDER", "BORDER color\nSets the border color, 0 to 15"),
        ("CASE", "CASE value, first TO last\nWhat SELECT CASE does for some values. CASE ELSE is for all others"),
        ("CENTER", "PRINT WRAP column, row, width, CENTER; text\nCenters each row"),
        ("CHARSET", "CHARSET name\nPRINT shows a charset of the project from now on. CHARSET OFF goes back to the C64's own"),
        ("CHR$", "CHR$(n)\nThe character with this code"),
        ("CLOSE", "CLOSE file\nCloses a file"),
        ("CLR", "CLR\nEmpties all variables"),
        ("CMD", "CMD file\nSends what PRINT writes to a file, up to the next PRINT#"),
        ("DEF", "DEF FNA(X) = X * X\nMakes a function for numbers"),
        ("DRAW", "DRAW map, row\nClears the screen and draws a tile map. The row is 0 without one"),
        ("ENUM", "ENUM LOOK, TAKE, TALK\nNumbers a list of names: 0, 1, 2. ENUM 32, STICK, BUTTON begins at 32"),
        ("FLAGS", "FLAGS(column, row)\nThe flags of the tile at a place on the screen, or in a map that scrolls"),
        ("FRE", "FRE(0)\nThe memory that is free for text"),
        ("GET", "GET text\nThe key that is pressed, or empty text. GET#file, text reads one character of a file"),
        ("HIT", "HIT(sprite)\nTrue when the sprite touches another sprite. HIT(a, b) tells about two of them"),
        ("HITBG", "HITBG(sprite)\nTrue when the sprite touches the picture behind it"),
        ("INCLUDE", "INCLUDE \"enemies.ksb\"\nPuts another .ksb file in the program at this line. Its variables, constants and labels are shared"),
        ("INPUT", "INPUT \"question\"; variable\nAsks for text or numbers. INPUT#file, variable reads a line of a file"),
        ("JOY", "JOY(port, direction)\nTrue while the joystick is held. The port is 1 or 2, the direction UP, DOWN, LEFT, RIGHT or FIRE"),
        ("KEY", "KEY(\"W\")\nTrue while a key is held, also several at once. Other keys have names in braces, such as KEY(\"{space}\") or KEY(\"{shift}\")"),
        ("LEFT$", "LEFT$(text, count)\nThe first characters of a text"),
        ("LEN", "LEN(text)\nHow many characters a text has"),
        ("LOAD", "LOAD name, 8, 1\nLoads data to the address it was saved from. Without the 1, it loads another program and runs it\nLOAD PART name loads a part made with PART\nLOAD GAME variable, array() gets a saved game back from the disk or an EasyFlash. ST is 0 when there was one"),
        ("LIMIT", "MOUSE LIMIT left, top, right, bottom\nKeeps the pointer of the mouse inside an area"),
        ("MID$", "MID$(text, first, count)\nCharacters from the middle of a text. The first character is number 1"),
        ("MOUSE", "MOUSE ON port\nFollows a 1351 mouse in port 1 or 2. MOUSE OFF stops that\nMOUSE AT x, y puts the pointer somewhere\nMOUSE LIMIT left, top, right, bottom keeps the pointer inside an area"),
        ("MOUSEX", "MOUSEX\nThe x of the mouse pointer, as for SPRITE: 24 to 343 is on the screen"),
        ("MOUSEY", "MOUSEY\nThe y of the mouse pointer, as for SPRITE: 50 to 249 is on the screen"),
        ("MUSIC", "MUSIC tune, or MUSIC OFF\nStarts a tune, or stops the music"),
        ("OPEN", "OPEN file, device, channel, name\nOpens a file. OPEN 1, 8, 2, \"SCORES,S,W\" writes one to a disk"),
        ("PART", "PART WOLF = WOLF_MAP, WOLF_SONG\nAssets that load from the disk or cartridge together. WOLF_* stands for all names that begin like that\nPART WOLF on a line of its own begins code that loads with the part, up to END PART"),
        ("PATCH", "PATCH bitmap, column, row, width, height\nCopies cells of a second version of a picture to the same place of the bitmap on the screen. The numbers are fixed"),
        ("PAUSE", "PAUSE frames\nWaits: 50 frames are a second on PAL, and 60 on NTSC"),
        ("PRESSED", "PRESSED(port, direction)\nTrue once for each press of the joystick or a mouse button. The port is 1 or 2, the direction UP, DOWN, LEFT, RIGHT or FIRE"),
        ("PRINT", "PRINT text; number\nPRINT AT column, row; text prints at a place on the screen, PRINT WRAP column, row, width; text wraps words in a box, and PRINT#file, text writes to a file"),
        ("RANDOM", "RANDOM(n)\nA random whole number from 0 to n - 1"),
        ("RASTER", "ON RASTER line GOSUB label\nRuns a subroutine whenever the picture gets to a line, 16 to 249. ON RASTER OFF label stops it, and ON RASTER OFF stops them all"),
        ("RIGHT$", "RIGHT$(text, count)\nThe last characters of a text"),
        ("RND", "RND(1)\nA random decimal number from 0 up to 1"),
        ("SAVE", "SAVE name, 8, first, last\nSaves the memory from one address to another\nSAVE GAME variable, array() keeps variables on the disk or in an EasyFlash. ST is 0 when it worked"),
        ("SCROLL", "SCROLL x, y\nMoves the map from DRAW, so that its pixel x, y is in the top left corner. The y is 0 without one"),
        ("SELECT", "SELECT CASE number or text\nPicks one of many cases. Each begins with CASE value, and END SELECT ends them"),
        ("SHOW", "SHOW picture\nShows a PETSCII screen or a bitmap\nSHOW bitmap, rows shows the first rows of a bitmap, with text from PRINT below"),
        ("SOUND", "SOUND effect\nPlays a sound effect. SOUND effect ON holds it until SOUND effect OFF"),
        ("SPRITE", "SPRITE number, sprite, x, y\nShows sprite 0 to 7, or up to 23 with DIM SPRITE(23). An animation takes a frame: SPRITE 1, SHEET.WALK(F), X, Y\nAn object of several sprites takes as many numbers as it has sprites\nSPRITE number OFF hides it, and SPRITE OFF hides them all\nSPRITE 1 COLOR 7, SPRITE 1 SIZE 2, 1 and SPRITE 1 BEHIND ON change how it looks. SPRITE COLORS 2, 7 sets the two colors that multicolor sprites share"),
        ("SQR", "SQR(n)\nThe square root"),
        ("STREAM", "STREAM sheet\nLeaves a sprite sheet in the cartridge. SPRITE copies each of its pictures to memory when it needs it"),
        ("STR$", "STR$(n)\nA number as text, as PRINT shows it"),
        ("SUB", "SUB SAY(WHO AS BYTE, TEXT$)\nMakes a command of your own, up to END SUB. SAY 2, \"HELLO\" calls it"),
        ("TILE", "TILE(column, row)\nThe number of the tile at a place on the screen, or in a map that scrolls\nTILE(column, row) = 3 puts tile 3 there"),
        ("VAL", "VAL(text)\nThe number that a text begins with"),
        ("VSYNC", "VSYNC\nWaits for the next frame: 50 a second on PAL, 60 on NTSC"),
        ("WRAP", "PRINT WRAP column, row, width; text\nPrints text in a box. Words that don't fit go to the next row. CENTER behind the width centers each row"),
        ("ZONE", "ZONE number, left, top, right, bottom\nMakes an area, and ZONE(x, y) tells which one a place is in, or 0. ZONE number OFF takes one away, and ZONE OFF all"),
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
            .Concat(HardwareSource.All.Where(l => l.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).Select(l => (l.Name, $"${l.Address:x4}  {l.Description}")))
            .Select(w => new KickAssCompletionData(small ? w.Item1.ToLowerInvariant() : w.Item1, w.Item2));
    }

    /// <summary>True on a PART or STREAM line, where names stand for whole sheets, charsets and songs too.</summary>
    public static bool IsPartLine(string lineBeforeCaret) => PartLine().IsMatch(lineBeforeCaret);

    /// <summary>True right after the quote of an INCLUDE line, where a file name goes.</summary>
    public static bool IsIncludeLine(string lineBeforeCaret) => IncludeLine().IsMatch(lineBeforeCaret);

    /// <summary>The project's other .ksb files, by their path from the folder of the file that is open.</summary>
    public static IEnumerable<KickAssCompletionData> ForIncludes(string prefix, KickProject project, string path)
    {
        var folder = Path.GetDirectoryName(path)!;
        return ProjectFiles.KsbFiles(project)
            .Where(f => !f.Equals(path, StringComparison.OrdinalIgnoreCase) && !f.Equals(project.EntryPath, StringComparison.OrdinalIgnoreCase))
            .Where(f => Path.GetFileName(f).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(f => new KickAssCompletionData(Path.GetRelativePath(folder, f).Replace('\\', '/'), "A KickStudio BASIC file in this project"));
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

    [GeneratedRegex(@"^\s*(PART\b.*=|STREAM\s)", RegexOptions.IgnoreCase)]
    private static partial Regex PartLine();

    [GeneratedRegex(@"^\s*\d*\s*INCLUDE\s*""$", RegexOptions.IgnoreCase)]
    private static partial Regex IncludeLine();

    [GeneratedRegex("\"[^\"]*\"")]
    private static partial Regex Quoted();

    [GeneratedRegex(@"[""']|\bREM\b", RegexOptions.IgnoreCase)]
    private static partial Regex TextOrComment();

    [GeneratedRegex(@"^\s*(?<end>END\s+)?ASM\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex AsmLine();
}
