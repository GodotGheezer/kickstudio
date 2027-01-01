using System.Globalization;

namespace KickStudio.Core.Basic;

/// <summary>
/// Puts the parts of a converted program into memory. Sprites and charsets have to be in the first 16 KB, so they go to
/// $2000. The code goes below them when it fits there. When it doesn't, as much of it as fits goes there, and the rest goes
/// after the assets. The routines can be taken apart, and a program that is too big goes on behind the assets. Bitmaps have
/// fixed addresses, which everything else steps around. One at $e000 is loaded behind the program, and moved before that
/// memory is used for something else.
/// </summary>
/// <param name="includes">The assets the program uses.</param>
/// <param name="parts">Assets that take turns in memory.</param>
/// <param name="start">The first and last steps of every program, which have to stay below BASIC's ROM.</param>
/// <param name="program">The program.</param>
/// <param name="routines">Its routines, texts and tables, which can be anywhere, and about how big each is.</param>
/// <param name="variables">The variables.</param>
/// <param name="hasText">True when texts go behind the variables, which then get as much memory as there is.</param>
/// <param name="slots">Where the pictures of sprites are copied to, or null when they aren't.</param>
/// <param name="hasSecondScreen">True when SCROLL needs the last 1 KB of the memory that the VIC-II sees.</param>
internal sealed class KsbLayout(IReadOnlyList<KsbInclude> includes, KsbParts parts, KsbCode start, KsbCode program, IReadOnlyList<(KsbCode Code, int Size)> routines, KsbCode variables, KsbImages? slots, bool hasText, bool hasSecondScreen)
{
    /// <summary>Where the code starts: behind the BASIC line that runs it.</summary>
    public const int CodeStart = 0x0810;

    private const int VideoStart = 0x2000;

    private int VideoEnd => hasSecondScreen ? KsbScroll.SecondScreen : 0x4000;

    /// <summary>4 KB between the ROMs that a program without big arrays has free.</summary>
    private const int HighMemory = 0xc000;

    private const int HighMemorySize = 0x1000;

