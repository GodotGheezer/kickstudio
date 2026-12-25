namespace KickStudio.Core.Basic;

/// <summary>The machine code routines that converted programs call. Only those a program needs go into it.</summary>
/// <remarks>
/// They and the generated code use zero page $57-$6f, which BASIC only needs for decimal maths, so a program can end and go
/// back to READY. The sound player's $fb and $fc stay free.
/// </remarks>
internal sealed class KsbRuntime
{
    /// <summary>Zero page for the parts of an expression that have to wait, two bytes each.</summary>
    public const int FastTemporaries = 6;

    public const string ZeroPage = """
        // Zero page. BASIC only uses these bytes for decimal maths.
        .label tmp0 = $57
        .label tmp1 = $59
        .label tmp2 = $5b
        .label tmp3 = $5d
        .label tmp4 = $5f
        .label tmp5 = $61
        .label rt_a = $63       // the first number of a calculation, and the result of a division
        .label rt_b = $65       // the second number
        .label rt_r = $67       // working space
        .label rt_ptr = $69
        .label rt_t = $6b
        .label rt_sign = $6c
        .label rt_data = $6d    // the next DATA item
        .label rt_stack = $6f   // the stack pointer to end the program with
        """;

    private static readonly Dictionary<string, (string[] Needs, string Code)> Routines = new(StringComparer.Ordinal)
    {
        ["rt_mul8"] = ([], """
            // rt_a * rt_b, one byte each. The result is in A (low) and X (high).
            rt_mul8:
                    lda #0
                    ldx #8
                    lsr rt_a
            !loop:  bcc !+
                    clc
                    adc rt_b
            !:      ror
                    ror rt_a
                    dex
                    bne !loop-
                    tax
                    lda rt_a
                    rts
            """),
        ["rt_mul16"] = ([], """
            // rt_a * rt_b, two bytes each. The low 16 bits of the result are in A and X.
            rt_mul16:
                    lda #0
                    sta rt_r
                    sta rt_r + 1
            !loop:  lsr rt_a + 1
                    ror rt_a
                    bcc !+
                    clc
                    lda rt_r
                    adc rt_b
                    sta rt_r
                    lda rt_r + 1
                    adc rt_b + 1
                    sta rt_r + 1
            !:      asl rt_b
                    rol rt_b + 1
                    lda rt_a
                    ora rt_a + 1
                    bne !loop-
                    lda rt_r
                    ldx rt_r + 1
                    rts
            """),
        ["rt_div8"] = ([], """
            // rt_a / rt_b, one byte each. The result is in A. Dividing by zero gives 255.
            rt_div8:
                    lda #0
                    ldx #8
                    asl rt_a
            !loop:  rol
                    bcs !+
                    cmp rt_b
                    bcc !next+
            !:      sbc rt_b
                    sec
            !next:  rol rt_a
                    dex
                    bne !loop-
                    lda rt_a
                    rts
            """),
        ["rt_div16"] = ([], """
            // rt_a / rt_b, two bytes each. The result is in A and X. Dividing by zero gives 65535.
            rt_div16:
                    lda #0
                    sta rt_r
                    sta rt_r + 1
                    ldx #16
            !loop:  asl rt_a
                    rol rt_a + 1
                    rol rt_r
                    rol rt_r + 1
                    bcs !subtract+
                    lda rt_r
                    cmp rt_b
                    lda rt_r + 1
                    sbc rt_b + 1
                    bcc !next+
            !subtract:
                    lda rt_r
                    sec
                    sbc rt_b
                    sta rt_r
                    lda rt_r + 1
                    sbc rt_b + 1
                    sta rt_r + 1
                    inc rt_a
            !next:  dex
                    bne !loop-
                    lda rt_a
                    ldx rt_a + 1
                    rts
            """),
        ["rt_div16_signed"] = (["rt_div16", "rt_negate"], """
            // The same for numbers that can be below zero.
            rt_div16_signed:
                    lda rt_a + 1
                    eor rt_b + 1
                    sta rt_sign
                    ldx rt_a + 1
                    bpl !+
                    lda rt_a
                    jsr rt_negate
                    sta rt_a
                    stx rt_a + 1
            !:      ldx rt_b + 1
                    bpl !+
                    lda rt_b
                    jsr rt_negate
                    sta rt_b
                    stx rt_b + 1
            !:      jsr rt_div16
                    bit rt_sign
                    bmi rt_negate
                    rts
            """),
        ["rt_negate"] = ([], """
            // Changes the sign of the number in A and X.
            rt_negate:
                    eor #$ff
                    clc
                    adc #1
                    sta rt_t
                    txa
                    eor #$ff
                    adc #0
                    tax
                    lda rt_t
                    rts
            """),
        ["rt_print"] = ([], """
            // Prints the text at A and Y, up to a zero byte.
            rt_print:
                    sta rt_ptr
                    sty rt_ptr + 1
                    ldy #0
            !loop:  lda (rt_ptr), y
                    beq !done+
                    jsr KERNAL_CHROUT
                    iny
                    bne !loop-
                    inc rt_ptr + 1
                    bne !loop-
            !done:  rts
            """),
        ["rt_print_integer"] = (["rt_print_word", "rt_negate"], """
            // Prints the number in A and X, which can be below zero, the way BASIC does.
            rt_print_integer:
                    ldy #' '
                    cpx #$80
                    bcc !+
                    jsr rt_negate
                    ldy #'-'
                    bne !+
            // Prints the number in A and X the way BASIC does, with a space before it and a step to the right after it.
            rt_print_word:
                    ldy #' '
            !:      sta rt_a
                    stx rt_a + 1
                    tya
                    jsr KERNAL_CHROUT
                    ldy #4              // powers of ten to go
                    ldx #0              // the digit, with bit 7 set once a digit has been printed
            !digit: lda rt_a
                    sec
                    sbc rt_tens_low, y
                    pha
                    lda rt_a + 1
                    sbc rt_tens_high, y
                    bcc !print+
                    sta rt_a + 1
                    pla
                    sta rt_a
                    inx
                    bne !digit-
            !print: pla
                    txa
                    bne !+
                    cpy #0
                    bne !next+          // no zeros at the front
            !:      and #$0f
                    ora #'0'
                    jsr KERNAL_CHROUT
                    ldx #$80
            !next:  dey
                    bpl !digit-
                    lda #29             // cursor right
                    jmp KERNAL_CHROUT
            rt_tens_low:
                    .byte <1, <10, <100, <1000, <10000
            rt_tens_high:
                    .byte >1, >10, >100, >1000, >10000
            """),
        ["rt_right"] = ([], """
            // Moves the cursor to the right, as often as A says.
            rt_right:
                    tay
                    beq !done+
                    lda #29
            !loop:  jsr KERNAL_CHROUT
                    dey
                    bne !loop-
            !done:  rts
            """),
        ["rt_tab"] = (["rt_right"], """
            // Moves the cursor to the column in A, unless it is past it.
            rt_tab: sta rt_t
                    sec
                    jsr KERNAL_PLOT
                    sty rt_r
                    lda rt_t
                    sec
                    sbc rt_r
                    bcs rt_right
                    rts
            """),
        ["rt_comma"] = (["rt_right"], """
            // Moves the cursor to the next column that a comma in PRINT goes to.
            rt_comma:
                    sec
                    jsr KERNAL_PLOT
                    tya
                    sec
            !loop:  sbc #10
                    bcs !loop-
                    eor #$ff
                    adc #1
                    jmp rt_right
            """),
        ["rt_sys"] = ([], """
            rt_sys: jmp (rt_ptr)
            """),
        ["rt_clear"] = ([], """
            // Sets all variables to zero, as RUN does.
            rt_clear:
                    lda #<vars_start
                    sta rt_ptr
                    lda #>vars_start
                    sta rt_ptr + 1
                    ldy #0
            !loop:  lda rt_ptr
                    cmp #<vars_end
                    lda rt_ptr + 1
                    sbc #>vars_end
                    bcs !done+
                    tya
                    sta (rt_ptr), y
                    inc rt_ptr
                    bne !loop-
                    inc rt_ptr + 1
                    bne !loop-
            !done:  rts
            """),
        ["rt_read"] = (["rt_print"], """
            // The next DATA item, in A and X.
            rt_read:
                    lda rt_data
                    cmp #<data_end
                    lda rt_data + 1
                    sbc #>data_end
                    bcs !empty+
                    ldy #0
                    .if (DATA_ITEM_SIZE == 2) {
                        iny
                        lda (rt_data), y
                        tax
                        dey
                    } else {
                        ldx #0
                    }
                    lda (rt_data), y
                    tay
                    clc
                    lda rt_data
                    adc #DATA_ITEM_SIZE
                    sta rt_data
                    bcc !+
                    inc rt_data + 1
            !:      tya
                    rts
            !empty: lda #<rt_out_of_data
                    ldy #>rt_out_of_data
                    jsr rt_print
                    jmp rt_end
            rt_out_of_data:             // ?OUT OF DATA ERROR
                    .byte 13, $3f, $4f, $55, $54, $20, $4f, $46, $20, $44, $41, $54, $41, $20, $45, $52, $52, $4f, $52, 0
            """),
    };

    private readonly HashSet<string> _used = new(StringComparer.Ordinal);

    /// <summary>Notes that the program needs a routine, and gives its name back.</summary>
    public string Use(string routine)
    {
        // Printing a number is one routine with two ways in.
        if (_used.Add(routine) && routine != "rt_print_word")
        {
            foreach (var need in Routines[routine].Needs)
            {
                Use(need);
            }
        }

        return routine;
    }

    /// <summary>The source of the routines in use.</summary>
    public IEnumerable<string> Source()
    {
        if (_used.Contains("rt_print_word"))
        {
            Use("rt_print_integer");
        }

        return Routines.Where(r => _used.Contains(r.Key)).Select(r => r.Value.Code);
    }
}
