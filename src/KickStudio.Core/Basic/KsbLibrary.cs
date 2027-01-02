using System.Globalization;

namespace KickStudio.Core.Basic;

/// <summary>The runtime routines for decimal numbers, text, the keyboard and files.</summary>
internal static class KsbLibrary
{
    /// <summary>Routines that have to stay below $8000: BASIC's ROM, and that of an 8K cartridge, is there while they run.</summary>
    public static readonly IReadOnlySet<string> Low = new HashSet<string>(StringComparer.Ordinal) { "rt_rom", "rt_num_parse" };

    /// <summary>What BASIC's ROM does with one or two numbers. The addresses are the same in every C64.</summary>
    private static readonly (string Name, int Address, bool TwoNumbers, string Purpose)[] RomRoutines =
    [
        ("rt_num_add", 0xb86a, true, "The number at A and Y, plus the current one."),
        ("rt_num_subtract", 0xb853, true, "The number at A and Y, minus the current one."),
        ("rt_num_multiply", 0xba2b, true, "The number at A and Y, times the current one."),
        ("rt_num_divide", 0xbb12, true, "The number at A and Y, divided by the current one."),
        ("rt_num_power", 0xbf7b, true, "The number at A and Y, to the power of the current one."),
        ("rt_num_int", 0xbccc, false, "INT"),
        ("rt_num_sqr", 0xbf71, false, "SQR"),
        ("rt_num_log", 0xb9ea, false, "LOG"),
        ("rt_num_exp", 0xbfed, false, "EXP"),
        ("rt_num_cos", 0xe264, false, "COS"),
        ("rt_num_sin", 0xe26b, false, "SIN"),
        ("rt_num_tan", 0xe2b4, false, "TAN"),
        ("rt_num_atn", 0xe30e, false, "ATN"),
        ("rt_num_rnd", 0xe097, false, "RND"),
    ];

    private static Dictionary<string, (string[] Needs, string Code)> All()
    {
        var all = new Dictionary<string, (string[] Needs, string Code)>(StringComparer.Ordinal);
        foreach (var (name, address, twoNumbers, purpose) in RomRoutines)
        {
            all[name] = (twoNumbers ? ["rt_rom", "rt_num_argument"] : ["rt_rom"], string.Create(CultureInfo.InvariantCulture, $"""
                // {purpose}
                {name}:
                {(twoNumbers ? "        jsr rt_num_argument\n" : string.Empty)}        lda #<${address:x4}
                        ldx #>${address:x4}
                        jmp rt_rom
                """));
        }

        foreach (var part in new[] { Numbers, Texts, Keyboard, Files, KsbDrive.Routines })
        {
            foreach (var (name, needs, code) in part)
            {
                all[name] = (needs, code);
            }
        }

        return all;
    }

