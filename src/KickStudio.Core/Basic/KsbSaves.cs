using System.Globalization;

namespace KickStudio.Core.Basic;

/// <summary>
/// SAVE GAME and LOAD GAME: a few variables in the flash of an EasyFlash. The last eight banks are for them. Flash can only be
/// erased 64 KB at a time and wears out after many times, so each save goes behind the one before, and an erase only comes
/// when 64 KB are full. The other 64 KB still have the last save then, so it is safe when the power goes off.
/// </summary>
/// <param name="items">The variables, in the order they are saved.</param>
/// <param name="program">The name of the program, so it doesn't load the saves of another one.</param>
internal sealed partial class KsbSaves(IReadOnlyList<KsbVariable> items, string program)
{
    /// <summary>The first of the banks with the saves.</summary>
    public const int FirstBank = 56;

    public const int MostItems = 255;

    /// <summary>What comes before the variables: a number for the program and its variables, a checksum, and the number of the save.</summary>
    private const int HeaderSize = 6;

    private const int SmallestSlot = 64;

    private const int LargestSlot = 0x2000;

    private const int SideSize = 0x10000;

    /// <summary>The most bytes that can be saved.</summary>
    public const int MostBytes = LargestSlot - HeaderSize;

    public static int SizeOf(IEnumerable<KsbVariable> variables) => variables.Sum(v => v.ItemSize * v.Count);

    private int Size { get; } = SizeOf(items);

    private int SlotSize => (int)Math.Max(SmallestSlot, System.Numerics.BitOperations.RoundUpToPowerOf2((uint)(Size + HeaderSize)));

    /// <summary>How many saves there can be before a part of the flash has to be erased.</summary>
    public int SavesPerErase => SideSize / SlotSize;

    // Neither of its bytes is $ff, which is what an erased flash has.
    private int Id
    {
        get
        {
            var hash = 2166136261;
            foreach (var c in program + string.Concat(items.Select(v => string.Create(CultureInfo.InvariantCulture, $"|{v.Type}{v.Count}"))))
            {
                hash = unchecked((hash ^ c) * 16777619);
            }

            return (int)((hash ^ (hash >> 16)) & 0x7f7f);
        }
    }

    private const string Walk = """
        // Goes through the bytes of the variables: rt_a is the place of the next one. Carry set: that was the last.
        rt_game_first:
                ldx #0
        rt_game_item:
                stx rt_game_at
                lda rt_game_low, x
                sta rt_a
                lda rt_game_high, x
                sta rt_a + 1
                lda rt_game_length_low, x
                sta rt_b
                lda rt_game_length_high, x
                sta rt_b + 1
                ldy #0
                clc
                rts
        rt_game_next_byte:
                inc rt_a
                bne !+
                inc rt_a + 1
        !:      lda rt_b
                bne !+
                dec rt_b + 1
        !:      dec rt_b
                lda rt_b
                ora rt_b + 1
                clc
                bne !+
                ldx rt_game_at
                inx
                cpx #rt_game_high - rt_game_low
                bcc rt_game_item
        !:      rts
        """;

    /// <summary>Where the variables are and how long, and the number of the one that <see cref="Walk"/> is at.</summary>
    private string Tables
    {
        get
        {
            // The two halves of the numbers in a short array are apart, but next to each other.
            string Each(string half, Func<KsbVariable, string> value) => string.Join(", ", items.Select(v => half + value(v)));
            static string Place(KsbVariable v) => v.IsSplit ? v.Label + "_lo" : v.Label;
            static string Length(KsbVariable v) => string.Create(CultureInfo.InvariantCulture, $"{v.ItemSize * v.Count}");
            return $"""
                rt_game_low: .byte {Each("<", Place)}
                rt_game_high: .byte {Each(">", Place)}
                rt_game_length_low: .byte {Each("<", Length)}
                rt_game_length_high: .byte {Each(">", Length)}
                rt_game_at: .byte 0
                """;
        }
    }

