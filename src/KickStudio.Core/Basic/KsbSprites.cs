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
    public const int SecondList = 32;

    /// <summary>The first raster line where a sprite can't be seen any more, and where interrupts between sprites end.</summary>
    public const int Bottom = 250;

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

                // Sets sprite X: x in rt_a, y and pointer in rt_b, color in rt_r with bit 7 for multicolor. VSYNC shows it.
                rt_sprite:
                        cpx #{_count}
                        bcs !+
                {(game.Images ? "        jsr rt_image_find" : "")}
                rt_sprite_set:
                        lda rt_a
                        sta rt_sprite_x, x
                        lda rt_a + 1
                        and #1
                        sta rt_sprite_x_high, x
                        lda rt_b
                        sta rt_sprite_y, x
                {(game.Images ? game.Slots.Store() : "        lda rt_b + 1\n        sta rt_sprite_pointer, x")}
                        lda rt_r
                {StoreColor(game)}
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

    /// <summary>Keeps the color from the sheet in A for sprite X, which can have one of its own.</summary>
    public static string StoreColor(KsbGame game) =>
        game.OwnColors ? "        sta rt_sprite_sheet_color, x\n        jsr rt_sprite_recolor" : "        sta rt_sprite_color, x";

    /// <summary>The routines behind SPRITE COLOR, SIZE and BEHIND.</summary>
    public string Looks()
    {
        var sb = new StringBuilder();
        var check = game.IsShared ? $"        cpx #{_count}\n        bcs !out+" : string.Empty;
        if (game.OwnColors)
        {
            sb.AppendLine($"""

                // Gives sprite X a color of its own: the color in A with bit 7 set, or 0 for the one from the sheet.
                rt_sprite_own_color:
                {check}
                        sta rt_sprite_own, x
                rt_sprite_recolor:
                        lda rt_sprite_own, x
                        bpl !+
                        and #15
                        sta rt_t
                        lda rt_sprite_sheet_color, x
                        and #$80                // still multicolor or not
                        ora rt_t
                        sta rt_sprite_color, x
                !out:   rts
                !:      lda rt_sprite_sheet_color, x
                        sta rt_sprite_color, x
                        rts
                """);
        }

        if (game.Behind)
        {
            sb.AppendLine($"""

                // Puts sprite X behind the picture, with 4 in A, or in front of it with 0.
                rt_sprite_behind:
                {check}
                        sta rt_t
                        lda rt_sprite_look, x
                        and #3
                        ora rt_t
                        jmp rt_sprite_new_look
                {(game.IsShared ? "!out:   rts" : "")}
                """);
        }

        if (game.Sizes)
        {
            sb.AppendLine($"""

                // Makes sprite X double width with 2 in rt_a, and double height with 2 in rt_b.
                rt_sprite_size:
                {check}
                        lda rt_sprite_look, x
                        and #4
                        ldy rt_a
                        cpy #2
                        bcc !+
                        ora #1
                !:      ldy rt_b
                        cpy #2
                        bcc !+
                        ora #2
                !:      jmp rt_sprite_new_look
                {(game.IsShared ? "!out:   rts" : "")}
                """);
        }

        if (game.Looks)
        {
            sb.AppendLine($"""
                rt_sprite_new_look:
                        sta rt_sprite_look, x
                """);
            foreach (var (name, _, bit) in game.IsShared ? [] : game.LookRegisters())
            {
                sb.AppendLine($"""
                            lda rt_sprite_look, x
                            and #{bit}
                            cmp #{bit}              // the carry is set for yes
                            lda rt_sprites_{name}
                            ora rt_bits, x
                            bcs !+
                            eor rt_bits, x
                    !:      sta rt_sprites_{name}
                    """);
            }

            sb.AppendLine("        rts");
        }

        return sb.ToString();
    }

    /// <summary>For the sorted list: the bits of rt_sprite_look that are in use, each for the eight sprites that are shown together.</summary>
    private string ListLooks()
    {
        var sb = new StringBuilder();
        foreach (var (name, _, bit) in game.LookRegisters())
        {
            sb.AppendLine($"""
                        lda rt_sprites_look
                        and #{bit}
                        cmp #{bit}              // the carry is set for yes
                        lda rt_sprites_{name}
                        ora rt_bits, y
                        bcs !+
                        eor rt_bits, y
                !:      sta rt_sprites_{name}
                        sta rt_list_{name}, x
                """);
            if (name == "tall")
            {
                sb.AppendLine("""
                            lda #21
                            bcc !+
                            lda #42
                    !:      sta rt_list_height, x
                    """);
            }
        }

        return sb.ToString();
    }

    /// <summary>Code that sets the pointer of a hardware sprite for the bitmaps, when they aren't where the text screen is.</summary>
    private string ViewPointer(string place)
    {
        var low = game.Slots.LowPointers.Select(p => $"        sta {KsbGenerator.Hex(p)}{place}");
        var high = game.Slots.HasHigh ? [$"        lda #$34                // only memory, because this pointer is below the VIC-II", "        sta CPU_PORT", "        lda rt_list_view, x", $"        sta {KsbGenerator.Hex(KsbImages.HighPointers)}{place}", "        lda #$36", "        sta CPU_PORT"] : Array.Empty<string>();
        return !game.Views ? string.Empty : string.Join('\n', (low.Any() ? low.Prepend("        lda rt_list_view, x") : []).Concat(high));
    }

    private string ShowLooks(bool tall) => string.Concat(game.LookRegisters().Where(l => l.Name == "tall" == tall)
        .Select(l => $"        lda rt_list_{l.Name}, x\n        sta {l.Register}\n"));

    /// <summary>Sorting, for VSYNC, and what the interrupts do. The code of <see cref="KsbLines"/> has to follow it.</summary>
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
                    sta rt_r                // the bits for x above 255, and for multicolor
                    sta rt_r + 1
            {string.Concat(game.LookRegisters().Select(l => $"        sta rt_sprites_{l.Name}\n"))}
                    lda rt_sprites_shown
                    eor #{SecondList}
                    tax
            !next:  ldy rt_t
                    lda rt_sprite_order, y
                    tay
                    lda rt_sprite_y, y
                    cmp #{Bottom}
            {(game.Looks ? "        bcc !+\n        jmp !done+\n!:" : "        bcs !done+")}
                    sta rt_list_y, x
                    lda rt_sprite_x, y
                    sta rt_list_x, x
                    lda rt_sprite_pointer, y
                    sta rt_list_pointer, x
            {(game.Views ? "        lda rt_sprite_view, y\n        sta rt_list_view, x" : "")}
                    lda rt_sprite_x_high, y
                    sta rt_t + 1
            {(game.Looks ? "        lda rt_sprite_look, y\n        sta rt_sprites_look" : "")}
                    lda rt_sprite_color, y
                    sta rt_list_color, x
                    asl                     // the carry is set for multicolor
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
            {ListLooks()}
                    inx
                    inc rt_t
                    lda rt_t
                    cmp #{_count}
            {(game.Looks ? "        beq !done+\n        jmp !next-" : "        bne !next-")}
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
            {(game.HidesSprites ? "        lda rt_sprites_hidden   // none while the disk drive works\n        beq !+\n        lda rt_sprites_end\n        sta rt_sprites_next\n        lda #0\n        sta VIC_SPRITE_ENABLE\n        jmp rt_next_line\n!:" : "")}
                    ldx rt_sprites_shown
                    ldy #0
            !:      cpx rt_sprites_end
                    beq !+
                    cpy #8
                    beq !+
                    lda rt_list_pointer, x
                    sta {KsbGenerator.Hex(KsbGame.Screen + 0x3f8)}, y
            {(game.Scroll ? $"        sta {KsbGenerator.Hex(KsbScroll.SecondScreen + 0x3f8)}, y" : "")}
            {ViewPointer(", y")}
                    lda rt_list_color, x
                    sta VIC_SPRITE0_COLOR, y
                    lda rt_list_x_high, x
                    sta VIC_SPRITES_X_MSB
                    lda rt_list_multicolor, x
                    sta VIC_SPRITE_MULTICOLOR
            {ShowLooks(true)}
            {ShowLooks(false)}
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
                {ShowLooks(true)}
                        lda rt_list_y, x
                        sta VIC_SPRITE{n}_Y
                        lda rt_list_x, x
                        sta VIC_SPRITE{n}_X
                        lda rt_list_x_high, x
                        sta VIC_SPRITES_X_MSB
                        lda rt_list_pointer, x
                        sta {KsbGenerator.Hex(KsbGame.Screen + 0x3f8 + n)}
                {(game.Scroll ? $"        sta {KsbGenerator.Hex(KsbScroll.SecondScreen + 0x3f8 + n)}" : "")}
                {ViewPointer(string.Create(CultureInfo.InvariantCulture, $" + {n}"))}
                        lda rt_list_color, x
                        sta VIC_SPRITE0_COLOR + {n}
                        lda rt_list_multicolor, x
                        sta VIC_SPRITE_MULTICOLOR
                {ShowLooks(false)}
                        inx
                        cpx rt_sprites_end
                        beq !out+
                {(game.Scroll ? "        lda rt_split\n        beq !+\n        lda VIC_RASTER\n        clc\n        adc #4\n        cmp rt_split_line\n        bcs !out+\n!:" : "")}
                {(game.Rasters.Any ? "        lda VIC_RASTER\n        clc\n        adc #4\n        cmp rt_raster_start\n        bcs !out+" : "")}
                        lda rt_list_y - {Hardware}, x
                        clc
                        adc {(game.Sizes ? $"rt_list_height - {Hardware}, x" : "#21")}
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
                    stx rt_sprites_next     // rt_next_line follows
            """);
        return sb.ToString();
    }

    /// <summary>
    /// HIT with boxes instead of the VIC-II, which only knows its eight sprites. A box is as big as what is drawn in the
    /// picture of a sprite.
    /// </summary>
    /// <param name="boxes">Left, top, width and height of each box. Box 0 is no box.</param>
    /// <param name="any">Whether HIT(n) needs it too.</param>
    public string Hit(IReadOnlyList<(int Left, int Top, int Width, int Height)> boxes, bool any)
    {
        var sb = new StringBuilder();
        string Of(string part, bool second) => game.Sizes ? $"rt_box_{part}_{(second ? "two" : "one")}" : $"rt_box_{part}, {(second ? "y" : "x")}";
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
            {(game.Sizes ? "        stx rt_hit_one\n        sty rt_hit_two" : "")}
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
        if (game.Sizes)
        {
            foreach (var second in new[] { false, true })
            {
                var index = second ? "y" : "x";
                sb.AppendLine($"""
                            ld{(second ? "x rt_hit_two" : "y rt_hit_one")}
                            lda rt_sprite_look, {(second ? "x" : "y")}
                            sta rt_hit_look
                    """);
                foreach (var (from, size) in new[] { ("left", "width"), ("top", "height") })
                {
                    sb.AppendLine($"""
                                lda rt_box_{from}, {index}
                                sta {Of(from, second)}
                                lda rt_box_{size}, {index}
                                sta {Of(size, second)}
                                lsr rt_hit_look
                                bcc !+
                                asl {Of(from, second)}
                                asl {Of(size, second)}
                        !:
                        """);
                }

                sb.AppendLine(second ? string.Empty : "        ldy rt_t + 1");
            }
        }

        foreach (var (place, from, size) in new[] { ("rt_r", "left", "width"), ("rt_a", "top", "height") })
        {
            sb.AppendLine($"""
                        clc
                        lda {place}
                        adc {Of(from, true)}
                        bcc !+
                        inc {place} + 1
                !:      sec
                        sbc {Of(from, false)}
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
                        cmp {Of(size, true)}
                        bcs !no+
                        bcc !in+
                !right: ldx rt_t
                        cmp {Of(size, false)}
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

        if (game.Boxes && game.Sizes)
        {
            foreach (var name in new[] { "rt_hit_one", "rt_hit_two", "rt_hit_look" }.Concat(from part in new[] { "left", "top", "width", "height" } from which in new[] { "one", "two" } select $"rt_box_{part}_{which}"))
            {
                yield return (name, 1);
            }
        }

        if (game.SharedColors)
        {
            yield return ("rt_sprite_shared", 1);
        }

        if (game.OwnColors)
        {
            yield return ("rt_sprite_own", game.SpriteCount);
            yield return ("rt_sprite_sheet_color", game.SpriteCount);
        }

        if (game.Looks)
        {
            yield return ("rt_sprite_look", game.SpriteCount);
        }

        foreach (var (name, _, _) in game.LookRegisters())
        {
            yield return ("rt_sprites_" + name, 1);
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

        foreach (var name in game.LookRegisters().Select(l => l.Name).Concat(game.Sizes ? ["height"] : []))
        {
            yield return ("rt_list_" + name, SecondList + game.SpriteCount);
        }

        if (game.Looks)
        {
            yield return ("rt_sprites_look", 1);
        }

        yield return ("rt_sprites_shown", 1);       // where the list on the screen begins, and ends
        yield return ("rt_sprites_end", 1);
        yield return ("rt_sprites_next", 1);        // the next one to show
        yield return ("rt_sprites_new_end", 1);
        yield return ("rt_sprites_ready", 1);
    }
}