    private static readonly (string Name, string[] Needs, string Code)[] Numbers =
    [
        ("rt_rom", [], """
            // Calls the routine at A and X in BASIC's ROM, which is only there meanwhile.
            rt_rom: sta rt_call + 1
                    stx rt_call + 2
                    inc CPU_PORT
                    lda FAC_EXPONENT
            rt_call:
                    jsr $ffff
                    dec CPU_PORT
                    rts
            """),
        ("rt_num_parse", [], """
            // Reads the number that $7a points to.
            rt_num_parse:
                    inc CPU_PORT
                    jsr $0079
                    jsr $bcf3
                    dec CPU_PORT
                    rts
            """),
        ("rt_num_load", [], """
            // Makes the number at A and Y the current one.
            rt_num_load:
                    sta rt_ptr
                    sty rt_ptr + 1
                    ldy #4
                    lda (rt_ptr), y
                    sta FAC_DIGITS + 3
                    dey
                    lda (rt_ptr), y
                    sta FAC_DIGITS + 2
                    dey
                    lda (rt_ptr), y
                    sta FAC_DIGITS + 1
                    dey
                    lda (rt_ptr), y
                    sta FAC_SIGN
                    ora #$80
                    sta FAC_DIGITS
                    dey
                    lda (rt_ptr), y
                    sta FAC_EXPONENT
                    sty FAC_ROUNDING
                    rts
            """),
        ("rt_num_argument", [], """
            // Makes the number at A and Y the first one of a calculation.
            rt_num_argument:
                    sta rt_ptr
                    sty rt_ptr + 1
                    ldy #4
                    lda (rt_ptr), y
                    sta ARG_DIGITS + 3
                    dey
                    lda (rt_ptr), y
                    sta ARG_DIGITS + 2
                    dey
                    lda (rt_ptr), y
                    sta ARG_DIGITS + 1
                    dey
                    lda (rt_ptr), y
                    sta ARG_SIGN
                    eor FAC_SIGN
                    sta SIGNS
                    lda ARG_SIGN
                    ora #$80
                    sta ARG_DIGITS
                    dey
                    lda (rt_ptr), y
                    sta ARG_EXPONENT
                    rts
            """),
        ("rt_num_round", [], """
            // Rounds the current number to the size of a variable.
            rt_num_round:
                    lda FAC_EXPONENT
                    beq !+
                    asl FAC_ROUNDING
                    bcc !+
                    inc FAC_DIGITS + 3
                    bne !+
                    inc FAC_DIGITS + 2
                    bne !+
                    inc FAC_DIGITS + 1
                    bne !+
                    inc FAC_DIGITS
                    bne !+
                    lda #$80
                    sta FAC_DIGITS
                    inc FAC_EXPONENT
                    bne !+
                    ldx #15             // ?OVERFLOW ERROR
                    jmp rt_error
            !:      rts
            """),
        ("rt_num_store", ["rt_num_round"], """
            // Stores the current number at A and Y.
            rt_num_store:
                    sta rt_ptr
                    sty rt_ptr + 1
                    jsr rt_num_round
                    ldy #4
                    lda FAC_DIGITS + 3
                    sta (rt_ptr), y
                    dey
                    lda FAC_DIGITS + 2
                    sta (rt_ptr), y
                    dey
                    lda FAC_DIGITS + 1
                    sta (rt_ptr), y
                    dey
                    lda FAC_SIGN
                    ora #$7f
                    and FAC_DIGITS
                    sta (rt_ptr), y
                    dey
                    lda FAC_EXPONENT
                    sta (rt_ptr), y
                    sty FAC_ROUNDING
                    rts
            """),
        ("rt_num_from_integer", ["rt_num_from_word", "rt_negate"], """
            // Makes the number in A and X, which can be below zero, the current one.
            rt_num_from_integer:
                    cpx #$80
                    bcs !near+
                    jmp rt_num_from_word
            !near:
                    jsr rt_negate
                    jsr rt_num_from_word
                    lda #$ff
                    sta FAC_SIGN
                    rts
            """),
        ("rt_num_from_word", [], """
            // Makes the number in A and X the current one.
            rt_num_from_word:
                    sta FAC_DIGITS + 1
                    stx FAC_DIGITS
                    ldy #0
                    sty FAC_DIGITS + 2
                    sty FAC_DIGITS + 3
                    sty FAC_ROUNDING
                    sty FAC_SIGN
                    ora FAC_DIGITS
                    beq !done+
                    lda #$90
                    ldx FAC_DIGITS
                    bmi !done+
            !loop:  sec
                    sbc #1
                    asl FAC_DIGITS + 1
                    rol FAC_DIGITS
                    bpl !loop-
            !done:  sta FAC_EXPONENT
                    rts
            """),
        ("rt_num_whole", ["rt_rom", "rt_num_round"], """
            // The current number, rounded down, in A and X.
            rt_num_whole:
                    jsr rt_num_round
                    lda FAC_EXPONENT
                    beq !zero+
                    cmp #$91
                    bcs !illegal+
                    lda #<$bc9b
                    ldx #>$bc9b
                    jsr rt_rom
                    lda FAC_DIGITS + 3
                    ldx FAC_DIGITS + 2
                    bit FAC_SIGN
                    bpl !+
                    cpx #$80
                    bcc !illegal+
            !:      rts
            !zero:  tax
                    rts
            !illegal:
                    ldx #14             // ?ILLEGAL QUANTITY ERROR
                    jmp rt_error
            """),
        ("rt_num_compare", ["rt_num_argument", "rt_num_round"], """
            // Compares the number at A and Y with the current one. A is 0 when they are equal, 1 when the first is more, and 255 when it is less.
            rt_num_compare:
                    pha
                    jsr rt_num_round
                    pla
                    jsr rt_num_argument
                    lda ARG_EXPONENT
                    bne !+
                    lda FAC_EXPONENT
                    beq !done+          // both are zero
                    lda FAC_SIGN
                    jmp !sign+
            !:      lda FAC_EXPONENT
                    beq !first+
                    lda SIGNS
                    bmi !first+
                    ldx #0
            !loop:  lda ARG_EXPONENT, x
                    cmp FAC_EXPONENT, x
                    bne !differ+
                    inx
                    cpx #5
                    bne !loop-
                    lda #0
            !done:  rts
            !differ:
                    ror                 // bit 7 is set when the first has the bigger digits
                    eor ARG_SIGN
                    jmp !sign+
            !first: lda ARG_SIGN
                    eor #$80
            !sign:  bmi !+
                    lda #255
                    rts
            !:      lda #1
                    rts
            """),
        ("rt_num_negate", [], """
            // Changes the sign of the current number.
            rt_num_negate:
                    lda FAC_EXPONENT
                    beq !+              // no -0
                    lda FAC_SIGN
                    eor #$ff
                    sta FAC_SIGN
            !:      rts
            """),
        ("rt_num_abs", [], """
            rt_num_abs:
                    lsr FAC_SIGN
                    rts
            """),
        ("rt_num_sgn", [], """
            // 1, 0 or -1 in A and X for the sign of the current number.
            rt_num_sgn:
                    ldx #0
                    lda FAC_EXPONENT
                    beq !+
                    lda #1
                    bit FAC_SIGN
                    bpl !+
                    lda #$ff
                    tax
            !:      rts
            """),
        ("rt_num_print", ["rt_rom", "rt_skip"], """
            // Prints the current number. The ROM makes its text at the bottom of the stack.
            rt_num_print:
                    lda #<$bddd
                    ldx #>$bddd
                    jsr rt_rom
                    ldy #0
            !loop:  lda $0100, y
                    beq !+
                    jsr KERNAL_CHROUT
                    iny
                    bne !loop-
            !:      jmp rt_skip
            """),
        ("rt_num_text", ["rt_rom", "rt_raw"], """
            // The current number as text, in rt_raw.
            rt_num_text:
                    lda #<$bddd
                    ldx #>$bddd
                    jsr rt_rom
                    ldy #0
            !loop:  lda $0100, y
                    beq !+
                    iny
                    bne !loop-
            !:      sty rt_raw
                    lda #<$0100
                    sta rt_raw + 1
                    lda #>$0100
                    sta rt_raw + 2
                    rts
            """),
        ("rt_times_3", [], """
            // A and X times three, for the place of a text in an array.
            rt_times_3:
                    sta rt_a
                    stx rt_a + 1
                    stx rt_t
                    asl
                    rol rt_t
                    clc
                    adc rt_a
                    tay
                    lda rt_t
                    adc rt_a + 1
                    tax
                    tya
                    rts
            """),
        ("rt_times_5", [], """
            // A and X times five, for the place of a decimal number in an array.
            rt_times_5:
                    sta rt_a
                    stx rt_a + 1
                    stx rt_t
                    asl
                    rol rt_t
                    asl
                    rol rt_t
                    clc
                    adc rt_a
                    tay
                    lda rt_t
                    adc rt_a + 1
                    tax
                    tya
                    rts
            """),
        ("rt_time", [], """
            // TI: the time since the C64 was turned on, in sixtieths of a second.
            rt_time:
                    jsr KERNAL_RDTIM
                    sty FAC_DIGITS
                    stx FAC_DIGITS + 1
                    sta FAC_DIGITS + 2
                    ldx #0
                    stx FAC_DIGITS + 3
                    stx FAC_ROUNDING
                    stx FAC_SIGN
                    ora FAC_DIGITS
                    ora FAC_DIGITS + 1
                    beq !done+
                    ldx #$98
                    lda FAC_DIGITS
                    bmi !done+
            !loop:  dex
                    asl FAC_DIGITS + 2
                    rol FAC_DIGITS + 1
                    rol FAC_DIGITS
                    bpl !loop-
            !done:  stx FAC_EXPONENT
                    rts
            """),
        ("rt_time_table", [], """
            // Ten hours, one hour, ten minutes, one minute, ten seconds and one second in sixtieths of a second.
            rt_time_low:
                    .byte <2160000, <216000, <36000, <3600, <600, <60
            rt_time_middle:
                    .byte >2160000, >216000, >36000, >3600, >600, >60
            rt_time_high:
                    .byte 2160000 >> 16, 216000 >> 16, 0, 0, 0, 0
            """),
        ("rt_time_text", ["rt_raw", "rt_time_table"], """
            // TI$: the time as six digits, in rt_raw.
            rt_time_text:
                    jsr KERNAL_RDTIM
                    sta rt_a
                    stx rt_a + 1
                    sty rt_b
                    ldx #0
            !digit: ldy #'0'
            !loop:  lda rt_a
                    sec
                    sbc rt_time_low, x
                    sta rt_r
                    lda rt_a + 1
                    sbc rt_time_middle, x
                    sta rt_r + 1
                    lda rt_b
                    sbc rt_time_high, x
                    bcc !next+
                    sta rt_b
                    lda rt_r + 1
                    sta rt_a + 1
                    lda rt_r
                    sta rt_a
                    iny
                    bne !loop-
            !next:  tya
                    sta $0100, x
                    inx
                    cpx #6
                    bne !digit-
                    stx rt_raw
                    lda #<$0100
                    sta rt_raw + 1
                    lda #>$0100
                    sta rt_raw + 2
                    rts
            """),
        ("rt_set_time", ["rt_time_table"], """
            // Sets TI$ to the text at A and Y, which has to be six digits.
            rt_set_time:
                    sta rt_ptr
                    sty rt_ptr + 1
                    ldy #0
                    sty rt_a
                    sty rt_a + 1
                    sty rt_b
                    lda (rt_ptr), y
                    cmp #6
                    bne !illegal+
                    iny
                    lda (rt_ptr), y
                    sta rt_from
                    iny
                    lda (rt_ptr), y
                    sta rt_from + 1
                    ldy #0
            !digit: lda (rt_from), y
                    sec
                    sbc #'0'
                    bcc !illegal+
                    cmp #10
                    bcs !illegal+
                    tax
            !loop:  dex
                    bmi !next+
                    lda rt_a
                    clc
                    adc rt_time_low, y
                    sta rt_a
                    lda rt_a + 1
                    adc rt_time_middle, y
                    sta rt_a + 1
                    lda rt_b
                    adc rt_time_high, y
                    sta rt_b
                    jmp !loop-
            !next:  iny
                    cpy #6
                    bne !digit-
                    lda rt_a
                    ldx rt_a + 1
                    ldy rt_b
                    jmp KERNAL_SETTIM
            !illegal:
                    ldx #14             // ?ILLEGAL QUANTITY ERROR
                    jmp rt_error
            """),
    ];

