namespace KickStudio.Core.Basic;

/// <summary>
/// The keys for KEY. A number has the line that reads the key in bits 0 to 2 and the line that selects it in bits 3 to 5.
/// Bit 6 means that SHIFT has to be up and bit 7 that it has to be down, for the keys that are two in one.
/// </summary>
internal static class KsbKeys
{
    private const int Alone = 0x40;
    private const int Shifted = 0x80;

    /// <summary>Either SHIFT key.</summary>
    public const int Shift = Alone | Shifted;

    // As in the C64's keyboard: eight selected lines with eight keys each. Spaces stand for keys without a character.
    private const string Matrix = "        " + "3WA4ZSE " + "5RD6CFTX" + "7YG8BHUV" + "9IJ0MKON" + "+PL-.:@," + "\\*;  =^/" + "1_ 2  Q ";

    private static readonly Dictionary<string, int> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["del"] = 0 | Alone, ["inst"] = 0 | Shifted, ["return"] = 1,
        ["right"] = 2 | Alone, ["rght"] = 2 | Alone, ["left"] = 2 | Shifted, ["down"] = 7 | Alone, ["up"] = 7 | Shifted,
        ["f7"] = 3 | Alone, ["f8"] = 3 | Shifted, ["f1"] = 4 | Alone, ["f2"] = 4 | Shifted,
        ["f3"] = 5 | Alone, ["f4"] = 5 | Shifted, ["f5"] = 6 | Alone, ["f6"] = 6 | Shifted,
        ["home"] = 51 | Alone, ["clr"] = 51 | Shifted, ["clear"] = 51 | Shifted,
        ["space"] = 60, ["shift"] = Shift, ["ctrl"] = 58, ["c="] = 61, ["cbm"] = 61, ["commodore"] = 61, ["stop"] = 63, ["run/stop"] = 63,
    };

    /// <summary>The number of a key, or null when there is none of that name.</summary>
    /// <param name="key">A character, or a name in braces as in a text.</param>
    public static int? Find(string key)
    {
        if (key is ['{', .., '}'])
        {
            return Names.TryGetValue(key[1..^1].Trim(), out var code) ? code : null;
        }

        if (key == " ")
        {
            return Names["space"];
        }

        // A letter of the C64, so that ← and _ are the same key.
        return key.Length == 1 && Petscii.FromChar(key[0], shiftedCapitals: false) is { } letter && Matrix.IndexOf(letter == 0x5c ? '\\' : (char)letter, StringComparison.Ordinal) is >= 0 and var index ? index : null;
    }

    public const string Code = """
        // KEY: whether key A is held. The result is in A, zero for no.
        rt_key:
                pha
                and #$c0
                beq !plain+
                lda #15                 // the left SHIFT, then the right one
                jsr rt_key_down
                bne !+
                lda #52
                jsr rt_key_down
        !:      beq !alone+
                pla
                bpl !no+
                cmp #$c0                // only SHIFT was asked for
                bne rt_key_down
                lda #1
                rts
        !alone: pla
                bpl rt_key_down
        !no:    lda #0
                rts
        !plain: pla

        // The same for a key by its place in the keyboard, in the lowest 6 bits.
        rt_key_down:
                pha
                and #7
                tax
                lda rt_key_bits, x
                sta rt_t
                pla
                and #$38
                lsr
                lsr
                lsr
                tax
                lda rt_key_bits, x
                eor #$ff
                tax
                php
                sei
                lda CIA1_PORT_A
                ora #$3f                // without what joystick 2 holds down
                tay
                lda #$ff                // no key is selected, so what shows now is joystick 1
                sta CIA1_PORT_A
                txa
                ora CIA1_PORT_A
                cmp #$ff
                bne !+                  // joystick 2 selects these keys too
                lda CIA1_PORT_B
                and rt_t
                sta rt_t
        !:      stx CIA1_PORT_A
                lda CIA1_PORT_B
                lda CIA1_PORT_B         // the second time the lines have settled
                sty CIA1_PORT_A
                eor #$ff
                and rt_t
                tax
                plp
                txa
                rts
        rt_key_bits: .byte 1, 2, 4, 8, 16, 32, 64, 128
        """;
}
