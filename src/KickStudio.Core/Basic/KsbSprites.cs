using System.Globalization;
using System.Text;

namespace KickStudio.Core.Basic;

/// <summary>
/// More sprites than the C64 has. VSYNC sorts them by their y, the frame interrupt shows the first eight, and an interrupt
/// gives each hardware sprite the next one when the beam has passed the one it had. The same interrupts can keep the rows
/// around a map that scrolls in place.
/// </summary>
/// <param name="game">The game commands in use.</param>
internal sealed class KsbSprites(KsbGame game)
{
    /// <summary>The most sprites a program can have.</summary>
    public const int Most = 24;

    /// <summary>The sprites the C64 has.</summary>
    public const int Hardware = 8;

    /// <summary>Two sorted lists take turns: the interrupts show one while VSYNC writes the other.</summary>
    private const int SecondList = 32;

    /// <summary>The first raster line where a sprite can't be seen any more, and where interrupts between sprites end.</summary>
    private const int Bottom = 250;

    private readonly string _count = game.SpriteCount.ToString(CultureInfo.InvariantCulture);

    /// <summary>What the start of the program does: no sprite is shown yet.</summary>
    public string Start() => $"""
                ldx #{_count} - 1
        !:      lda #$ff
                sta rt_sprite_y, x
                txa
                sta rt_sprite_order, x
                dex
                bpl !-
        """;

    /// <summary>The routine behind SPRITE, and the ones that hide sprites.</summary>
    public string Set()
    {
        var sb = new StringBuilder();
        if (game.IsShared)
        {
            sb.AppendLine($"""

                // Sets sprite X: x in rt_a, y and pointer in rt_b, colour in rt_r with bit 7 for multicolour. VSYNC shows it.
                rt_sprite:
                        cpx #{_count}
                        bcs !+
                        lda rt_a
                        sta rt_sprite_x, x
                        lda rt_a + 1
                        and #1
                        sta rt_sprite_x_high, x
                        lda rt_b
                        sta rt_sprite_y, x
                        lda rt_b + 1
                        sta rt_sprite_pointer, x
                        lda rt_r
                        sta rt_sprite_color, x
                {(game.Boxes ? "        lda rt_box\n        sta rt_sprite_box, x" : "")}
                !:      rts
                rt_sprite_off:
                        cpx #{_count}
                        bcs !+
                        lda #$ff
                        sta rt_sprite_y, x
                {(game.Boxes ? "        lda #0\n        sta rt_sprite_box, x" : "")}
                !:      rts
                rt_sprites_off:
                        ldx #{_count} - 1
                !:      jsr rt_sprite_off
                        dex
                        bpl !-
                        sei                     // without waiting for VSYNC
                        lda rt_sprites_shown
                        sta rt_sprites_end
                        sta rt_sprites_next
                        lda #0
                        sta rt_sprites_ready
                        sta VIC_SPRITE_ENABLE
                        cli
                        rts
                """);
        }
        else if (game.Boxes)
        {
            sb.AppendLine("""

                rt_sprite_off:
                        lda #0
                        sta rt_sprite_box, x
                        lda rt_bits, x
                        eor #$ff
                        and rt_sprite_on
                        sta rt_sprite_on
                        rts
                rt_sprites_off:
                        lda #0
                        sta rt_sprite_on
                        sta VIC_SPRITE_ENABLE
                        ldx #7
                !:      sta rt_sprite_box, x
                        dex
                        bpl !-
                        rts
                """);
        }

        return sb.ToString();
    }