    private static readonly (string Name, string[] Needs, string Code)[] Texts =
    [
        ("rt_raw", [], """
            // The length and address of a text that isn't in a variable.
            rt_raw: .byte 0, 0, 0
            """),
        ("rt_text_new", [], """
            // Empties the text with number X / 3 in rt_texts.
            rt_text_new:
                    lda rt_texts, x
                    beq !+
                    lda rt_texts + 1, x
                    sta rt_from
                    lda rt_texts + 2, x
                    sta rt_from + 1
                    jsr rt_text_free
                    lda #0
                    sta rt_texts, x
            !:      rts

            // Notes that nothing uses the text at rt_from any more. Each text has the address of its variable and its length in front.
            rt_text_free:
                    lda rt_from
                    cmp #<vars_end
                    lda rt_from + 1
                    sbc #>vars_end
                    bcc !+              // a text in the program itself
                    lda rt_from
                    sec
                    sbc #2
                    sta rt_from
                    lda rt_from + 1
                    sbc #0
                    sta rt_from + 1
                    ldy #0
                    tya
                    sta (rt_from), y
            !:      rts
            """),
        ("rt_text_append", ["rt_text_new", "rt_text_room"], """
            // Adds the text at A and Y to the one with number X / 3 in rt_texts.
            rt_text_append:
                    sta rt_ptr
                    sty rt_ptr + 1
                    ldy #0
                    sty rt_b
                    lda (rt_ptr), y
                    sta rt_b + 1
            // The same for rt_b + 1 characters, after the first rt_b.
            rt_text_add:
                    lda rt_b + 1
                    beq !done+
                    clc
                    adc rt_texts, x
                    bcc !+
                    ldx #23             // ?STRING TOO LONG ERROR
                    jmp rt_error
            !:      sta rt_r
                    jsr rt_text_room
                    lda rt_texts, x
                    beq !new+
                    clc
                    adc rt_texts + 1, x
                    tay
                    lda rt_texts + 2, x
                    adc #0
                    cmp rt_heap + 1
                    bne !move+
                    cpy rt_heap
                    beq !add+
            !move:  lda rt_texts + 1, x // it isn't the last text in memory, so it becomes that first
                    sta rt_from
                    lda rt_texts + 2, x
                    sta rt_from + 1
                    jsr !begin+
                    lda rt_texts, x
                    jsr !copy+
                    jsr rt_text_free
                    jmp !add+
            !new:   jsr !begin+
            !add:   ldy #1
                    lda (rt_ptr), y
                    clc
                    adc rt_b
                    sta rt_from
                    iny
                    lda (rt_ptr), y
                    adc #0
                    sta rt_from + 1
                    lda rt_b + 1
                    jsr !copy+
                    lda rt_texts + 1, x
                    sec
                    sbc #1
                    sta rt_from
                    lda rt_texts + 2, x
                    sbc #0
                    sta rt_from + 1
                    ldy #0
                    lda rt_r
                    sta (rt_from), y
                    sta rt_texts, x
            !done:  rts

            !begin: ldy #0
                    txa
                    clc
                    adc #<rt_texts
                    sta (rt_heap), y
                    iny
                    lda #>rt_texts
                    adc #0
                    sta (rt_heap), y
                    lda rt_heap
                    clc
                    adc #3
                    sta rt_heap
                    sta rt_texts + 1, x
                    lda rt_heap + 1
                    adc #0
                    sta rt_heap + 1
                    sta rt_texts + 2, x
                    rts

            !copy:  sta rt_t            // A characters from rt_from to the end of the text memory
                    tay
            !loop:  dey
                    lda (rt_from), y
                    sta (rt_heap), y
                    tya
                    bne !loop-
                    lda rt_heap
                    clc
                    adc rt_t
                    sta rt_heap
                    bcc !+
                    inc rt_heap + 1
            !:      rts
            """),
        ("rt_text_room", ["rt_text_collect"], """
            // Makes sure that there is room for a text of rt_r characters.
            rt_text_room:
                    jsr !check+
                    bcc !+
                    jsr rt_text_collect
                    jsr !check+
                    bcc !+
                    ldx #16             // ?OUT OF MEMORY ERROR
                    jmp rt_error
            !check: lda rt_heap
                    clc
                    adc rt_r
                    tay
                    lda rt_heap + 1
                    adc #0
                    cpy #<(TEXT_END - 2)
                    sbc #>(TEXT_END - 2)
            !:      rts
            """),
        ("rt_text_collect", [], """
            // Moves the texts in use together, over those that nothing uses any more.
            rt_text_collect:
                    lda #<vars_end
                    sta $22             // from here
                    sta $24             // to here
                    lda #>vars_end
                    sta $23
                    sta $25
            !loop:  lda $22
                    cmp rt_heap
                    lda $23
                    sbc rt_heap + 1
                    bcc !+
                    lda $24
                    sta rt_heap
                    lda $25
                    sta rt_heap + 1
                    rts
            !:      ldy #2
                    lda ($22), y
                    sta $28             // its length
                    dey
                    lda ($22), y
                    sta $27             // its variable
                    dey
                    lda ($22), y
                    sta $26
                    lda $22
                    clc
                    adc #3
                    sta $22
                    bcc !+
                    inc $23
            !:      lda $27
                    beq !next+
                    lda $26
                    sta ($24), y
                    iny
                    lda $27
                    sta ($24), y
                    iny
                    lda $28
                    sta ($24), y
                    lda $24
                    clc
                    adc #3
                    sta $24
                    bcc !+
                    inc $25
            !:      ldy #0
            !copy:  cpy $28
                    beq !+
                    lda ($22), y
                    sta ($24), y
                    iny
                    bne !copy-
            !:      ldy #1
                    lda $24
                    sta ($26), y
                    iny
                    lda $25
                    sta ($26), y
                    lda $24
                    clc
                    adc $28
                    sta $24
                    bcc !next+
                    inc $25
            !next:  lda $22
                    clc
                    adc $28
                    sta $22
                    bcc !loop-
                    inc $23
                    jmp !loop-
            """),
        ("rt_text_free_memory", ["rt_text_new", "rt_text_collect"], """
            // FRE: the memory that is left for text, in A and X.
            rt_text_free_memory:
                    jsr rt_text_collect
                    lda #<TEXT_END
                    sec
                    sbc rt_heap
                    tay
                    lda #>TEXT_END
                    sbc rt_heap + 1
                    tax
                    tya
                    rts
            """),
        ("rt_text_assign", ["rt_text_new"], """
            // Gives the text with number X / 3 in rt_texts to the variable at A and Y.
            rt_text_assign:
                    sta rt_ptr
                    sty rt_ptr + 1
                    jsr rt_text_drop
                    ldy #0
                    lda rt_texts, x
                    sta (rt_ptr), y
                    beq !+
                    iny
                    lda rt_texts + 1, x
                    sta (rt_ptr), y
                    sec
                    sbc #3
                    sta rt_from
                    iny
                    lda rt_texts + 2, x
                    sta (rt_ptr), y
                    sbc #0
                    sta rt_from + 1
                    ldy #0
                    lda rt_ptr
                    sta (rt_from), y
                    iny
                    lda rt_ptr + 1
                    sta (rt_from), y
                    lda #0
                    sta rt_texts, x
            !:      rts

            // The variable at rt_ptr doesn't need its text any more.
            rt_text_drop:
                    ldy #0
                    lda (rt_ptr), y
                    beq !+
                    iny
                    lda (rt_ptr), y
                    sta rt_from
                    iny
                    lda (rt_ptr), y
                    sta rt_from + 1
                    jmp rt_text_free
            !:      rts
            """),
        ("rt_text_set", ["rt_text_new", "rt_text_assign"], """
            // Gives the text at A and Y, which is part of the program, to the variable at rt_ptr.
            rt_text_set:
                    pha
                    sty rt_a + 1
                    jsr rt_text_drop
                    pla
                    sta rt_a
                    ldy #2
            !:      lda (rt_a), y
                    sta (rt_ptr), y
                    dey
                    bpl !-
                    rts
            """),
        ("rt_text_copy", ["rt_text_append", "rt_text_assign"], """
            // Gives a copy of the text at A and Y to the variable at rt_ptr, by way of number X / 3 in rt_texts. The text itself is
            // in a part, so it may not be there as long as the variable.
            rt_text_copy:
                    sta rt_a
                    sty rt_a + 1
                    lda rt_ptr
                    pha
                    lda rt_ptr + 1
                    pha
                    jsr rt_text_new
                    lda rt_a
                    ldy rt_a + 1
                    jsr rt_text_append
                    pla
                    tay
                    pla
                    jmp rt_text_assign
            """),
        ("rt_text_character", ["rt_text_append"], """
            // Adds the character in A to the text with number X / 3 in rt_texts.
            rt_text_character:
                    sta rt_one + 3
                    lda #<rt_one
                    ldy #>rt_one
                    jmp rt_text_append
            rt_one: .byte 1, <(rt_one + 3), >(rt_one + 3), 0
            """),
        ("rt_text_key", ["rt_text_character"], """
            // The same, but nothing for a zero: no key is pressed.
            rt_text_key:
                    cmp #0
                    beq !near+
                    jmp rt_text_character
            !near:
                    rts
            """),
        ("rt_text_left", ["rt_text_part"], """
            // LEFT$: adds the first rt_b + 1 characters of the text at A and Y to the one with number X / 3 in rt_texts.
            rt_text_left:
                    sta rt_ptr
                    sty rt_ptr + 1
                    ldy #0
                    sty rt_b
                    jmp rt_text_part
            """),
        ("rt_text_mid", ["rt_text_part"], """
            // MID$: adds rt_b + 1 characters from character number rt_b.
            rt_text_mid:
                    sta rt_ptr
                    sty rt_ptr + 1
                    ldy #0
                    lda rt_b
                    bne !+
                    ldx #14             // ?ILLEGAL QUANTITY ERROR
                    jmp rt_error
            !:      dec rt_b
                    jmp rt_text_part
            """),
        ("rt_text_part", ["rt_text_append"], """
            rt_text_part:
                    lda (rt_ptr), y
                    sec
                    sbc rt_b
                    bcc !none+
                    beq !none+
                    cmp rt_b + 1
                    bcs !+
                    sta rt_b + 1
            !:      jmp rt_text_add
            !none:  rts
            """),
        ("rt_text_right", ["rt_text_append"], """
            // RIGHT$: adds the last rt_b + 1 characters.
            rt_text_right:
                    sta rt_ptr
                    sty rt_ptr + 1
                    ldy #0
                    lda (rt_ptr), y
                    sec
                    sbc rt_b + 1
                    bcs !+
                    lda (rt_ptr), y
                    sta rt_b + 1
                    lda #0
            !:      sta rt_b
                    jmp rt_text_add
            """),
        ("rt_text_length", [], """
            // LEN of the text at A and Y.
            rt_text_length:
                    sta rt_ptr
                    sty rt_ptr + 1
                    ldy #0
                    lda (rt_ptr), y
                    rts
            """),
        ("rt_text_code", ["rt_text_length"], """
            // ASC of the text at A and Y.
            rt_text_code:
                    jsr rt_text_length
                    bne !+
                    ldx #14             // ?ILLEGAL QUANTITY ERROR
                    jmp rt_error
            !:      iny
                    lda (rt_ptr), y
                    sta rt_from
                    iny
                    lda (rt_ptr), y
                    sta rt_from + 1
                    ldy #0
                    lda (rt_from), y
                    rts
            """),
        ("rt_text_value", ["rt_text_length", "rt_num_parse"], """
            // VAL of the text at A and Y. The ROM reads it from the bottom of the stack.
            rt_text_value:
                    jsr rt_text_length
                    cmp #48
                    bcc !+
                    lda #48
            !:      tax
                    iny
                    lda (rt_ptr), y
                    sta rt_from
                    iny
                    lda (rt_ptr), y
                    sta rt_from + 1
                    ldy #0
            !loop:  dex
                    bmi !+
                    lda (rt_from), y
                    sta $0110, y
                    iny
                    bne !loop-
            !:      lda #0
                    sta $0110, y
                    lda #<$0110
                    sta $7a
                    lda #>$0110
                    sta $7b
                    jmp rt_num_parse
            """),
        ("rt_text_print", ["rt_text_length"], """
            // Prints the text at A and Y.
            rt_text_print:
                    jsr rt_text_length
                    tax
                    beq !done+
                    iny
                    lda (rt_ptr), y
                    sta rt_from
                    iny
                    lda (rt_ptr), y
                    sta rt_from + 1
                    ldy #0
            !loop:  lda (rt_from), y
                    jsr KERNAL_CHROUT
                    iny
                    dex
                    bne !loop-
            !done:  rts
            """),
        ("rt_text_compare", [], """
            // Compares the text at rt_a with the one at A and Y. A is 0 when they are equal, 1 when the first comes later, and 255 when it comes first.
            rt_text_compare:
                    sta rt_ptr
                    sty rt_ptr + 1
                    ldy #2
                    lda (rt_a), y
                    sta rt_from + 1
                    lda (rt_ptr), y
                    sta $23
                    dey
                    lda (rt_a), y
                    sta rt_from
                    lda (rt_ptr), y
                    sta $22
                    dey
                    lda (rt_a), y
                    sta rt_r
                    lda (rt_ptr), y
                    sta rt_r + 1
            !loop:  cpy rt_r
                    beq !end+
                    cpy rt_r + 1
                    beq !more+
                    lda (rt_from), y
                    cmp ($22), y
                    bcc !less+
                    bne !more+
                    iny
                    bne !loop-
            !end:   cpy rt_r + 1
                    beq !same+
            !less:  lda #255
                    rts
            !more:  lda #1
                    rts
            !same:  lda #0
                    rts
            """),
        ("rt_read_number", ["rt_num_load", "rt_no_data"], """
            // The next DATA item, when they are decimal numbers.
            rt_read_number:
                    lda rt_data
                    cmp #<data_end
                    lda rt_data + 1
                    sbc #>data_end
                    bcc !near+
                    jmp rt_no_data
            !near:
                    lda rt_data
                    ldy rt_data + 1
                    jsr rt_num_load
                    lda rt_data
                    clc
                    adc #5
                    sta rt_data
                    bcc !+
                    inc rt_data + 1
            !:      rts
            """),
        ("rt_no_data", [], """
            rt_no_data:
                    ldx #13             // ?OUT OF DATA ERROR
                    jmp rt_error
            """),
        ("rt_read_text", ["rt_raw", "rt_no_data"], """
            // The next DATA item, in rt_raw. Each has its length in front.
            rt_read_text:
                    lda rt_data
                    cmp #<data_end
                    lda rt_data + 1
                    sbc #>data_end
                    bcc !near+
                    jmp rt_no_data
            !near:
                    ldy #0
                    lda (rt_data), y
                    sta rt_raw
                    lda rt_data
                    clc
                    adc #1
                    sta rt_raw + 1
                    lda rt_data + 1
                    adc #0
                    sta rt_raw + 2
                    lda rt_raw
                    sec
                    adc rt_data
                    sta rt_data
                    bcc !+
                    inc rt_data + 1
            !:      rts
            """),
        ("rt_raw_number", ["rt_raw", "rt_text_value"], """
            // Reads the number in rt_raw. The zero flag is clear when there is more than a number.
            rt_raw_number:
                    lda #<rt_raw
                    ldy #>rt_raw
                    jsr rt_text_value
                    ldy #0
                    lda ($7a), y
                    rts
            """),
        ("rt_read_text_number", ["rt_read_text", "rt_raw_number"], """
            // The next DATA item as a number, when some items are text.
            rt_read_text_number:
                    jsr rt_read_text
                    jsr rt_raw_number
                    beq !+
                    ldx #22             // ?TYPE MISMATCH ERROR
                    jmp rt_error
            !:      rts
            """),
    ];

