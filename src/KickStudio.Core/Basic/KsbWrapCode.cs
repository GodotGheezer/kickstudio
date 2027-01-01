namespace KickStudio.Core.Basic;

/// <summary>
/// PRINT WRAP. Characters gather in a line until a word doesn't fit any more. Then the line goes to the screen up to the last
/// space. It writes to the screen's memory itself, because the KERNAL would move the rows below a full one down.
/// </summary>
internal static class KsbWrapCode
{
    /// <summary>The longest line: 40 characters, with as many codes for colors and the like.</summary>
    private const int LineSize = 80;

    public static readonly IReadOnlyList<(string Name, int Size)> Variables =
    [
        ("rt_wrap_column", 1),
        ("rt_wrap_row", 1),
        ("rt_wrap_width", 1),
        ("rt_wrap_center", 1),
        ("rt_wrap_size", 1),        // the bytes in the line
        ("rt_wrap_count", 1),       // the characters in it
        ("rt_wrap_space", 1),       // the place of the last space that a word follows, or 255
        ("rt_wrap_before", 1),      // the characters before that
        ("rt_wrap_word", 1),        // 1 when the line has a word
        ("rt_wrap_next", 1),        // 1 when the line goes on from the one above, so it begins with no space
        ("rt_wrap_end", 1),         // the bytes to print now, and the characters
        ("rt_wrap_shown", 1),
        ("rt_wrap_left", 1),        // what is left of the text, and the place in it
        ("rt_wrap_at", 1),
        ("rt_wrap_last", 2),        // the column and row behind the last character
        ("rt_wrap_line", LineSize),
    ];

