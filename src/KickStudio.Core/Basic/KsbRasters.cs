using System.Globalization;
using System.Text;

namespace KickStudio.Core.Basic;

/// <summary>
/// ON RASTER: subroutines of the program that run in an interrupt, each at its own raster line. The interrupt comes a few
/// lines early, keeps the zero page that the subroutine changes, and then waits for the end of the line above.
/// </summary>
internal sealed class KsbRasters
{
    /// <summary>The lines that make sense: from the top of the picture to above the interrupt at its end.</summary>
    public const int FirstLine = 16, LastLine = KsbSprites.Bottom - 1;

    private readonly List<string> _names = [];
    private readonly Dictionary<string, IReadOnlyList<string>> _saved = new(StringComparer.Ordinal);

    public bool Any { get; private set; }

    public int Count => Math.Max(_names.Count, 1);

    /// <summary>The names of the BASIC labels in use. The place of each is its number.</summary>
    public IReadOnlyList<string> Names => _names;

    /// <summary>The name of the routine that begins the text below a picture. No label of the program can be called that.</summary>
    private const string Text = "";

    /// <summary>Takes the first place for the routine that begins the text below a picture.</summary>
    public void AddText() => Add(Text);

    private bool HasText => _names is [Text, ..];

    /// <summary>Notes that ON RASTER is in the program, even if it only turns something off.</summary>
    public void Use() => Any = true;

    /// <summary>The number of a subroutine.</summary>
    public int Add(string name)
    {
        Any = true;
        var index = _names.IndexOf(name);
        if (index < 0)
        {
            index = _names.Count;
            _names.Add(name);
        }

        return index;
    }

    /// <summary>Sets which places a subroutine changes that the rest of the program uses too.</summary>
    public void Save(string name, IReadOnlyList<string> places) => _saved[name] = places;

    /// <summary>How many lines before its own the interrupt for a subroutine comes.</summary>
    private int Lead(KsbGame game, string name) =>
        // Up to here and back to the wait takes about 240 cycles, and a line has 63. Characters and sprites take some more.
        3 + ((240 + (game.Scroll ? 60 : 0) + (7 * _saved.GetValueOrDefault(name, []).Count)) / 63) + (game.Sprites ? 2 : 0);

    /// <summary>What a frame begins with: the lines that ON RASTER has set since the last one.</summary>
    public static string NewFrame(int count) => $"""
                lda rt_raster_ready
                beq !+
                lda rt_raster_shown
                eor #{Number(count)}
                sta rt_raster_shown
                lda rt_raster_new_end
                sta rt_raster_end
                lda #0
                sta rt_raster_ready
        !:      lda rt_raster_shown
                sta rt_raster_next
        """;