    private static readonly (string Name, string[] Needs, string Code)[] Keyboard =
    [
        ("rt_input_line", [], """
            // Reads a line from the keyboard to $0200. A is zero when it is empty.
            rt_input_line:
                    lda #0
                    sta rt_input_file
                    jsr rt_input_read
                    lda #13
                    jsr KERNAL_CHROUT
                    lda $0200
                    rts
            // The same from the file or the keyboard, whichever is open for input.
            rt_input_read:
                    ldx #0
            !loop:  jsr KERNAL_CHRIN
                    cmp #13
                    beq !done+
                    sta $0200, x
                    inx
                    cpx #89
                    bcc !+
                    ldx #23             // ?STRING TOO LONG ERROR
                    jmp rt_error
            !:      lda rt_input_file
                    beq !loop-
                    jsr KERNAL_READST
                    beq !loop-
            !done:  lda #0
                    sta $0200, x
                    sta rt_input_at
                    rts
            """),
        ("rt_input_item", ["rt_input_line", "rt_raw"], """
            // The next part of the line, up to a comma, in rt_raw. Reads another line when nothing is left of this one.
            rt_input_item:
                    ldx rt_input_at
                    cpx #$ff
                    bne !+
                    lda rt_input_file
                    beq !ask+
                    jsr rt_input_read
                    jmp !line+
            !ask:   lda #'?'
                    jsr KERNAL_CHROUT
                    jsr KERNAL_CHROUT
                    lda #' '
                    jsr KERNAL_CHROUT
                    jsr rt_input_line
            !line:  ldx #0
            !:      lda $0200, x
                    cmp #' '
                    bne !+
                    inx
                    bne !-
            !:      ldy #0
                    cmp #$22
                    beq !quoted+
                    stx rt_raw + 1
            !loop:  lda $0200, x
                    beq !end+
                    cmp #','
                    beq !end+
                    cmp #':'
                    beq !end+
                    inx
                    iny
                    bne !loop-
            !quoted:
                    inx
                    stx rt_raw + 1
            !loop:  lda $0200, x
                    beq !end+
                    cmp #$22
                    beq !skip+
                    inx
                    iny
                    bne !loop-
            !skip:  inx                 // to the comma behind the closing quote
                    lda $0200, x
                    beq !end+
                    cmp #','
                    bne !skip-
            !end:   sty rt_raw
                    ldy #>$0200
                    sty rt_raw + 2
                    ldy #$ff
                    cmp #0
                    beq !+
                    inx
                    stx rt_input_at
                    rts
            !:      sty rt_input_at
                    rts
            """),
        ("rt_input_done", ["rt_input_line", "rt_print"], """
            // Says so when there was more in the line than variables.
            rt_input_done:
                    lda rt_input_at
                    cmp #$ff
                    beq !+
                    lda #<rt_extra_ignored
                    ldy #>rt_extra_ignored
                    jmp rt_print
            !:      rts
            rt_extra_ignored:           // ?EXTRA IGNORED
                    .byte $3f, $45, $58, $54, $52, $41, $20, $49, $47, $4e, $4f, $52, $45, $44, 13, 0
            """),
        ("rt_input_again", ["rt_print"], """
            rt_input_again:
                    lda #<rt_redo
                    ldy #>rt_redo
                    jmp rt_print
            rt_redo:                    // ?REDO FROM START
                    .byte $3f, $52, $45, $44, $4f, $20, $46, $52, $4f, $4d, $20, $53, $54, $41, $52, $54, 13, 0
            """),
        ("rt_key_digit", [], """
            // The number of the digit in A, or 0 for any other key.
            rt_key_digit:
                    sec
                    sbc #'0'
                    cmp #10
                    bcc !+
                    lda #0
            !:      rts
            """),
    ];