    /// <summary>The routines for an EasyFlash. They stay below $8000, where the cartridge shows up.</summary>
    /// <param name="hasInterrupt">True when an interrupt can come that has to turn the cartridge off for itself.</param>
    /// <param name="saves">True when the program has SAVE GAME, and not only LOAD GAME.</param>
    public string Routines(bool hasInterrupt, bool saves)
    {
        var code = $$"""
            // The saves are in the last banks of the cartridge, in two halves of 64 KB: the chip at $8000 and the one at $a000.
            // Each save has a slot. It begins with a number for this program, a checksum, and a number that counts the saves.
            .const SAVE_ID = {{Id}}
            .const SAVE_SIZE = {{Size}}
            .const SAVE_SLOT = {{SlotSize}}
            .const SAVE_BANK = {{FirstBank}}
            rt_game_load:
                    jsr rt_game_on
                    jsr rt_game_find
                    bcs !none+
                    lda rt_ptr
                    adc #{{HeaderSize}}
                    sta rt_from
                    lda rt_ptr + 1
                    sta rt_from + 1
                    jsr rt_game_first
            !loop:  lda (rt_from), y
                    sta (rt_a), y           // goes to the RAM below the cartridge
                    inc rt_from
                    bne !+
                    inc rt_from + 1
            !:      jsr rt_game_next_byte
                    bcc !loop-
                    lda #0                  // ST is 0 when there was a save
                    beq !+
            !none:  lda #64
            !:      sta $90
            // The cartridge goes away again.
            rt_game_off:
            {{(hasInterrupt ? "        lda #0\n        sta rt_cartridge" : "")}}
                    lda #$04
                    sta $de02
                    lda #$36
                    sta CPU_PORT
                    rts
            rt_game_on:
                    lda #$37
                    sta CPU_PORT
                    lda #$87
            {{(hasInterrupt ? "        sta rt_cartridge" : "")}}
                    sta $de02
                    rts

            {{Walk}}

            // Finds the last save. Carry clear: it is at rt_ptr in the bank rt_t. Carry set: there is none.
            rt_game_find:
                    lda #$a0
                    jsr rt_game_newest
                    bcs !low+
                    ldy #4
                    lda (rt_ptr), y
                    sta rt_game_number
                    iny
                    lda (rt_ptr), y
                    sta rt_game_number + 1
                    lda rt_ptr
                    sta rt_game_found
                    lda rt_ptr + 1
                    sta rt_game_found + 1
                    lda rt_t
                    sta rt_game_found + 2
                    jsr !low+
                    bcs !+
                    ldy #4                  // which half has the later one?
                    lda (rt_ptr), y
                    sbc rt_game_number      // carry is clear, so an equal number isn't later
                    iny
                    lda (rt_ptr), y
                    sbc rt_game_number + 1
                    bmi !+
                    clc
                    rts
            !:      lda #$a0
                    sta rt_game_side
                    lda rt_game_found
                    sta rt_ptr
                    lda rt_game_found + 1
                    sta rt_ptr + 1
                    lda rt_game_found + 2
                    sta rt_t
                    sta $de00
                    clc
                    rts
            !low:   lda #$80
            // The last save in the half at A. Later ones have later slots, so this goes backward.
            rt_game_newest:
                    sta rt_game_side
                    sta rt_ptr + 1
                    lda #0
                    sta rt_ptr
                    lda #SAVE_BANK + 8
                    sta rt_t
            !loop:  lda rt_ptr + 1
                    and #$1f
                    ora rt_ptr
                    bne !+
                    clc
                    lda rt_game_side
                    adc #$20
                    sta rt_ptr + 1
                    dec rt_t
                    lda rt_t
                    sta $de00
                    cmp #SAVE_BANK
                    bcc !none+
            !:      sec
                    lda rt_ptr
                    sbc #<SAVE_SLOT
                    sta rt_ptr
                    lda rt_ptr + 1
                    sbc #>SAVE_SLOT
                    sta rt_ptr + 1
                    jsr rt_game_check
                    bcs !loop-
                    rts
            !none:  sec
                    rts

            // Carry clear: the slot has a whole save of this program.
            rt_game_check:
                    ldy #0
                    lda (rt_ptr), y
                    cmp #<SAVE_ID
                    bne !bad+
                    iny
                    lda (rt_ptr), y
                    cmp #>SAVE_ID
                    bne !bad+
                    lda rt_ptr
                    ora #4
                    sta rt_a
                    lda rt_ptr + 1
                    sta rt_a + 1
                    jsr rt_game_sum_start
                    ldx #<(SAVE_SIZE + 2)
                    lda #>(SAVE_SIZE + 1)
                    sta rt_b
                    inc rt_b
            !loop:  lda (rt_a), y
                    jsr rt_game_sum
                    iny
                    bne !+
                    inc rt_a + 1
            !:      dex
                    bne !loop-
                    dec rt_b
                    bne !loop-
                    ldy #2
                    lda (rt_ptr), y
                    cmp rt_r
                    bne !bad+
                    iny
                    lda (rt_ptr), y
                    cmp rt_r + 1
                    bne !bad+
                    clc
                    rts
            !bad:   sec
                    rts
            rt_game_sum_start:
                    ldy #1
                    sty rt_r
                    dey
                    sty rt_r + 1
                    rts
            rt_game_sum:
                    clc
                    adc rt_r
                    sta rt_r
                    adc rt_r + 1
                    sta rt_r + 1
                    rts
            {{Tables}}
            rt_game_side: .byte 0           // the half: $80 or $a0
            rt_game_number: .word 0         // the number of the save
            rt_game_found: .byte 0, 0, 0
            """;
        if (saves)
        {
            code += "\n" + Saving;
        }

        return string.Join('\n', code.ReplaceLineEndings("\n").Split('\n').Where(l => l.Length > 0));
    }