    public static readonly IReadOnlyDictionary<string, (string[] Needs, string Code)> Routines = new Dictionary<string, (string[], string)>(StringComparer.Ordinal)
    {
        ["rt_wrap_text"] = (["rt_text_length"], $$"""
            // Begins a box at rt_wrap_column and rt_wrap_row. It can't be wider than the rest of the screen.
            rt_wrap:
                    lda #40
                    sec
                    sbc rt_wrap_column
                    cmp rt_wrap_width
                    bcs !+
                    sta rt_wrap_width
            !:      lda rt_wrap_width
                    bne !+
                    inc rt_wrap_width
            !:      lda rt_wrap_column
                    sta rt_wrap_last
                    lda rt_wrap_row
                    sta rt_wrap_last + 1
                    lda #0
                    sta rt_wrap_next
            !empty: lda #0
                    sta rt_wrap_size
                    sta rt_wrap_count
                    sta rt_wrap_word
                    lda #255
                    sta rt_wrap_space
                    rts

            // Adds the text at A and Y.
            rt_wrap_text:
                    jsr rt_text_length
                    sta rt_wrap_left
                    tax
                    beq !done+
                    iny
                    lda (rt_ptr), y
                    sta rt_from
                    iny
                    lda (rt_ptr), y
                    sta rt_from + 1
                    ldy #0
            !loop:  sty rt_wrap_at
                    lda (rt_from), y
                    jsr rt_wrap_character
                    ldy rt_wrap_at
                    iny
                    dec rt_wrap_left
                    bne !loop-
            !done:  rts

            rt_wrap_character:
                    cmp #13
                    beq !return+
                    cmp #' '
                    beq !space+
                    pha
                    and #$7f
                    cmp #' '
                    bcc !code+              // it takes no room on the screen
                    lda rt_wrap_count
                    cmp rt_wrap_width
                    bcc !+
                    jsr rt_wrap_break
            !:      lda #1
                    sta rt_wrap_word
                    inc rt_wrap_count
            !code:  pla
            !add:   ldx rt_wrap_size
                    cpx #{{LineSize}}
                    bcs !+
                    sta rt_wrap_line, x
                    inc rt_wrap_size
            !:      rts

            !space: ldx rt_wrap_word
                    bne !+
                    ldx rt_wrap_next
                    bne !done-
            !:      ldx rt_wrap_count
                    cpx rt_wrap_width
                    bcs !full+
                    lda rt_wrap_word
                    beq !+
                    stx rt_wrap_before
                    lda rt_wrap_size
                    sta rt_wrap_space
            !:      inc rt_wrap_count
                    lda #' '
                    bne !add-
            !full:  jsr rt_wrap_whole
                    lda #1                  // the space was the end of the line
                    bne !next+
            !return:
                    jsr rt_wrap_whole
                    lda rt_wrap_column
                    sta rt_wrap_last
                    lda rt_wrap_row
                    sta rt_wrap_last + 1
                    lda #0
            !next:  sta rt_wrap_next
                    jmp !empty-

            // Prints the line up to its last space, and begins the next one with the rest. A word as long as the line is cut.
            rt_wrap_break:
                    lda #1
                    sta rt_wrap_next
                    ldx rt_wrap_space
                    cpx #255
                    bne !+
                    jsr rt_wrap_whole
                    jmp !empty-
            !:      stx rt_wrap_end
                    lda rt_wrap_before
                    sta rt_wrap_shown
                    jsr rt_wrap_print
                    lda rt_wrap_count
                    clc
                    sbc rt_wrap_before
                    pha
                    ldx rt_wrap_space
                    ldy #0
            !:      inx
                    cpx rt_wrap_size
                    bcs !+
                    lda rt_wrap_line, x
                    sta rt_wrap_line, y
                    iny
                    bne !-
            !:      tya
                    pha
                    jsr !empty-
                    pla
                    sta rt_wrap_size
                    pla
                    sta rt_wrap_count
                    rts

            rt_wrap_whole:
                    lda rt_wrap_size
                    sta rt_wrap_end
                    lda rt_wrap_count
                    sta rt_wrap_shown

            // Prints the first rt_wrap_end bytes of the line, and goes to the next row. Below the screen nothing shows.
            rt_wrap_print:
                    ldx rt_wrap_end         // without the spaces at its end
            !:      dex
                    bmi !+
                    lda rt_wrap_line, x
                    cmp #' '
                    bne !+
                    stx rt_wrap_end
                    dec rt_wrap_shown
                    jmp !-
            !:      lda rt_wrap_center
                    beq !+
                    lda rt_wrap_width
                    sec
                    sbc rt_wrap_shown
                    lsr
            !:      clc
                    adc rt_wrap_column
                    sta rt_ptr
                    adc rt_wrap_shown
                    sta rt_wrap_last
                    ldx rt_wrap_row
                    stx rt_wrap_last + 1
                    cpx #25
                    bcs !done+
                    lda #4
                    sta rt_ptr + 1
                    txa
                    beq !place+
            !row:   lda rt_ptr
                    clc
                    adc #40
                    sta rt_ptr
                    bcc !+
                    inc rt_ptr + 1
            !:      dex
                    bne !row-
            !place: lda rt_ptr
                    sta rt_a
                    lda rt_ptr + 1
                    clc
                    adc #$d4                // the colors
                    sta rt_a + 1
                    ldy #0
            !loop:  cpx rt_wrap_end
                    beq !down+
                    lda rt_wrap_line, x
                    inx
                    cmp #$ff
                    bne !+
                    lda #$de                // the other code for π
            !:      pha
                    and #$7f
                    cmp #' '
                    pla
                    bcs !+
                    jsr KERNAL_CHROUT       // a color, or reverse on and off
                    jmp !loop-
            !:      pha                     // from PETSCII to the code for the screen
                    lsr
                    lsr
                    lsr
                    lsr
                    lsr
                    sta rt_t
                    pla
                    sty rt_t + 1
                    ldy rt_t
                    eor rt_wrap_codes, y
                    ldy $c7                 // reverse
                    beq !+
                    ora #$80
            !:      ldy rt_t + 1
                    sta (rt_ptr), y
                    lda $0286
                    sta (rt_a), y
                    iny
                    bne !loop-
            !down:  inc rt_wrap_row
            !done:  rts
            // What changes in each group of 32 codes. The first and the fifth never get here.
            rt_wrap_codes: .byte 0, 0, $40, $20, 0, $c0, $80, $80

            // Prints the rest, and puts the cursor at the start of the row below, or behind the text when A is 1.
            rt_wrap_done:
                    pha
                    lda rt_wrap_size
                    beq !+
                    jsr rt_wrap_whole
            !:      pla
                    bne !behind+
                    sta $c7
                    ldx rt_wrap_row
                    ldy rt_wrap_column
                    jmp !+
            !behind:
                    ldx rt_wrap_last + 1
                    ldy rt_wrap_last
            !:      cpx #25
                    bcc !+
                    ldx #24
            !:      cpy #40
                    bcc !+
                    ldy #39
            !:      clc
                    jmp KERNAL_PLOT
            """),
    };
}
