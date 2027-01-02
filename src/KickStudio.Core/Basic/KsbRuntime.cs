namespace KickStudio.Core.Basic;

/// <summary>The machine code routines that converted programs call. Only those a program needs go into it.</summary>
/// <remarks>
/// They and the generated code use zero page $02-$21. BASIC has things of its own there, so a program puts them back when it
/// ends. The sound player's $fb and $fc stay free.
/// </remarks>
internal sealed class KsbRuntime
{
    /// <summary>Zero page for the parts of an expression that have to wait, two bytes each.</summary>
    public const int FastTemporaries = 6;

    public const string ZeroPage = """
        // Zero page. BASIC gets these bytes back at the end.
        .label rt_a = $02           // the first number of a calculation, and the result of a division
        .label rt_b = $04           // the second number
        .label rt_t = $06           // working space
        .label rt_r = $08
        .label rt_ptr = $0a
        .label rt_data = $0c        // the next DATA item
        .label rt_heap = $0e        // the end of the texts in memory
        .label rt_from = $10
        .label tmp0 = $14
        .label tmp1 = $16
        .label tmp2 = $18
        .label tmp3 = $1a
        .label tmp4 = $1c
        .label tmp5 = $1e
        .label rt_stack = $20       // the stack pointer to end the program with
        .label rt_sign = $21

        // The ROM's decimal math: the current number, and the first one of a calculation.
        .label FAC_EXPONENT = $61
        .label FAC_DIGITS = $62
        .label FAC_SIGN = $66
        .label ARG_EXPONENT = $69
        .label ARG_DIGITS = $6a
        .label ARG_SIGN = $6e
        .label SIGNS = $6f
        .label FAC_ROUNDING = $70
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
                    bpl !+
                    jmp rt_negate
            !:      rts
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
        ["rt_print_integer"] = (["rt_print_word", "rt_negate", "rt_skip"], """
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
                    jmp rt_skip
            rt_tens_low:
                    .byte <1, <10, <100, <1000, <10000
            rt_tens_high:
                    .byte >1, >10, >100, >1000, >10000
            """),
        ["rt_right"] = (["rt_skip"], """
            // Moves the cursor to the right, as often as A says.
            rt_right:
                    tay
                    beq !done+
            !loop:  jsr rt_skip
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
                    bcc !+
                    jmp rt_right
            !:      rts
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
        ["rt_key"] = ([], KsbKeys.Code),
        ["rt_sys"] = ([], """
            rt_sys: jmp (rt_ptr)
            """),
        ["rt_clear"] = ([], """
            // Sets the variables from A and Y on to zero, as RUN and CLR do.
            rt_clear:
                    sta rt_ptr
                    sty rt_ptr + 1
                    sec                     // whole pages first, then the rest
                    lda #<vars_end
                    sbc rt_ptr
                    sta rt_t
                    lda #>vars_end
                    sbc rt_ptr + 1
                    tax
                    ldy #0
                    tya
                    cpx #0
                    beq !rest+
            !page:  sta (rt_ptr), y
                    iny
                    bne !page-
                    inc rt_ptr + 1
                    dex
                    bne !page-
            !rest:  cpy rt_t
                    beq !done+
                    sta (rt_ptr), y
                    iny
                    bne !rest-
            !done:  rts
            """),
        ["rt_read"] = ([], """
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
            !empty: ldx #13             // ?OUT OF DATA ERROR
                    jmp rt_error
            """),
    };

    private readonly HashSet<string> _used = new(StringComparer.Ordinal);

    /// <summary>True when the program has text that changes, which gets all the memory behind the variables.</summary>
    public bool HasText => _used.Contains("rt_text_new");

    public bool HasFiles => _used.Contains("rt_file_error");

    /// <summary>True when the program prints to files.</summary>
    public bool HasOutput => _used.Contains("rt_channel_out");

    public bool HasInput => _used.Contains("rt_input_line") || _used.Contains("rt_channel_in");

    /// <summary>Notes that the program needs a routine, and gives its name back.</summary>
    public string Use(string routine)
    {
        // Printing a number is one routine with two ways in.
        if (_used.Add(routine) && routine is not ("rt_print_word" or "rt_skip"))
        {
            foreach (var need in Find(routine).Needs)
            {
                Use(need);
            }
        }

        return routine;
    }

    /// <summary>The names of all routines there are.</summary>
    public static IEnumerable<string> Names => Routines.Keys.Concat(KsbLibrary.Routines.Keys).Concat(KsbWrapCode.Routines.Keys);

    public bool Uses(string routine) => _used.Contains(routine);

    private static (string[] Needs, string Code) Find(string routine) => Routines.TryGetValue(routine, out var own) ? own
        : KsbWrapCode.Routines.TryGetValue(routine, out var wrap) ? wrap : KsbLibrary.Routines[routine];

    /// <summary>The source of a routine with all it needs.</summary>
    public static string SourceOf(string routine)
    {
        var (needs, code) = Find(routine);
        return string.Join('\n', needs.Select(SourceOf).Prepend(code));
    }

    /// <summary>The source of the routines in use that can be anywhere in memory.</summary>
    public IEnumerable<string> Source()
    {
        if (_used.Contains("rt_print_word"))
        {
            Use("rt_print_integer");
        }

        if (_used.Contains("rt_skip"))
        {
            yield return "// Behind a number comes a step to the right" + (HasOutput ? ", or a space in a file.\nrt_skip:\n        lda rt_channel\n        beq !+\n        lda #' '\n        jmp KERNAL_CHROUT\n!:      lda #29\n        jmp KERNAL_CHROUT"
                : ".\nrt_skip:\n        lda #29\n        jmp KERNAL_CHROUT");
        }

        foreach (var (_, (_, code)) in Routines.Concat(KsbLibrary.Routines).Concat(KsbWrapCode.Routines).Where(r => _used.Contains(r.Key) && !KsbLibrary.Low.Contains(r.Key)))
        {
            yield return code;
        }
    }

    /// <summary>The source of those that have to stay below BASIC's ROM.</summary>
    public IEnumerable<string> LowSource() => KsbLibrary.Low.Where(_used.Contains).Select(r => KsbLibrary.Routines[r].Code);
}
