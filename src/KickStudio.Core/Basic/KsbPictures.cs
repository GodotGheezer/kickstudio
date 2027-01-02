using System.Globalization;
using System.Text;
using KickStudio.Core.Assets;

namespace KickStudio.Core.Basic;

/// <summary>SHOW for bitmaps, on the whole screen or with rows of text below, and PATCH.</summary>
/// <param name="game">The game commands in use.</param>
internal sealed class KsbPictures(KsbGame game)
{
    /// <summary>The most bytes that the alignment in some routines leaves empty, which the size of their code doesn't have.</summary>
    public static int MostAlignment(string source) => (source.Split(".align $100").Length - 1) * 0xff;

    /// <summary>The variables. The first eight are in the order of <see cref="Describe"/>.</summary>
    public IEnumerable<(string Name, int Size)> Variables()
    {
        yield return ("rt_picture", 8);
        yield return ("rt_bitmap", 1);          // the page where the bitmap on the screen begins, or 0 when there is none
        yield return ("rt_picture_rows", 1);
        if (game.TextBelow)
        {
            yield return ("rt_text_row", 1);        // the first row of text below a bitmap, or 0 when the screen isn't divided
            yield return ("rt_text_background", 1);
            yield return ("rt_text_memory", 1);
            yield return ("rt_text_control2", 1);
            yield return ("rt_text_control1", 1);
            yield return ("rt_picture_control1", 1);
            yield return ("rt_char", 2);
        }

        if (game.Patches)
        {
            yield return ("rt_patch_width", 1);
            yield return ("rt_patch_rows", 1);
            yield return ("rt_patch_place", 2);
            if (game.PartData)
            {
                yield return ("rt_picture_part", 1);    // the part that was in memory when SHOW took the colors
            }
        }
    }

    /// <summary>What SHOW has to know about a bitmap.</summary>
    public static string Describe(string label, C64Bitmap bitmap, int address)
    {
        var high = address >= 0xc000;
        return $"picture_{label}: .byte {bitmap.BorderColor & 15}, {bitmap.BackgroundColor & 15}, {(bitmap.Mode == BitmapMode.Multicolor ? "$18" : "$08")}, {(high ? "$48" : "$18")}, {3 - (address >> 14)}, {KsbGenerator.Hex(address >> 8)}\n        .word {label}_screen";
    }

    /// <summary>What the start of the program does.</summary>
    public string Start()
    {
        var sb = new StringBuilder();
        if (game.TextBelow)
        {
            sb.AppendLine("""
                        lda #$15
                        sta rt_text_memory
                        lda #$08
                        sta rt_text_control2
                        lda #$1b
                        sta rt_text_control1
                        jsr rt_text_clock
                """);
        }

        return sb.ToString();
    }

    /// <summary>What the interrupt below the picture does.</summary>
    public const string NewFrame = """
                lda rt_text_row         // the picture is at the top again
                beq !+
                lda rt_picture + 1
                sta VIC_BG_COLOR0
                lda CIA2_PORT_A
                and #%11111100
                ora rt_picture + 4
                sta CIA2_PORT_A
                lda rt_picture + 3
                sta VIC_MEMORY
                lda rt_picture + 2
                sta VIC_CONTROL2
                lda rt_picture_control1
                sta VIC_CONTROL1
        !:
        """;

