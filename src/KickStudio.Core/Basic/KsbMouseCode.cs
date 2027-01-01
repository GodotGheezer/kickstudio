namespace KickStudio.Core.Basic;

/// <summary>
/// The pointer of a 1351 mouse. The SID measures the mouse all the time and gives two numbers, which go up as it moves right
/// and up and begin again after 63. Once a frame the interrupt moves the pointer by what changed.
/// </summary>
internal static class KsbMouseCode
{
    public const int LastX = 511;

    public const int LastY = 255;

    /// <summary>The variables. The first three are in the order of the table with their first values, each with x and y as two bytes.</summary>
    public static readonly IReadOnlyList<(string Name, int Size)> Variables =
    [
        ("rt_mouse_at", 4),
        ("rt_mouse_first", 4),
        ("rt_mouse_last", 4),
        ("rt_mouse_port", 1),       // 0 for OFF
        ("rt_mouse_wait", 1),       // frames until the SID has measured the right port
        ("rt_mouse_pot", 3),        // what the SID gave, for x in the first byte and y in the third
        ("rt_mouse_new", 2),
    ];

    public const string Start = """
                ldx #11                 // the pointer begins in the middle, and can go to every place on the screen
        !:      lda rt_mouse_start, x
                sta rt_mouse_at, x
                dex
                bpl !-
        """;

    // The SID is connected to the port that bits 6 and 7 of the keyboard's columns choose, and needs 512 cycles to measure. The
    // KERNAL's interrupt reads the keyboard and then leaves port 1 connected, so port 2 takes its turn after that, until the next
    // frame. The KERNAL returns to rt_mouse_select as if that had been interrupted.
    /// <summary>Comes before the jump to the KERNAL's interrupt.</summary>
    public const string SelectPort2 = """
                lda rt_mouse_port
                cmp #2
                bne !+
                lda #$7f                // the KERNAL looks for the STOP key in this column
                sta CIA1_PORT_A
                lda #>rt_mouse_select
                pha
                lda #<rt_mouse_select
                pha
                php
                pha                     // for A, X and Y
                pha
                pha
                jmp KERNAL_IRQ
        rt_mouse_select:
                lda #$bf
                sta CIA1_PORT_A
                jmp KERNAL_IRQ_EXIT
        !:
        """;

    public const string Routines = """

        // Follows the mouse in port A.
        rt_mouse_on:
                cmp rt_mouse_port
                beq !+
                ldx #2
                stx rt_mouse_wait
                sta rt_mouse_port
        !:      rts

        // The x of the pointer in A and X. The interrupt can change it in between.
        rt_mouse_x:
                ldx rt_mouse_at + 1
                lda rt_mouse_at
                cpx rt_mouse_at + 1
                bne rt_mouse_x
                cpx #0                  // the flags are for X, as after LDX
                rts

        // Keeps the pointer between x rt_a and rt_b, and y rt_r and rt_r + 1.
        rt_mouse_limit:
                sei
                lda rt_a
                sta rt_mouse_first
                lda rt_a + 1
                sta rt_mouse_first + 1
                lda rt_b
                sta rt_mouse_last
                lda rt_b + 1
                sta rt_mouse_last + 1
                lda rt_r
                sta rt_mouse_first + 2
                lda rt_r + 1
                sta rt_mouse_last + 2
                ldx #2
        !:      lda rt_mouse_at, x
                ldy rt_mouse_at + 1, x
                jsr rt_mouse_place
                dex
                dex
                bpl !-
                cli
                rts

        // Puts the pointer at x rt_a and y rt_b, or as near as the limits allow.
        rt_mouse_move:
                sei
                ldx #0
                lda rt_a
                ldy rt_a + 1
                jsr rt_mouse_place
                ldx #2
                lda rt_b
                ldy rt_b + 1
                jsr rt_mouse_place
                cli
                rts

        // Moves the pointer once a frame.
        rt_mouse_follow:
                lda rt_mouse_port
                beq !out+
                lda rt_mouse_wait
                beq !+
                dec rt_mouse_wait
                lda SID_POT_X
                sta rt_mouse_pot
                lda SID_POT_Y
                sta rt_mouse_pot + 2
        !out:   rts
        !:      ldx #0
                lda SID_POT_X
                jsr rt_mouse_axis
                ldx #2
                lda SID_POT_Y

        // Moves x with 0 in X, or y with 2, to where the SID's number in A says.
        rt_mouse_axis:
                sta rt_mouse_new
                sec
                sbc rt_mouse_pot, x
                and #$7f
                cmp #$40
                bcs !back+
                lsr                     // the lowest bit is noise
                beq !out-
                ldy #0
                beq !moved+
        !back:  ora #$c0
                cmp #$ff
                beq !out-
                sec
                ror
                ldy #$ff
        !moved: pha
                lda rt_mouse_new
                sta rt_mouse_pot, x
                pla
                cpx #0
                beq !+
                eor #$ff                // up is less on the screen, and more for the mouse
                clc
                adc #1
                ldy #0
                cmp #$80
                bcc !+
                dey
        !:      clc
                adc rt_mouse_at, x
                sta rt_mouse_new
                tya
                adc rt_mouse_at + 1, x
                tay
                lda rt_mouse_new

        // Puts the pointer at A and Y, or at the limit before that, in x with 0 in X, or in y with 2.
        rt_mouse_place:
                sta rt_mouse_new
                sty rt_mouse_new + 1
                cpy #$80
                bcs !first+             // below 0
                cmp rt_mouse_first, x
                tya
                sbc rt_mouse_first + 1, x
                bcs !+
        !first: lda rt_mouse_first, x
                sta rt_mouse_new
                lda rt_mouse_first + 1, x
                sta rt_mouse_new + 1
        !:      lda rt_mouse_last, x
                cmp rt_mouse_new
                lda rt_mouse_last + 1, x
                sbc rt_mouse_new + 1
                bcs !+
                lda rt_mouse_last, x
                sta rt_mouse_new
                lda rt_mouse_last + 1, x
                sta rt_mouse_new + 1
        !:      php
                sei                     // both bytes change at once
                lda rt_mouse_new
                sta rt_mouse_at, x
                lda rt_mouse_new + 1
                sta rt_mouse_at + 1, x
                plp
                rts

        rt_mouse_start: .word 184, 150, 24, 50, 343, 249
        """;
}