    private const string Saving = """
        rt_game_save:
                jsr rt_game_on
                lda #0                  // the driver of the flash comes from the first bank
                sta $de00
                tay
        !:      lda $b800, y
                sta rt_game_driver, y
                lda $b900, y
                sta rt_game_driver + $100, y
                lda $ba00, y
                sta rt_game_driver + $200, y
                iny
                bne !-
                lda #8                  // wait for the beam, and how long
                sta rt_game_patience
                lda #0                  // the first call takes longer, about 60 lines, so it has to begin right below the screen
                sta rt_game_ready
                lda #<(rt_game_driver + 20)
                ldx #>(rt_game_driver + 20)
                jsr rt_game_drive
                lda #8
                sta rt_game_patience
                sta rt_game_ready
                bcs !failed+
                jsr rt_game_find
                bcs !new+
                ldy #4
                lda (rt_ptr), y
                adc #1
                sta rt_game_number
                iny
                lda (rt_ptr), y
                adc #0
                sta rt_game_number + 1
                jsr rt_game_next_slot   // behind the last save
                jmp !look+
        !new:   lda #$80
                sta rt_game_side
                jsr rt_game_first_slot
        !look:  jsr rt_game_free
                bcc !write+
                lda rt_game_side        // the other half
                eor #$20
                sta rt_game_side
                jsr rt_game_first_slot
                jsr rt_game_free
                bcc !write+
                jsr rt_game_first_slot
                lda #SAVE_BANK
                sta rt_game_byte
                ldy rt_game_side
                lda #$83                // erase it
                ldx #$df
                jsr rt_game_drive
                bcc !write+
        !failed:
                lda #128
                sta $90
                jmp rt_game_off
        !write: lda rt_t
                jsr $df86               // the bank
                jsr rt_game_sum_start
                lda #4
                jsr rt_game_to
                lda rt_game_number
                jsr rt_game_put
                lda rt_game_number + 1
                jsr rt_game_put
                jsr rt_game_first
        !loop:  php
                sei
                lda #$04                // the variable may be below the cartridge
                sta $de02
                lda #$36
                sta CPU_PORT
                lda (rt_a), y
                tax
                lda #$37
                sta CPU_PORT
                lda #$87
                sta $de02
                plp
                txa
                jsr rt_game_put
                ldy #0
                jsr rt_game_next_byte
                bcc !loop-
                lda rt_r + 1            // the checksum and the number come last, so half a save doesn't count
                pha
                lda rt_r
                pha
                lda #2
                jsr rt_game_to
                pla
                jsr rt_game_put
                pla
                jsr rt_game_put
                lda #0
                jsr rt_game_to
                lda #<SAVE_ID
                jsr rt_game_put
                lda #>SAVE_ID
                jsr rt_game_put
                jsr rt_game_check
                lda #0                  // ST is 0 when the save is there
                bcc !+
                lda #128
        !:      sta $90
                jmp rt_game_off

        // The place to write to: A bytes into the slot. The driver has the chip at $a000 at $e000.
        rt_game_to:
                ora rt_ptr
                sta rt_from
                lda rt_ptr + 1
                cmp #$a0
                bcc !+
                ora #$40
        !:      sta rt_from + 1
                rts
        rt_game_put:
                sta rt_game_byte
                jsr rt_game_sum
                ldy rt_from + 1
                lda #$80                // write a byte
                ldx #$df
                jsr rt_game_drive
                inc rt_from
                bne !+
                inc rt_from + 1
        !:      rts

        rt_game_first_slot:
                lda rt_game_side
                sta rt_ptr + 1
                lda #0
                sta rt_ptr
                lda #SAVE_BANK
                sta rt_t
                sta $de00
                rts
        rt_game_next_slot:
                clc
                lda rt_ptr
                adc #<SAVE_SLOT
                sta rt_ptr
                lda rt_ptr + 1
                adc #>SAVE_SLOT
                sta rt_ptr + 1
                and #$1f
                ora rt_ptr
                bne !+
                lda rt_game_side
                sta rt_ptr + 1
                inc rt_t
                lda rt_t
                sta $de00
        !:      rts
        // Finds a slot that is still empty, from this one on. Carry set: there is none in this half.
        rt_game_free:
                lda rt_t
                cmp #SAVE_BANK + 8
                bcs !+
                lda rt_ptr
                sta rt_a
                lda rt_ptr + 1
                sta rt_a + 1
                ldy #0
                ldx #<SAVE_SLOT
                lda #>(SAVE_SLOT - 1)
                sta rt_b
                inc rt_b
        !loop:  lda (rt_a), y
                cmp #$ff
                bne !next+
                iny
                bne !same+
                inc rt_a + 1
        !same:  dex
                bne !loop-
                dec rt_b
                bne !loop-
                clc
        !:      rts
        !next:  jsr rt_game_next_slot
                jmp rt_game_free

        // Calls the driver at A and X: for rt_game_byte, and what rt_from and Y say about its place. To talk to a chip, the driver
        // takes the C64's memory from $1000 on away, and the VIC-II sees the cartridge at $3000 of its 16 KB. So this waits until
        // the beam is between the last line of the screen and the first. When interrupts take all of that time in every
        // frame, it stops waiting after a few frames, for all of the save. The interrupt can't come between the look at the beam and the driver.
        rt_game_drive:
                sta !call+ + 1
                stx !call+ + 2
                sty !place+ + 1
                ldx #0
        !loop:  php
                sei
                lda rt_game_patience
                beq !go+
                lda VIC_RASTER
                cmp #$fb
                bcs !now+
                ldy rt_game_ready
                beq !later+
                cmp #$28
                bcc !now+
                lda VIC_CONTROL1        // line 256 or later
                bmi !now+
        !later: plp
                inx
                bne !loop-
                dec rt_game_patience
                jmp !loop-
        !now:   lda #8
                sta rt_game_patience
        !go:    lda rt_game_byte
                ldx rt_from
        !place: ldy #0
        !call:  jsr $ffff
                bcs !+
                plp
                clc
                rts
        !:      plp
                sec
                rts
        rt_game_byte: .byte 0
        rt_game_patience: .byte 0
        rt_game_ready: .byte 0

        // The driver runs here, from the start of a page.
        rt_game_driver_space:
                .fill 1023, 0
        .label rt_game_driver = (rt_game_driver_space + 255) & $ff00
        """;
}