    public string Routines()
    {
        var high = game.Banks.Contains(0xc000);
        var low = game.Banks.Any(b => b != 0xc000);

        // The KERNAL's own interrupt needs the chips at $d000, which aren't there while the colors of a bitmap go below them.
        var (alone, still, back) = game.HasInterrupt ? (string.Empty, string.Empty, string.Empty) : ("        php\n", "sei\n        ", "\n        plp");
        var sb = new StringBuilder();
        sb.AppendLine($"""

            // Shows the bitmap that A and Y describe, in the first X rows.
            rt_show:
                    sta rt_ptr
                    sty rt_ptr + 1
                    stx rt_picture_rows
            {(game.TextBelow ? """
                        cpx rt_text_row
                        beq !+                  // in place of another one, so the text stays
                        jsr rt_text_off
                        lda #$0b                // the screen is off until the picture is there
                        sta VIC_CONTROL1
                !:
                """ : "        lda #$0b                // the screen is off until the picture is there\n        sta VIC_CONTROL1")}
                    ldy #7
            !:      lda (rt_ptr), y
                    sta rt_picture, y
                    dey
                    bpl !-
                    sta VIC_BORDER_COLOR
            {(game.Patches && game.PartData ? "        lda rt_part\n        sta rt_picture_part" : "")}
            {(game.TextBelow ? TextMemory : "")}
                    lda rt_picture + 5
                    sta rt_bitmap
            {(game.Views ? "        and #$c0\n        jsr rt_view_set" : "")}
            {(!game.TextBelow ? "" : """
                        lda rt_text_row
                        bne !+
                        lda rt_picture + 1
                        sta rt_text_background
                        sta VIC_BG_COLOR0
                !:
                """)}
            {(game.TextBelow ? "" : "        lda rt_picture + 1\n        sta VIC_BG_COLOR0")}
                    lda rt_picture + 6
                    sta rt_ptr
                    lda rt_picture + 7
                    sta rt_ptr + 1
                    lda #0
                    jsr rt_picture_screen
            {(high ? $"{alone}        cmp #$d0\n        bne !+\n        {still}lda #$32                // writes go below the VIC-II, where the colors are\n        sta CPU_PORT\n!:" : "")}
                    jsr !copy+
            {(high ? "        lda #$36\n        sta CPU_PORT" + back : "")}
                    clc
                    lda rt_picture + 6
                    adc #<{C64Bitmap.Cells}
                    sta rt_ptr
                    lda rt_picture + 7
                    adc #>{C64Bitmap.Cells}
                    sta rt_ptr + 1
                    lda #$d8
                    sta rt_a + 1
                    jsr !copy+
            {(game.TextBelow ? """
                        lda rt_picture_rows
                        cmp #25
                        beq !whole+
                        jmp rt_text_on
                !whole:
                """ : "")}
                    lda CIA2_PORT_A
                    and #%11111100
                    ora rt_picture + 4
                    sta CIA2_PORT_A
                    lda rt_picture + 3
                    sta VIC_MEMORY
                    lda rt_picture + 2
                    sta VIC_CONTROL2
                    lda #$3b
                    sta VIC_CONTROL1
                    rts

            // Copies the colors of the rows from rt_ptr to rt_a.
            !copy:  lda #0
                    sta rt_a
                    ldx rt_picture_rows
            !row:   ldy #39
            !:      lda (rt_ptr), y
                    sta (rt_a), y
                    dey
                    lda (rt_ptr), y
                    sta (rt_a), y
                    dey
                    bpl !-
                    clc
                    lda rt_ptr
                    adc #40
                    sta rt_ptr
                    bcc !+
                    inc rt_ptr + 1
                    clc
            !:      lda rt_a
                    adc #40
                    sta rt_a
                    bcc !+
                    inc rt_a + 1
            !:      dex
                    bne !row-
                    rts

            // The page of the bitmap's screen, which has its colors, to A and rt_a + 1.
            rt_picture_screen:
            {(low ? "        lda rt_bitmap" : "")}
            {(!low ? "        lda #$d0" : (high ? "        cmp #$e0\n        bne !+\n        lda #$d0\n        bne !out+\n!:" : "") + "\n        and #$c0\n        ora #$04\n!out:")}
                    sta rt_a + 1
                    rts

            // While something else loads to where the picture is, it goes: only the picture when the text below stays, because the
            // next one has as many rows, which is in A. Otherwise all of the screen is off.
            rt_picture_hide:
                    ldx rt_bitmap
                    beq !out+
            {(game.TextBelow ? """
                        cmp rt_text_row
                        bne !+
                        lda #$7b                // this mode only shows black
                        sta rt_picture_control1
                        jmp rt_text_wait
                !:      jsr rt_text_off
                """ : "")}
                    lda #$0b
                    sta VIC_CONTROL1
            !out:   rts

            // No bitmap is on the screen from now on.
            rt_picture_off:
            {(game.TextBelow ? "        jsr rt_text_off" : "")}
                    lda #0
                    sta rt_bitmap
            {(game.Views ? "        jmp rt_view_set" : "        rts")}
            """);
        if (game.TextBelow)
        {
            sb.AppendLine(Text);
        }

        if (game.Patches)
        {
            sb.AppendLine(Patch(game.PartData, high, low, alone, still, back));
        }

        return sb.ToString();
    }

