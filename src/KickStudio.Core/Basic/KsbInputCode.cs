using System.Globalization;

namespace KickStudio.Core.Basic;

/// <summary>The routines of PRESSED, PAUSE and ZONE.</summary>
internal static class KsbInputCode
{
    /// <summary>Each has port 2 first and then port 1, in the order of the CIA's registers.</summary>
    public static readonly IReadOnlyList<(string Name, int Size)> PressedVariables =
    [
        ("rt_press_before", 2),     // what the port had a frame ago. At first all seems to be held, so nothing is pressed
        ("rt_press_new", 2),        // what was pressed and nobody asked for yet
        ("rt_press_age", 2),        // how many VSYNCs that counts for
    ];

    /// <summary>A press that nobody asks for is forgotten after this many VSYNCs, so it does nothing much later.</summary>
    private const int PressAge = 5;

    public const string PressedAtVsync = """
                sei
                ldx #1
        !:      dec rt_press_age, x
                bne !next+
                inc rt_press_age, x     // it stays 1, so the next VSYNC clears again
                lda #0
                sta rt_press_new, x
        !next:  dex
                bpl !-
                cli
        """;

    public static readonly string Pressed = $$"""

        // Notes once a frame what was pressed on the joysticks.
        rt_press_follow:
                ldx #1
        !loop:  lda CIA1_PORT_A, x
                tay
                eor #$ff
                and rt_press_before, x
                beq !+
                ora rt_press_new, x
                sta rt_press_new, x
                lda #{{PressAge + 1}}
                sta rt_press_age, x
        !:      tya
                sta rt_press_before, x
                dex
                bpl !loop-
                rts

        // Whether bit A of port X was pressed. The next time it is zero, until it is pressed again.
        rt_pressed:
                sta rt_t
                eor #$ff
                tay
                sei
                lda rt_press_new, x
                and rt_t
                pha
                tya
                and rt_press_new, x
                sta rt_press_new, x
                cli
                pla
                rts
        """;

    public const string Pause = """

        // Waits for as many frames as A and X say.
        rt_pause:
                sta rt_pause_left
                stx rt_pause_left + 1
        !loop:  lda rt_pause_left
                ora rt_pause_left + 1
                beq !done+
                jsr rt_vsync
                lda rt_pause_left
                bne !+
                dec rt_pause_left + 1
        !:      dec rt_pause_left
                jmp !loop-
        !done:  rts
        """;

    private static readonly string[] Edges = ["left", "top", "right", "bottom"];

    /// <summary>The zones, with an item for number 0 that is never used, and the one that is being made.</summary>
    /// <param name="zones">The highest number.</param>
    public static IEnumerable<(string Name, int Size)> ZoneVariables(int zones) =>
        [("rt_zone_new", 9), ("rt_zone_on", zones + 1), .. Edges.SelectMany(e => new[] { ($"rt_zone_{e}_lo", zones + 1), ($"rt_zone_{e}_hi", zones + 1) })];

    public static string ZoneRoutines(int zones, bool finds)
    {
        var copy = string.Join('\n', Edges.SelectMany((e, i) => new[]
        {
            $"        lda rt_zone_new + {2 * i}", $"        sta rt_zone_{e}_lo, x", $"        lda rt_zone_new + {(2 * i) + 1}", $"        sta rt_zone_{e}_hi, x",
        }));
        var find = string.Create(CultureInfo.InvariantCulture, $"""

            // The lowest zone that the place x rt_a, y rt_b is in, or 0.
            rt_zone_find:
                    ldx #1
            !loop:  lda rt_zone_on, x
                    beq !next+
                    lda rt_a
                    cmp rt_zone_left_lo, x
                    lda rt_a + 1
                    sbc rt_zone_left_hi, x
                    bcc !next+
                    lda rt_zone_right_lo, x
                    cmp rt_a
                    lda rt_zone_right_hi, x
                    sbc rt_a + 1
                    bcc !next+
                    lda rt_b
                    cmp rt_zone_top_lo, x
                    lda rt_b + 1
                    sbc rt_zone_top_hi, x
                    bcc !next+
                    lda rt_zone_bottom_lo, x
                    cmp rt_b
                    lda rt_zone_bottom_hi, x
                    sbc rt_b + 1
                    bcc !next+
                    txa
                    rts
            !next:  inx
                    cpx #{zones + 1}
                    bne !loop-
                    lda #0
                    rts
            """);
        return string.Create(CultureInfo.InvariantCulture, $"""

            // Makes the zone that is at A and Y: left, top, right, bottom and its number.
            rt_zone_fixed:
                    sta rt_ptr
                    sty rt_ptr + 1
                    ldy #8
            !:      lda (rt_ptr), y
                    sta rt_zone_new, y
                    dey
                    bpl !-
            // Makes the zone that is in rt_zone_new.
            rt_zone_set:
                    ldx rt_zone_new + 8
                    beq !+
                    cpx #{zones + 1}
                    bcs !+
            {copy}
                    lda #1
                    sta rt_zone_on, x
            !:      rts

            // Takes away the zone with number A.
            rt_zone_off:
                    cmp #{zones + 1}
                    bcs !+
                    tax
                    lda #0
                    sta rt_zone_on, x
            !:      rts

            // Takes away all of them.
            rt_zone_clear:
                    ldx #{zones}
                    lda #0
            !:      sta rt_zone_on, x
                    dex
                    bne !-
                    rts
            {(finds ? find : "")}
            """);
    }
}