    /// <summary>Sorting, for VSYNC, and what the interrupts do.</summary>
    public string Share()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"""

            // Sorts the sprites by y and makes the list for the next frame. The order hardly changes from frame to frame, so
            // it goes on from the last one.
            rt_sprites_sort:
                    ldx #1
            !next:  stx rt_t
                    ldy rt_sprite_order, x
                    sty rt_t + 1
                    lda rt_sprite_y, y
                    sta rt_r
                    txa
                    tay
            !:      ldx rt_sprite_order - 1, y
                    lda rt_sprite_y, x
                    cmp rt_r
                    bcc !+
                    beq !+
                    txa
                    sta rt_sprite_order, y
                    dey
                    bne !-
            !:      lda rt_t + 1
                    sta rt_sprite_order, y
                    ldx rt_t
                    inx
                    cpx #{_count}
                    bne !next-

                    lda #0
                    sta rt_t
                    sta rt_r                // the bits for x above 255, and for multicolour
                    sta rt_r + 1
                    lda rt_sprites_shown
                    eor #{SecondList}
                    tax
            !next:  ldy rt_t
                    lda rt_sprite_order, y
                    tay
                    lda rt_sprite_y, y
                    cmp #{Bottom}
                    bcs !done+
                    sta rt_list_y, x
                    lda rt_sprite_x, y
                    sta rt_list_x, x
                    lda rt_sprite_pointer, y
                    sta rt_list_pointer, x
                    lda rt_sprite_x_high, y
                    sta rt_t + 1
                    lda rt_sprite_color, y
                    sta rt_list_color, x
                    asl                     // the carry is set for multicolour
                    txa
                    and #7
                    tay
                    lda rt_r + 1
                    ora rt_bits, y
                    bcs !+
                    eor rt_bits, y
            !:      sta rt_r + 1
                    sta rt_list_multicolor, x
                    lsr rt_t + 1
                    lda rt_r
                    ora rt_bits, y
                    bcs !+
                    eor rt_bits, y
            !:      sta rt_r
                    sta rt_list_x_high, x
                    inx
                    inc rt_t
                    lda rt_t
                    cmp #{_count}
                    bne !next-
            !done:  stx rt_sprites_new_end
                    lda #1
                    sta rt_sprites_ready
                    rts

            // The start of a frame: the new list, and its first eight sprites.
            rt_sprites_first:
                    lda rt_sprites_ready
                    beq !+
                    lda rt_sprites_shown
                    eor #{SecondList}
                    sta rt_sprites_shown
                    lda rt_sprites_new_end
                    sta rt_sprites_end
                    lda #0
                    sta rt_sprites_ready
            !:
            {(game.Bitmaps ? "        lda rt_bitmap           // no sprites over a bitmap\n        beq !+\n        lda rt_sprites_end\n        sta rt_sprites_next\n        lda #0\n        sta VIC_SPRITE_ENABLE\n        jmp rt_next_line\n!:" : "")}
                    ldx rt_sprites_shown
                    ldy #0
            !:      cpx rt_sprites_end
                    beq !+
                    cpy #8
                    beq !+
                    lda rt_list_pointer, x
                    sta {KsbGenerator.Hex(KsbGame.Screen + 0x3f8)}, y
            {(game.Scroll ? $"        sta {KsbGenerator.Hex(KsbScroll.SecondScreen + 0x3f8)}, y" : "")}
                    lda rt_list_color, x
                    sta VIC_SPRITE0_COLOR, y
                    lda rt_list_x_high, x
                    sta VIC_SPRITES_X_MSB
                    lda rt_list_multicolor, x
                    sta VIC_SPRITE_MULTICOLOR
                    tya
                    asl
                    tay
                    lda rt_list_x, x
                    sta VIC_SPRITE0_X, y
                    lda rt_list_y, x
                    sta VIC_SPRITE0_Y, y
                    tya
                    lsr
                    tay
                    inx
                    iny
                    bne !-
            !:      stx rt_sprites_next
                    lda rt_first_bits, y
                    sta VIC_SPRITE_ENABLE
                    jmp rt_next_line

            // Number X of the list goes to its hardware sprite, and those behind it follow for as long as they are due too.
            """);
        for (var n = 0; n < Hardware; n++)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"""
                rt_write_{n}:
                        lda rt_list_y, x
                        sta VIC_SPRITE{n}_Y
                        lda rt_list_x, x
                        sta VIC_SPRITE{n}_X
                        lda rt_list_x_high, x
                        sta VIC_SPRITES_X_MSB
                        lda rt_list_pointer, x
                        sta {KsbGenerator.Hex(KsbGame.Screen + 0x3f8 + n)}
                {(game.Scroll ? $"        sta {KsbGenerator.Hex(KsbScroll.SecondScreen + 0x3f8 + n)}" : "")}
                        lda rt_list_color, x
                        sta VIC_SPRITE0_COLOR + {n}
                        lda rt_list_multicolor, x
                        sta VIC_SPRITE_MULTICOLOR
                        inx
                        cpx rt_sprites_end
                        beq !out+
                {(game.Scroll ? "        lda rt_split\n        beq !+\n        lda VIC_RASTER\n        clc\n        adc #4\n        cmp rt_split_line\n        bcs !out+\n!:" : "")}
                        lda rt_list_y - {Hardware}, x
                        clc
                        adc #21
                        bcs !out+
                        cmp VIC_RASTER
                {(n < Hardware - 1 ? $"        bcc rt_write_{n + 1}" : "        bcs !out+\n        jmp rt_write_0")}
                !out:   jmp rt_write_out
                """);
        }

        var all = Enumerable.Range(0, Hardware).ToList();
        sb.AppendLine($"""
            rt_write_low: .byte {string.Join(", ", all.Select(n => $"<rt_write_{n}"))}
            rt_write_high: .byte {string.Join(", ", all.Select(n => $">rt_write_{n}"))}
            rt_first_bits: .byte 0, 1, 3, 7, 15, 31, 63, 127, 255

            rt_write_out:
                    stx rt_sprites_next

            // Does what is due at this raster line, and sets the interrupt for the next. At the start of a frame nothing is due.
            rt_next_line:
                    lda #$ff
                    sta rt_line
            {(game.Scroll ? SplitDue : "")}
                    ldx rt_sprites_next
                    cpx rt_sprites_end
                    beq !set+
                    lda rt_list_y - 8, x    // the one whose hardware sprite it takes
                    clc
                    adc #21
                    bcs !set+
                    cmp #{Bottom}
                    bcs !set+
                    cmp rt_line
                    bcs !set+
                    sta rt_line
                    tay
                    lda rt_between
                    beq !set+
                    lda VIC_CONTROL1
                    bmi !end+
                    lda VIC_RASTER
                    cmp #{Bottom}
                    bcs !end+
                    adc #1
                    cmp rt_line
                    bcc !set+
                    iny                     // that sprite is still on its last line
            !:      cpy VIC_RASTER
                    beq !+
                    bcs !-
            !:      txa
                    and #7
                    tay
                    lda rt_write_low, y
                    sta rt_write_jump + 1
                    lda rt_write_high, y
                    sta rt_write_jump + 2
            rt_write_jump:
                    jmp $ffff
            !set:   lda rt_line
                    cmp #$ff
                    beq !end+
                    sta VIC_RASTER
                    lda #1
                    sta rt_between
                    rts
            !end:   lda #$fc
                    sta VIC_RASTER
                    lda #0
                    sta rt_between
                    rts
            """);
        return sb.ToString();
    }

    // The rows around a map come first: a sprite can wait for a line or two, but they can't.
    private const string SplitDue = """
                lda rt_split
                beq !+
                lda rt_split_line
                sta rt_line
                lda rt_between
                beq !+
                lda VIC_CONTROL1
                bmi !+
                lda VIC_RASTER
                clc
                adc #2
                cmp rt_split_line
                bcc !+
                lda rt_split
                jmp rt_scroll_split
        !:
        """;

    /// <summary>
    /// HIT with boxes instead of the VIC-II, which only knows its eight sprites. A box is as big as what is drawn in the
    /// picture of a sprite.
    /// </summary>
    /// <param name="boxes">Left, top, width and height of each box. Box 0 is no box.</param>
    /// <param name="any">Whether HIT(n) needs it too.</param>
    public string Hit(IReadOnlyList<(int Left, int Top, int Width, int Height)> boxes, bool any)
    {
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"""

            // Whether sprites X and Y touch: 1 or 0 in A.
            rt_hit_pair:
                    cpx #{_count}
                    bcs !no+
                    cpy #{_count}
                    bcs !no+
                    lda rt_sprite_box, x
                    beq !no+
                    sta rt_t
                    lda rt_sprite_box, y
                    beq !no+
                    sta rt_t + 1
                    sec                     // how far Y is to the right of X, and below it
                    lda rt_sprite_y, y
                    sbc rt_sprite_y, x
                    sta rt_a
                    lda #0
                    sbc #0
                    sta rt_a + 1
                    sec
                    lda rt_sprite_x, y
                    sbc rt_sprite_x, x
                    sta rt_r
                    lda rt_sprite_x_high, y
                    sbc rt_sprite_x_high, x
                    sta rt_r + 1
                    ldx rt_t
                    ldy rt_t + 1
                    jmp !+
            !no:    lda #0
                    rts
            !:
            """);
        foreach (var (place, from, size) in new[] { ("rt_r", "left", "width"), ("rt_a", "top", "height") })
        {
            sb.AppendLine($"""
                        clc
                        lda {place}
                        adc rt_box_{from}, y
                        bcc !+
                        inc {place} + 1
                !:      sec
                        sbc rt_box_{from}, x
                        bcs !+
                        dec {place} + 1
                !:      ldx {place} + 1
                        beq !right+
                        inx
                        bne !no+
                        eor #$ff
                        clc
                        adc #1
                        beq !no+
                        cmp rt_box_{size}, y
                        bcs !no+
                        bcc !in+
                !right: ldx rt_t
                        cmp rt_box_{size}, x
                        bcs !no+
                !in:    ldx rt_t
                """);
        }

        sb.AppendLine("""
                    lda #1
                    rts
            !no:    lda #0
                    rts
            """);
        if (any)
        {
            sb.AppendLine($"""

                // Whether sprite A touches any other.
                rt_hit_any:
                        sta rt_b
                        lda #{_count} - 1
                        sta rt_b + 1
                !:      ldy rt_b + 1
                        ldx rt_b
                        cpx rt_b + 1
                        beq !next+
                        jsr rt_hit_pair
                        bne !hit+
                !next:  dec rt_b + 1
                        bpl !-
                        lda #0
                !hit:   rts
                """);
        }

        void Table(string name, Func<(int Left, int Top, int Width, int Height), int> value) =>
            sb.AppendLine($"rt_box_{name}: .byte {string.Join(", ", boxes.Select(b => value(b).ToString(CultureInfo.InvariantCulture)))}");
        Table("left", b => b.Left);
        Table("top", b => b.Top);
        Table("width", b => b.Width);
        Table("height", b => b.Height);
        return sb.ToString();
    }

    /// <summary>The variables, with their sizes.</summary>
    public IEnumerable<(string Name, int Size)> Variables()
    {
        foreach (var name in new[] { "x", "y", "pointer", "color" })
        {
            yield return ("rt_sprite_" + name, game.SpriteCount);
        }

        if (game.IsShared || game.Boxes)
        {
            yield return ("rt_sprite_x_high", game.SpriteCount);
        }

        if (game.Boxes)
        {
            yield return ("rt_sprite_box", game.SpriteCount);
            yield return ("rt_box", 1);
        }

        if (!game.IsShared)
        {
            yield return ("rt_sprite_high", 1);
            yield return ("rt_sprite_multicolor", 1);
            yield return ("rt_sprite_on", 1);
            yield break;
        }

        yield return ("rt_sprite_order", game.SpriteCount);
        foreach (var name in new[] { "x", "x_high", "y", "pointer", "color", "multicolor" })
        {
            yield return ("rt_list_" + name, SecondList + game.SpriteCount);
        }

        yield return ("rt_sprites_shown", 1);       // where the list on the screen begins, and ends
        yield return ("rt_sprites_end", 1);
        yield return ("rt_sprites_next", 1);        // the next one to show
        yield return ("rt_sprites_new_end", 1);
        yield return ("rt_sprites_ready", 1);
        yield return ("rt_between", 1);             // 1 when the next interrupt comes before the end of the picture
        yield return ("rt_line", 1);
        if (game.Scroll)
        {
            yield return ("rt_split_line", 1);
        }
    }
}