    // Small letters stay small, but a charset with the tiles of a map or the graphics of a screen doesn't become the font.
    private const string TextMemory = """
                lda rt_bitmap
                bne !done+              // there was text on all of the screen
                lda VIC_MEMORY
                ora #1
                cmp rt_text_memory
                beq !done+              // the font from CHARSET
                ldx #$08
                stx rt_text_control2
                ldx #$1b
                stx rt_text_control1
                and #$fe
                cmp #$16
                beq !+
                lda #$14
        !:      ora #1
                sta rt_text_memory
        !done:
        """;

    private const string Text = """

        // The screen isn't divided any more.
        rt_text_off:
                lda rt_text_row
                beq !+
                lda #0
                sta rt_text_row
                tax
                jmp rt_raster_set
        !:      rts

        // The rows below the picture have text. The cursor goes to the first of them.
        rt_text_on:
                lda #$3b
                sta rt_picture_control1
                ldx rt_picture_rows
                cpx rt_text_row
                beq !+
                jsr rt_text_clear
                lda rt_picture_rows
                sta rt_text_row
                asl
                asl
                asl
                clc
                adc #50                 // the last line of the picture
                ldx #0
                jsr rt_raster_set
        !:      ldx rt_picture_rows
                ldy #0
                clc
                jsr KERNAL_PLOT

        // Waits for the interrupt below the picture.
        rt_text_wait:
                lda rt_frame
        !:      cmp rt_frame
                beq !-
                rts

        // Runs in the last line of the picture, which is black: there is no time to change everything between two lines. The two
        // changes of the mode have to be behind the right end of a line, and sprites take a different time in every line, so a
        // timer that counts the cycles of a line says how long to wait. A branch to a later place in a row of LDA waits shorter.
        // All of this stays in one page, because a branch to another takes longer.
        .if ((* & $ff) > $100 - 202) {
            .align $100
        }
        rt_text_begin:
                lda rt_text_row
                beq !out+
                lda rt_text_memory
                sta !memory+ + 1
                lda rt_text_background
                sta !color+ + 1
                lda rt_text_control2
                sta !control+ + 1
                lda rt_text_control1
                sta !mode+ + 1
                lda CIA2_PORT_A
                ora #%00000011
                tax
                ldy rt_raster_at
                dey
        !:      cpy VIC_RASTER
                beq !+
                bcs !-
        !out:   rts                     // too late
        !:      ldy #$7b                // this mode only shows black
                nop
                nop
                lda #97
                sbc CIA2_TIMER_B_LO
                and #$1f
                sta !wait+ + 1
        !wait:  bcs *
                .fill 30, $a9
                .byte $a5, $ea
                sty VIC_CONTROL1
                stx CIA2_PORT_A
        !memory:
                lda #0
                sta VIC_MEMORY
        !color: lda #0
                sta VIC_BG_COLOR0
        !control:
                lda #0
                sta VIC_CONTROL2
        !mode:  ldx #$1b
                lda #64                 // without a mask, because with 8 sprites every cycle counts
                sbc CIA2_TIMER_B_LO
                sta !wait+ + 1
        !wait:  bcs *
                .fill 63, $a9
                .byte $a5, $ea
                stx VIC_CONTROL1
                rts

        // Makes timer B of CIA 2 count the cycles of each line. It has to start at the same place of a line every time.
        .if ((* & $ff) > $100 - 80) {
            .align $100
        }
        rt_text_clock:
                php
                sei
        !:      lda VIC_RASTER          // the number of the last line says how long they are
        !same:  cmp VIC_RASTER
                beq !same-
                bmi !-
                and #3
                tax
                lda #0
                sta CIA2_TIMER_B_HI
                ldy #5
        !:      cpy VIC_RASTER
                bne !-
                nop                     // no less than a line to the next look
        !line:  cpx #2                  // one cycle less than a line each time, until it isn't the next line yet
                beq !+
        !:      cpx #3
                bne !+
        !:      lda #8
                sec
        !:      sbc #1
                bne !-
                nop
                iny
                cpy VIC_RASTER
                beq !line-
                lda !first+ - 1, x
                sta CIA2_TIMER_B_LO
                lda #%00010001
                sta CIA2_CONTROL_B
                lda !lengths+ - 1, x
                sta CIA2_TIMER_B_LO
                plp
                rts
        !lengths:
                .byte 63, 64, 62        // one less than the cycles in a line: old NTSC, NTSC and PAL
        !first: .byte 24, 24, 24

        // BACKGROUND: the color in A is for the text when the screen is divided, and ON RASTER can use it in a line.
        rt_background:
                pha
                php
                pla
                and #4                  // in an interrupt?
                beq !+
                pla
                sta VIC_BG_COLOR0
                rts
        !:      pla
                sta rt_text_background
                ldx rt_text_row
                bne !+
                sta VIC_BG_COLOR0
        !:      rts

        // Empties row X and those below it.
        rt_text_clear:
                jsr rt_text_place
        !row:   ldy #39
        !:      lda #32
                sta ($ac), y
                lda $0286
                sta ($ae), y
                dey
                bpl !-
                lda $d9, x              // a line of its own
                ora #$80
                sta $d9, x
                jsr rt_text_next
                inx
                cpx #25
                bne !row-
                rts

        // Where row X is on the screen, in $ac, and its colors, in $ae.
        rt_text_place:
                lda #<$0400
                sta $ac
                sta $ae
                lda #>$0400
                sta $ad
                lda #>$d800
                sta $af
                txa
                tay
                beq !+
        !:      jsr rt_text_next
                dey
                bne !-
        !:      rts

        rt_text_next:
                lda $ac
                clc
                adc #40
                sta $ac
                sta $ae
                bcc !+
                inc $ad
                inc $af
        !:      rts

        // Moves the rows of text up, when the KERNAL would move the whole screen and the colors of the picture with it.
        rt_text_up:
                ldx rt_text_row
                jsr rt_text_place
        !row:   cpx #24
                beq !last+
                lda $ac                 // from the row below to this one
                sta $f7
                sta $f9
                lda $ad
                sta $f8
                lda $af
                sta $fa
                jsr rt_text_next
                ldy #39
        !:      lda ($ac), y
                sta ($f7), y
                lda ($ae), y
                sta ($f9), y
                dey
                bpl !-
                lda $da, x              // whether the row goes on from the one above
                and #$80
                sta rt_char + 1
                lda $d9, x
                and #$7f
                ora rt_char + 1
                sta $d9, x
                inx
                bne !row-
        !last:  jsr rt_text_clear
                ldx rt_text_row
                lda $d9, x
                ora #$80
                sta $d9, x
                lda $d3
                cmp #40
                bcc !+
                sbc #40
        !:      tay
                ldx #23
                clc
                jmp KERNAL_PLOT

        // CHROUT for text below a picture.
        rt_chrout:
                sta rt_char
                lda rt_text_row
                beq !plain+
                lda $9a                 // does it go to the screen?
                cmp #3
                bne !plain+
                txa
                pha
                tya
                pha
                ldx rt_text_row
                lda rt_char
                ldy $d4                 // these are characters like any other after a quote
                bne !letter+
                cmp #147
                beq !clear+
                cmp #19
                beq !home+
                cmp #14
                beq !small+
                cmp #142
                beq !large+
        !letter:
                ldy $d6
                cpy #24
                bcc !go+
                cmp #13
                beq !up+
                cmp #141
                beq !up+
                cmp #17
                beq !up+
                and #$7f
                cmp #32
                bcc !go+
                ldy $d3
                cpy #39
                beq !up+
                cpy #79
                bne !go+
        !up:    jsr rt_text_up
        !go:    pla
                tay
                pla
                tax
        !plain: lda rt_char
                jmp KERNAL_CHROUT
        !small: lda rt_text_memory
                ora #2
                bne !+
        !large: lda rt_text_memory
                and #%11111101
        !:      sta rt_text_memory
                jmp !done+
        !clear: jsr rt_text_clear
                ldx rt_text_row
        !home:  ldy #0
                clc
                jsr KERNAL_PLOT
        !done:  pla
                tay
                pla
                tax
                lda rt_char
                clc
                rts
        """;

