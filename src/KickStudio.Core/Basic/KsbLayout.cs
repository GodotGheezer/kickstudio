using System.Globalization;

namespace KickStudio.Core.Basic;

/// <summary>
/// Puts the parts of a converted program into memory. Sprites and charsets have to be in the first 16 KB, so they go to
/// $2000. The code goes below them when it fits there. When it doesn't, the program or its routines, whichever fills that
/// space best, stays there and the other goes after the assets. Bitmaps have fixed addresses, which everything else steps
/// around.
/// </summary>
/// <param name="includes">The assets the program uses.</param>
/// <param name="start">The first and last steps of every program, which have to stay below BASIC's ROM.</param>
/// <param name="program">The program, and about how big it is.</param>
/// <param name="routines">Its routines, texts and tables, and about how big they are.</param>
/// <param name="variables">The variables.</param>
/// <param name="hasText">True when texts go behind the variables, which then get as much memory as there is.</param>
internal sealed class KsbLayout(IReadOnlyList<KsbInclude> includes, KsbCode start, (KsbCode Code, int Size) program, (KsbCode Code, int Size) routines, KsbCode variables, bool hasText)
{
    /// <summary>Where the code starts: behind the BASIC line that runs it.</summary>
    public const int CodeStart = 0x0810;

    private const int VideoStart = 0x2000;

    private const int VideoEnd = 0x4000;

    /// <summary>4 KB between the ROMs that a program without big arrays has free.</summary>
    private const int HighMemory = 0xc000;

    private const int HighMemorySize = 0x1000;

    public void Write(KsbCode output)
    {
        var reserved = includes.SelectMany(i => i.Reserved).OrderBy(r => r.Start).ToList();
        var bitmaps = includes.Where(i => i.Reserved.Count > 0).ToList();
        var others = includes.Where(i => i.Reserved.Count == 0).ToList();
        output.Text($"* = {KsbGenerator.Hex(CodeStart)} \"Program\"");
        output.Append(start);
        var (low, high) = Split();
        foreach (var (code, _) in low)
        {
            output.Append(code);
        }

        if (others.Count > 0)
        {
            output.Text(string.Empty);
            output.Text("// Assets");
            output.Source(string.Create(CultureInfo.InvariantCulture, $$"""
                .if (* < {{KsbGenerator.Hex(VideoStart)}}) {
                    * = {{KsbGenerator.Hex(VideoStart)}} "Assets"
                }
                """));
            foreach (var include in others)
            {
                output.Text($"#import \"{include.File}\"");
                if (include.VideoSize > 0)
                {
                    output.Text(string.Create(CultureInfo.InvariantCulture,
                        $".errorif {include.Label} + {include.VideoSize} > {KsbGenerator.Hex(VideoEnd)}, \"The sprites and charsets the program uses don't fit. They have to be between {KsbGenerator.Hex(VideoStart)} and {KsbGenerator.Hex(VideoEnd - 1)}, but {include.Label} ends at $\" + toHexString({include.Label} + {include.VideoSize - 1}) + \". They take {others.Sum(o => o.VideoSize)} bytes of 8192.\""));
                }
            }
        }

        foreach (var (code, size) in high)
        {
            StepAround(size, "Rest of the program");
            output.Append(code);
        }

        if (bitmaps.Count > 0)
        {
            output.Text(string.Empty);
            output.Text(".label end_before_bitmaps = *");
            foreach (var bitmap in bitmaps)
            {
                output.Text($"#import \"{bitmap.File}\"");
            }
        }

        // Without assets the variables follow the program. Otherwise they go to $c000 if that is free and big enough.
        output.Text(string.Empty);
        output.Text("// Variables. They are not part of the program file, and rt_clear sets them to zero.");
        if (bitmaps.Count > 0)
        {
            output.Source($"* = max(max(*, end_before_bitmaps), {KsbGenerator.Hex(reserved.Max(r => r.End) + 1)}) \"After the assets\"");
        }

        if (includes.Count > 0 && !hasText && variables.EstimatedSize <= HighMemorySize)
        {
            output.Source(string.Create(CultureInfo.InvariantCulture, $$"""
                .if (* < {{KsbGenerator.Hex(HighMemory)}}) {
                    * = {{KsbGenerator.Hex(HighMemory)}} "High memory" virtual
                }
                """));
        }

        output.Text("* = * \"Variables\" virtual");
        output.Append(variables);
        output.Text(string.Create(CultureInfo.InvariantCulture, $".errorif vars_end > {KsbGenerator.Hex(KsbConverter.EndOfMemory)}, \"The program is too big. With its assets and variables it ends at $\" + toHexString(vars_end - 1) + \", but it has to end before {KsbGenerator.Hex(KsbConverter.EndOfMemory)}.\""));

        (IReadOnlyList<(KsbCode Code, int Size)> Low, IReadOnlyList<(KsbCode Code, int Size)> High) Split()
        {
            var room = VideoStart - CodeStart - start.EstimatedSize;
            if (includes.Count == 0 || program.Size + routines.Size <= room)
            {
                return ([program, routines], []);
            }

            var programFits = program.Size <= room;
            var routinesFit = routines.Size <= room;
            return programFits && (!routinesFit || program.Size >= routines.Size) ? ([program], [routines])
                : routinesFit ? ([routines], [program])
                : ([], [program, routines]);
        }

        void StepAround(int length, string name)
        {
            foreach (var (start, end) in reserved)
            {
                output.Source(string.Create(CultureInfo.InvariantCulture, $$"""
                    .if (* <= {{KsbGenerator.Hex(end)}} && * + {{length}} >= {{KsbGenerator.Hex(start)}}) {
                        * = {{KsbGenerator.Hex(end + 1)}} "{{name}}"   // skip a bitmap
                    }
                    """));
            }
        }
    }
}