    public string Routines(KsbGame game)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"""

            // Subroutine X runs at line A from the next frame on, or not at all when A is 0 or below the picture.
            rt_raster_set:
                    cmp #{Number(LastLine + 1)}
                    bcc !+
                    lda #0
            !:      sta rt_raster_lines, x

            // Makes the list for the next frame, from the top of the picture to its bottom.
            rt_raster_sort:
                    lda #0
                    sta rt_raster_ready
                    lda rt_raster_shown
                    eor #{Number(Count)}
                    sta rt_t
                    sta rt_t + 1
                    ldx #0
            !each:  lda rt_raster_lines, x
                    beq !next+
                    sta rt_r
                    ldy rt_t + 1
            !:      cpy rt_t
                    beq !put+
                    lda rt_raster_list_line - 1, y
                    cmp rt_r
                    bcc !put+
                    sta rt_raster_list_line, y
                    lda rt_raster_list_start - 1, y
                    sta rt_raster_list_start, y
                    lda rt_raster_list_number - 1, y
                    sta rt_raster_list_number, y
                    dey
                    jmp !-
            !put:   lda rt_r
                    sta rt_raster_list_line, y
                    sec
                    sbc rt_raster_lead, x
                    bcs !+
                    lda #0
            !:      sta rt_raster_list_start, y
                    txa
                    sta rt_raster_list_number, y
                    inc rt_t + 1
            !next:  inx
                    cpx #{Number(Count)}
                    bne !each-
                    lda rt_t + 1
                    sta rt_raster_new_end
                    inc rt_raster_ready
                    rts

            rt_raster_off:
            {(HasText && Count == 1 ? "" : $"        ldx #{Number(Count)} - 1\n        lda #0\n!:      sta rt_raster_lines, x\n        dex\n        {(HasText ? "bne !-              // not the text below a picture" : "bpl !-")}")}
                    jmp rt_raster_sort

            // Runs the subroutine of place X in the list.
            rt_raster_run:
                    inc rt_raster_next
                    lda rt_raster_list_line, x
                    sta rt_raster_at
                    ldy rt_raster_list_number, x
                    lda rt_raster_low, y
                    sta rt_raster_jump + 1
                    lda rt_raster_high, y
                    sta rt_raster_jump + 2
            rt_raster_jump:
                    jmp $ffff

            // Waits for the right end of the line above, so what the subroutine sets first changes between two lines.
            rt_raster_wait:
                    ldy rt_raster_at
                    dey
                    lda VIC_CONTROL1
                    and #%00010000
                    beq !+
                    cpy #$30
                    bcc !+
                    cpy #$f8
                    bcs !+
                    tya                     // a line where the VIC-II reads characters is nearly over already
                    eor VIC_CONTROL1
                    and #7
                    beq !near+
            !:      cpy VIC_RASTER
                    beq !+
                    bcs !-
                    rts                     // too late
            !:      ldx #8
            !:      dex
                    bne !-
                    rts
            !near:  cpy VIC_RASTER
                    beq !+
                    bcs !near-
            !:      rts
            """);
        for (var i = 0; i < _names.Count; i++)
        {
            var saved = _saved.GetValueOrDefault(_names[i], []);
            sb.AppendLine($"rt_raster_{Number(i)}:");
            foreach (var place in saved)
            {
                sb.AppendLine($"        lda {place}\n        pha");
            }

            sb.AppendLine(_names[i] == Text ? "        jsr rt_text_begin" : $"        jsr rt_raster_wait\n        jsr {KsbConverter.LabelOf(_names[i])}");
            foreach (var place in saved.Reverse())
            {
                sb.AppendLine($"        pla\n        sta {place}");
            }

            sb.AppendLine("        jmp rt_next_line");
        }

        string Table(Func<int, string> value) => string.Join(", ", Enumerable.Range(0, Count).Select(i => i < _names.Count ? value(i) : "0"));
        sb.AppendLine($"""
            rt_raster_low: .byte {Table(i => $"<rt_raster_{Number(i)}")}
            rt_raster_high: .byte {Table(i => $">rt_raster_{Number(i)}")}
            rt_raster_lead: .byte {Table(i => Number(Lead(game, _names[i])))}
            """);
        return sb.ToString();
    }

    /// <summary>The variables, with their sizes. All zero means that nothing runs.</summary>
    public IEnumerable<(string Name, int Size)> Variables() =>
    [
        ("rt_raster_lines", Count),             // the line of each subroutine, or 0
        ("rt_raster_list_line", 2 * Count),     // two lists take turns, as for the sprites
        ("rt_raster_list_start", 2 * Count),    // the line of the interrupt
        ("rt_raster_list_number", 2 * Count),
        ("rt_raster_shown", 1),                 // where the list in use begins, and ends
        ("rt_raster_end", 1),
        ("rt_raster_next", 1),
        ("rt_raster_new_end", 1),
        ("rt_raster_ready", 1),
        ("rt_raster_start", 1),                 // the line of the next of these interrupts, or $ff
        ("rt_raster_at", 1),
    ];

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