    /// <summary>The bytes of a patch: width, height, where its bitmap and its colors begin, and then for each row both of them.</summary>
    public static string PatchData(C64Bitmap bitmap, int column, int row, int width, int height)
    {
        var place = (row * C64Bitmap.Columns) + column;
        var lines = new List<string>
        {
            string.Create(CultureInfo.InvariantCulture, $"        .byte {width}, {height}"),
            string.Create(CultureInfo.InvariantCulture, $"        .word {place * 8}, {place}"),
        };
        for (var r = 0; r < height; r++)
        {
            var cell = place + (r * C64Bitmap.Columns);
            foreach (var part in new[] { bitmap.Bitmap.AsSpan(cell * 8, width * 8).ToArray(), bitmap.Screen.AsSpan(cell, width).ToArray(), bitmap.ColorRam.AsSpan(cell, width).ToArray() })
            {
                lines.AddRange(part.Chunk(40).Select(c => "        .byte " + string.Join(", ", c.Select(b => string.Create(CultureInfo.InvariantCulture, $"${b:x2}")))));
            }
        }

        return string.Join('\n', lines);
    }

    private static string Patch(bool parts, bool high, bool low, string alone, string still, string back) => $"""

        // Copies the cells at A and Y to the bitmap on the screen. Its colors also change where SHOW takes them from, so that the
        // whole picture stays as it is now until it is loaded again.
        rt_patch:
                sta rt_ptr
                sty rt_ptr + 1
                lda rt_bitmap
                bne !+
                rts                     // there is no bitmap on the screen
        !:      ldy #0
                lda (rt_ptr), y
                sta rt_patch_width
                iny
                lda (rt_ptr), y
                sta rt_patch_rows
                iny
                lda (rt_ptr), y
                sta rt_b
                iny
                lda (rt_ptr), y
                clc
                adc rt_bitmap
                sta rt_b + 1
                iny
                lda (rt_ptr), y
                sta rt_patch_place
                iny
                lda (rt_ptr), y
                sta rt_patch_place + 1
                lda #6
                jsr !skip+

        !row:   lda rt_b                // the bitmap, 8 bytes for each cell
                sta rt_a
                lda rt_b + 1
                sta rt_a + 1
                ldx rt_patch_width
        !cell:  ldy #7
        !:      lda (rt_ptr), y
                sta (rt_a), y
                dey
                bpl !-
                lda #8
                jsr !skip+
                clc
                lda rt_a
                adc #8
                sta rt_a
                bcc !+
                inc rt_a + 1
        !:      dex
                bne !cell-

                clc                     // the two colors in the screen: first where SHOW takes them from
                lda rt_picture + 6
                adc rt_patch_place
                sta rt_a
                lda rt_picture + 7
                adc rt_patch_place + 1
                sta rt_a + 1
                jsr !{(parts ? "kept" : "copy")}+
                lda rt_patch_place
                sta rt_a
                jsr rt_picture_screen
                clc
                adc rt_patch_place + 1
                sta rt_a + 1
        {(high ? $"{alone}{(low ? "        cmp #$d0\n        bcc !+" : "")}\n        {still}lda #$32\n        sta CPU_PORT\n!:" : "")}
                jsr !copy+
        {(high ? "        lda #$36\n        sta CPU_PORT" + back : "")}
                lda rt_patch_width
                jsr !skip+

                clc                     // the third color
                lda rt_picture + 6
                adc #<1000
                sta rt_a
                lda rt_picture + 7
                adc #>1000
                sta rt_a + 1
                clc
                lda rt_a
                adc rt_patch_place
                sta rt_a
                lda rt_a + 1
                adc rt_patch_place + 1
                sta rt_a + 1
                jsr !{(parts ? "kept" : "copy")}+
                lda rt_patch_place
                sta rt_a
                lda rt_patch_place + 1
                clc
                adc #$d8
                sta rt_a + 1
                jsr !copy+
                lda rt_patch_width
                jsr !skip+

                clc                     // the next row
                lda rt_b
                adc #<320
                sta rt_b
                lda rt_b + 1
                adc #>320
                sta rt_b + 1
                clc
                lda rt_patch_place
                adc #40
                sta rt_patch_place
                bcc !+
                inc rt_patch_place + 1
        !:      dec rt_patch_rows
                beq !+
                jmp !row-
        !:      rts

        !skip:  clc
                adc rt_ptr
                sta rt_ptr
                bcc !+
                inc rt_ptr + 1
        !:      rts
        {(parts ? """
                !kept:  lda rt_a                // other code can be there now, when the colors came with a part
                        cmp #<rt_part_data
                        lda rt_a + 1
                        sbc #>rt_part_data
                        bcc !copy+
                        lda rt_a                // colors behind that are always in memory
                        cmp #<rt_part_data_end
                        lda rt_a + 1
                        sbc #>rt_part_data_end
                        bcs !copy+
                        lda rt_part
                        cmp rt_picture_part
                        beq !copy+
                        rts
                """ : "")}
        !copy:  ldy rt_patch_width
                dey
        !:      lda (rt_ptr), y
                sta (rt_a), y
                dey
                bpl !-
                rts
        """;
}