    public void Write(KsbCode output)
    {
        var reserved = includes.Concat(parts.Includes).Where(i => !i.IsHigh).SelectMany(i => i.Reserved).Concat(hasSecondScreen ? [(Start: KsbScroll.SecondScreen, End: 0x3fff)] : []).Concat(slots?.Reserved ?? []).OrderBy(r => r.Start).ToList();
        var bitmaps = includes.Where(i => i.Reserved.Count > 0 && !i.IsHigh).ToList();
        var others = includes.Where(i => i.Reserved.Count == 0).ToList();
        var streamed = slots?.TextMemory ?? 0;
        var hasAssets = includes.Count > 0 || parts.Any || streamed > 0;
        output.Text($"* = {KsbGenerator.Hex(CodeStart)} \"Program\"");
        output.Append(start);
        var (low, high) = Split();
        foreach (var (code, _) in low)
        {
            output.Append(code);
        }

        if (others.Count > 0 || parts.GraphicsSize > 0 || streamed > 0)
        {
            output.Text(string.Empty);
            output.Text("// Assets");
            output.Source(string.Create(CultureInfo.InvariantCulture, $$"""
                .if (* < {{KsbGenerator.Hex(VideoStart)}}) {
                    * = {{KsbGenerator.Hex(VideoStart)}} "Assets"
                }
                """));
            foreach (var include in others.Where(i => i.VideoSize > 0))
            {
                output.Source(include.Import);
                output.Text(string.Create(CultureInfo.InvariantCulture,
                    $".errorif {include.Label} + {include.VideoSize} > {KsbGenerator.Hex(VideoEnd)}, \"The sprites and charsets the program uses don't fit. They have to be between {KsbGenerator.Hex(VideoStart)} and {KsbGenerator.Hex(VideoEnd - 1)}, but {include.Label} ends at $\" + toHexString({include.Label} + {include.VideoSize - 1}) + \". They take {others.Sum(o => o.VideoSize)} bytes of {VideoEnd - VideoStart}.\""));
            }

            if (streamed > 0)
            {
                output.Source(string.Create(CultureInfo.InvariantCulture, $$"""
                    .align 64
                    * = * "Sprites from the cartridge" virtual
                    rt_stream_slots: .fill {{streamed}}, 0
                    .errorif * > {{KsbGenerator.Hex(VideoEnd)}}, "The sprites and charsets the program uses don't fit. They have to be between {{KsbGenerator.Hex(VideoStart)}} and {{KsbGenerator.Hex(VideoEnd - 1)}}, but the sprites from STREAM need {{streamed}} bytes behind them, and end at $" + toHexString(* - 1) + "."
                    * = * "More assets"
                    """));
            }

            if (parts.GraphicsSize > 0)
            {
                output.Source(string.Create(CultureInfo.InvariantCulture, $$"""
                    .align {{parts.GraphicsAlignment}}
                    * = * "Sprites and charsets of the parts" virtual
                    rt_part_graphics: .fill {{parts.GraphicsSize}}, 0
                    rt_part_graphics_end:
                    .errorif * > {{KsbGenerator.Hex(VideoEnd)}}, "The sprites and charsets the program uses don't fit. They have to be between {{KsbGenerator.Hex(VideoStart)}} and {{KsbGenerator.Hex(VideoEnd - 1)}}, but the parts need {{parts.GraphicsSize}} bytes behind those that are always in memory, and end at $" + toHexString(* - 1) + "."
                    * = * "More assets"
                    """));
            }

            foreach (var include in others.Where(i => i.VideoSize == 0))
            {
                if ((parts.Any || hasSecondScreen || slots is not null) && !include.IsFixed)
                {
                    // Its include only knows the bitmaps that are always in memory.
                    StepAround(include.Size, "More assets");
                }

                output.Source(include.Import);
                if (hasSecondScreen && include.IsFixed)
                {
                    output.Text(string.Create(CultureInfo.InvariantCulture, $".errorif * > {KsbGenerator.Hex(VideoEnd)} && * - {include.Size} < $4000, \"{include.Label.ToUpperInvariant()} is where SCROLL has its second screen, {KsbGenerator.Hex(VideoEnd)} to $3fff. Give it another address, or take out the one it has.\""));
                }
            }
        }

        foreach (var (code, size) in high)
        {
            StepAround(size, "Rest of the program");
            output.Gap();
            output.Append(code);
        }

        if (includes.FirstOrDefault(i => i.IsHigh) is { } moving)
        {
            output.Text(string.Empty);
            StepAround(moving.Size, "The bitmap");
            output.Text(".label before_bitmap = *");
            output.Text($"* = * \"{moving.Label.ToUpperInvariant()}, which moves to {KsbGenerator.Hex(moving.Reserved[0].Start)}\"");
            output.Source(moving.Import);
            output.Text($".errorif * > {KsbGenerator.Hex(KsbConverter.EndOfMemory)}, \"The program is too big. {moving.Label.ToUpperInvariant()} loads behind it, and then ends at $\" + toHexString(* - 1) + \", but it has to end before {KsbGenerator.Hex(KsbConverter.EndOfMemory)}. Put the bitmap in a part.\"");
            output.Text("* = before_bitmap \"After the program\" virtual");
        }

        if (parts.DataSize > 0)
        {
            output.Text(string.Empty);
            StepAround(parts.DataSize, "The rest of the parts");
            output.Source(string.Create(CultureInfo.InvariantCulture, $"""
                * = * "The rest of the parts" virtual
                rt_part_data: .fill {parts.DataSize}, 0
                rt_part_data_end:
                """));
        }

        if (reserved.Count > 0)
        {
            output.Text(string.Empty);
            output.Text(".label end_before_bitmaps = *");
            foreach (var bitmap in bitmaps)
            {
                output.Source(bitmap.Import);
            }
        }

        // Without assets the variables follow the program. Otherwise they go to $c000 if that is free and big enough.
        output.Text(string.Empty);
        output.Text("// Variables. They are not part of the program file, and rt_clear sets them to zero.");
        if (reserved.Count > 0)
        {
            output.Source($"* = max(max(*, end_before_bitmaps), {KsbGenerator.Hex(reserved.Max(r => r.End) + 1)}) \"After the assets\"");
        }

        if (hasAssets && !hasText && variables.EstimatedSize <= HighMemorySize)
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
        parts.Write(output);

        (IReadOnlyList<(KsbCode Code, int Size)> Low, IReadOnlyList<(KsbCode Code, int Size)> High) Split()
        {
            var all = routines.Sum(r => r.Size);
            var room = LowEnd() - CodeStart - start.EstimatedSize;
            if (!hasAssets || program.EstimatedSize + all <= room)
            {
                return ([(program, program.EstimatedSize), (Join(routines), all)], []);
            }

            // A program that fits stays in one piece. The biggest routines go first, because small ones find a place more easily.
            var fits = program.EstimatedSize <= room;
            room -= fits ? program.EstimatedSize : 0;
            var near = new HashSet<KsbCode>();
            foreach (var (code, size) in routines.OrderByDescending(r => r.Size))
            {
                if (size <= room)
                {
                    near.Add(code);
                    room -= size;
                }
            }

            var beginning = fits ? program : program.TakeBeginning(room, "program_rest");
            var far = routines.Where(r => !near.Contains(r.Code)).ToList();
            List<(KsbCode, int)> below = [(Join(routines.Where(r => near.Contains(r.Code))), 0)];
            List<(KsbCode, int)> behind = far.Count > 0 ? [(Join(far), far.Sum(r => r.Size))] : [];
            if (beginning is not null)
            {
                below.Insert(0, (beginning, 0));
            }

            if (!fits)
            {
                behind.Insert(0, (program, program.EstimatedSize));
            }

            return (below, behind);
        }

        static KsbCode Join(IEnumerable<(KsbCode Code, int Size)> pieces)
        {
            var joined = new KsbCode();
            foreach (var (code, _) in pieces)
            {
                joined.Append(code);
            }

            return joined;
        }

        // Where the code below the assets has to end: at $2000, or before something with an address of its own.
        int LowEnd() => reserved.Select(r => r.Start).Concat(includes.Concat(parts.Includes).Select(i => i.Address ?? VideoStart)).Where(a => a >= CodeStart).Append(VideoStart).Min();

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