    private static readonly (string Name, string[] Needs, string Code)[] Files =
    [
        ("rt_file_error", [], """
            // The KERNAL's error numbers are BASIC's too. Zero stands for the STOP key.
            rt_file_error:
                    tax
                    bne !+
                    ldx #30
            !:      jmp rt_error
            """),
        ("rt_channel_out", ["rt_file_error"], """
            // What is printed goes to the file with the number in A.
            rt_channel_out:
                    tax
                    jsr KERNAL_CHKOUT
                    bcc !near+
                    jmp rt_file_error
            !near:
                    lda #1
                    sta rt_channel
                    rts
            """),
        ("rt_channel_in", ["rt_file_error"], """
            // Input comes from the file with the number in A.
            rt_channel_in:
                    tax
                    jsr KERNAL_CHKIN
                    bcc !near+
                    jmp rt_file_error
            !near:
                    lda #$ff
                    sta rt_input_at
                    sta rt_input_file
                    rts
            """),
        ("rt_channel_off", [], """
            // Back to the screen and the keyboard.
            rt_channel_off:
                    lda #0
                    sta rt_channel
                    jmp KERNAL_CLRCHN
            """),
        ("rt_file_set", [], """
            // Sets the file number (rt_a), device (rt_a + 1), channel (rt_b) and name (at A and Y) for the KERNAL.
            rt_file_set:
                    sta rt_ptr
                    sty rt_ptr + 1
                    ldy #2
                    lda (rt_ptr), y
                    pha
                    dey
                    lda (rt_ptr), y
                    tax
                    dey
                    lda (rt_ptr), y
                    sta rt_t
                    pla
                    tay
                    lda rt_t
                    jsr KERNAL_SETNAM
                    lda rt_a
                    ldx rt_a + 1
                    ldy rt_b
                    jmp KERNAL_SETLFS
            """),
        ("rt_open", ["rt_file_error", "rt_file_set"], """
            rt_open:
                    jsr rt_file_set
                    jsr KERNAL_OPEN
                    bcc !+
                    jmp rt_file_error
            !:      rts
            """),
        ("rt_load", ["rt_file_error", "rt_file_set", KsbDrive.Load], """
            // Loads a file to the address it has inside.
            rt_load:
                    jsr rt_file_set
                    jsr rt_drive_load
                    bcc !+
                    jmp rt_file_error
            !:      jsr KERNAL_READST
                    and #$bf
                    beq !+
                    ldx #29             // ?LOAD ERROR
                    jmp rt_error
            !:      rts
            """),
        ("rt_save", ["rt_file_error"], """
            // Saves the memory from rt_a to rt_b.
            rt_save:
                    ldx rt_b
                    ldy rt_b + 1
                    inx
                    bne !+
                    iny
            !:      lda #rt_a
                    jsr KERNAL_SAVE
                    bcc !+
                    jmp rt_file_error
            !:      rts
            """),
        ("rt_load_program", ["rt_file_set"], """
            // Loads another program in place of this one and runs it. The last steps are done from the tape buffer.
            rt_load_program:
                    jsr rt_file_set
                    ldy $b7
            !:      dey
                    bmi !+
                    lda ($bb), y
                    sta $0370, y
                    jmp !-
            !:      lda #<$0370
                    sta $bb
                    lda #>$0370
                    sta $bc
                    ldx #rt_loader_end - rt_loader - 1
            !:      lda rt_loader_code, x
                    sta rt_loader, x
                    dex
                    bpl !-
                    jsr rt_finish
                    jmp rt_loader
            rt_loader_code:
                    .pseudopc $0334 {
                rt_loader:
                    lda #0
                    ldx #<$0801
                    ldy #>$0801
                    jsr KERNAL_LOAD
                    bcs !+
                    stx $2d
                    sty $2e
                    jsr $a533           // the links between the lines
                    jsr $a659           // the start of the program, and CLR
                    jmp $a7ae           // RUN
                !:  tax
                    jmp $a437
                rt_loader_end:
                    }
            """),
    ];

    // The last field, because it is made from the ones above.
    public static readonly IReadOnlyDictionary<string, (string[] Needs, string Code)> Routines = All();
}
