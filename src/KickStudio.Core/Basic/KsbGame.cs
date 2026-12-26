using System.Globalization;
using System.Text;

namespace KickStudio.Core.Basic;

/// <summary>
/// The parts of the game commands that run by themselves: a raster interrupt once a frame that shows the sprites, notes
/// collisions and plays the music. The features a program uses decide what is in it.
/// </summary>
internal sealed class KsbGame
{
    /// <summary>The KERNAL keeps the screen here, and SHOW and DRAW use it too.</summary>
    public const int Screen = 0x0400;

    public bool Sprites { get; set; }

    public bool Hits { get; set; }

    public bool Vsync { get; set; }

    public bool Random { get; set; }

    public bool Sound { get; set; }

    /// <summary>True when SHOW or DRAW is used, so the end of the program has to bring the normal screen back.</summary>
    public bool Display { get; set; }

    public bool Bitmaps { get; set; }

    public bool Flags { get; set; }

    /// <summary>True when the program draws a map that SCROLL can move.</summary>
    public bool Scroll { get; set; }

    /// <summary>True when such a map has more than one colour.</summary>
    public bool ScrollColors { get; set; }

    /// <summary>True when the program has parts.</summary>
    public bool Parts { get; set; }

    /// <summary>Whether the program needs the frame interrupt.</summary>
    public bool HasInterrupt => Sprites || Hits || Vsync || Sound || Scroll;

    /// <summary>What happens before the first line of the program, after the variables are cleared.</summary>
    public string Start()
    {
        var sb = new StringBuilder();
        if (Random)
        {
            sb.AppendLine("""
                        lda CIA1_TIMER_A_LO     // a different start for RANDOM each time
                        ora #1
                        sta rt_seed
                        lda VIC_RASTER
                        sta rt_seed + 1
                """);
        }

        if (HasInterrupt)
        {
            sb.AppendLine($"""
                        sei                     // a raster interrupt once a frame, instead of the KERNAL's timer
                        lda #$7f
                        sta CIA1_INTERRUPT
                        lda CIA1_INTERRUPT
                {(Sound ? "        jsr sound_init" : "")}
                        lda #<rt_interrupt
                        sta KERNAL_IRQ_VECTOR
                        lda #>rt_interrupt
                        sta KERNAL_IRQ_VECTOR + 1
                        lda #$fc                // below the text
                        sta VIC_RASTER
                        lda #$1b
                        sta VIC_CONTROL1
                        lda #1
                        sta VIC_IRQ_STATUS
                        sta VIC_IRQ_ENABLE
                        cli
                """);
        }

        return Clean(sb);
    }

    /// <summary>The way into the interrupt, which has to stay below BASIC's ROM: that can be there when it comes.</summary>
    public string Interrupt() => (HasInterrupt ? """
        rt_interrupt:
                lda CPU_PORT
                pha
                lda #$36
                sta CPU_PORT
                jsr rt_frame_interrupt
                pla
                sta CPU_PORT
                jmp KERNAL_IRQ
        """ : string.Empty) + (Scroll ? """

        rt_interrupt_exit:              // the way out for the ones between the rows
                pla
                pla
                pla
                sta CPU_PORT
                jmp KERNAL_IRQ_EXIT
        """ : string.Empty);

    /// <summary>What has to be turned off before the program goes back to READY.</summary>
    public string End()
    {
        var sb = new StringBuilder();
        if (HasInterrupt)
        {
            sb.AppendLine($"""
                        sei
                        lda #0
                        sta VIC_IRQ_ENABLE
                {(Sprites ? "        sta VIC_SPRITE_ENABLE" : "")}
                {(Sound ? "        sta SID_VOLUME" : "")}
                        lda #<KERNAL_IRQ
                        sta KERNAL_IRQ_VECTOR
                        lda #>KERNAL_IRQ
                        sta KERNAL_IRQ_VECTOR + 1
                """);
        }

        if (HasInterrupt || Display)
        {
            sb.AppendLine("        jsr KERNAL_IOINIT");
        }

        if (Display)
        {
            sb.AppendLine("        jsr KERNAL_CINT         // the normal screen");
        }

        return Clean(sb);
    }

    /// <summary>The interrupt and the routines of the game commands in use.</summary>
    public string Routines()
    {
        var sb = new StringBuilder();
        if (HasInterrupt)
        {
            sb.AppendLine($"""

                // Runs once a frame, below the text.
                rt_frame_interrupt:
                        asl VIC_IRQ_STATUS
                {(Scroll ? "        lda rt_split\n        beq !+\n        jmp rt_scroll_split\n!:" : "")}
                        inc rt_frame
                """);
            if (Hits)
            {
                // With VSYNC in the program, nothing is missed between two of them.
                foreach (var (register, name) in new[] { ("VIC_SPRITE_COLLISION", "rt_hit"), ("VIC_SPRITE_BG_COLLISION", "rt_hit_background") })
                {
                    sb.AppendLine(Vsync ? $"        lda {register}\n        ora {name} + 1\n        sta {name} + 1" : $"        lda {register}\n        sta {name}");
                }
            }

            if (Scroll)
            {
                sb.AppendLine("        jsr rt_scroll_frame");
            }

            if (Sprites)
            {
                sb.AppendLine($"""
                            ldx #7
                            ldy #14
                    !:      lda rt_sprite_x, x
                            sta VIC_SPRITE0_X, y
                            lda rt_sprite_y, x
                            sta VIC_SPRITE0_Y, y
                            lda rt_sprite_pointer, x
                            sta {KsbGenerator.Hex(Screen + 0x3f8)}, x
                    {(Scroll ? $"        sta {KsbGenerator.Hex(KsbScroll.SecondScreen + 0x3f8)}, x" : "")}
                            lda rt_sprite_color, x
                            sta VIC_SPRITE0_COLOR, x
                            dey
                            dey
                            dex
                            bpl !-
                            lda rt_sprite_high
                            sta VIC_SPRITES_X_MSB
                            lda rt_sprite_multicolor
                            sta VIC_SPRITE_MULTICOLOR
                            lda rt_sprite_on
                    {(Bitmaps ? "        ldx rt_bitmap           // no sprites over a bitmap\n        beq !+\n        lda #0\n!:" : "")}
                            sta VIC_SPRITE_ENABLE
                    """);
            }

            sb.AppendLine($"{(Sound ? "        jsr sound_play" : "")}\n        rts");
        }

        if (Scroll)
        {
            sb.AppendLine(KsbScroll.Interrupt);
            sb.AppendLine(KsbScroll.Shared);
            if (Parts)
            {
                sb.AppendLine(KsbScroll.Freeze);
            }
        }

        if (Vsync)
        {
            sb.AppendLine($"""

                // Waits for the next frame.
                rt_vsync:
                {(Random ? "        jsr rt_shuffle" : "")}
                        lda rt_frame
                !:      cmp rt_frame
                        beq !-
                """);
            if (Hits)
            {
                sb.AppendLine("""
                            sei
                            lda rt_hit + 1
                            sta rt_hit
                            lda rt_hit_background + 1
                            sta rt_hit_background
                            lda #0
                            sta rt_hit + 1
                            sta rt_hit_background + 1
                            cli
                    """);
            }

            sb.AppendLine("        rts");
        }

        if (Sprites)
        {
            sb.AppendLine("""

                // Sets sprite X: x in rt_a, y and pointer in rt_b, colour in rt_r with bit 7 for multicolour. The interrupt shows it.
                rt_sprite:
                        lsr rt_a + 1
                        lda rt_sprite_high
                        ora rt_bits, x
                        bcs !+
                        eor rt_bits, x
                !:      sta rt_a + 1
                        lda rt_r
                        asl
                        lda rt_sprite_multicolor
                        ora rt_bits, x
                        bcs !+
                        eor rt_bits, x
                !:      tay
                        lda rt_sprite_on
                        ora rt_bits, x
                        sei                     // all of it changes at once
                        sty rt_sprite_multicolor
                        sta rt_sprite_on
                        lda rt_a + 1
                        sta rt_sprite_high
                        lda rt_a
                        sta rt_sprite_x, x
                        lda rt_b
                        sta rt_sprite_y, x
                        lda rt_b + 1
                        sta rt_sprite_pointer, x
                        lda rt_r
                        sta rt_sprite_color, x
                        cli
                        rts
                """);
        }

        if (Sprites || Hits)
        {
            sb.AppendLine("rt_bits: .byte 1, 2, 4, 8, 16, 32, 64, 128");
        }

        if (Random)
        {
            sb.AppendLine("""

                // A random number from 0 to one below the number in A and X. The result is in A and X.
                rt_random:
                        sta rt_b
                        stx rt_b + 1
                        jsr rt_shuffle
                        sta rt_a + 1
                        lda rt_seed
                        sta rt_a
                        lda #0
                        sta rt_r
                        sta rt_r + 1
                        ldx #16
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
                !:      ror rt_r + 1
                        ror rt_r
                        dex
                        bne !loop-
                        lda rt_r
                        ldx rt_r + 1
                        rts

                // Works out the next random 16 bits. Every number but zero comes up before they repeat.
                rt_shuffle:
                        lda rt_seed + 1
                        lsr
                        lda rt_seed
                        ror
                        eor rt_seed + 1
                        sta rt_seed + 1
                        ror
                        eor rt_seed
                        sta rt_seed
                        eor rt_seed + 1
                        sta rt_seed + 1
                        rts
                """);
        }

        if (Sound)
        {
            sb.AppendLine("""

                // Start a tune or an effect without the interrupt coming in between.
                rt_music:
                        sei
                        jsr music_start
                        cli
                        rts
                rt_music_off:
                        sei
                        jsr music_stop
                        cli
                        rts
                rt_sound:
                        sei
                        jsr sfx_play
                        cli
                        rts
                """);
        }

        if (Flags)
        {
            var rows = Enumerable.Range(0, 25).Select(r => Screen + (40 * r)).ToList();
            sb.AppendLine(CultureInfo.InvariantCulture, $"""

                // The flags of the tile on screen at column A, row Y, or 0 when nothing is drawn there.
                rt_flags:
                {(Scroll ? FlagsOfScroll : "")}
                        cpy #25
                        bcs !none+
                        adc rt_rows_low, y
                        sta rt_ptr
                        lda rt_rows_high, y
                        adc #0
                        sta rt_ptr + 1
                        lda rt_flag_table + 1
                        beq !none+
                        sta rt_a + 1
                        lda rt_flag_table
                        sta rt_a
                        ldy #0
                        lda (rt_ptr), y
                        tay
                        lda (rt_a), y
                        rts
                !none:  lda #0
                        rts
                rt_rows_low: .byte {string.Join(", ", rows.Select(r => r & 0xff))}
                rt_rows_high: .byte {string.Join(", ", rows.Select(r => r >> 8))}
                """);
        }

        return Clean(sb);
    }

    // A map that scrolls has the flags of its own tiles, wherever they are. Places are two bytes then.
    private const string FlagsOfScroll = """
                lda rt_scroll_map
                beq !+
        rt_scroll_flags:
                jmp $ffff               // DRAW fills in the map's own routine
        !:      lda rt_a + 1
                ora rt_b + 1
                bne !none+
                lda rt_a
                ldy rt_b
        """;

    /// <summary>The variables these parts need.</summary>
    public string Variables()
    {
        var sb = new StringBuilder();
        void Add(bool wanted, string name, int size)
        {
            if (wanted)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"{name}: .fill {size}, 0");
            }
        }

        Add(HasInterrupt, "rt_frame", 1);
        Add(Parts, "rt_part", 1);
        Add(Parts, "rt_part_file", 1);
        Add(Parts, "rt_part_last", 1);
        Add(Hits, "rt_hit", 2);
        Add(Hits, "rt_hit_background", 2);
        Add(Random, "rt_seed", 2);
        Add(Flags, "rt_flag_table", 2);
        Add(Bitmaps, "rt_bitmap", 1);
        foreach (var (name, size) in KsbScroll.Variables)
        {
            Add(Scroll, name, size);
        }

        Add(ScrollColors, "rt_scroll_shadow", 1000);
        foreach (var name in new[] { "x", "y", "pointer", "color" })
        {
            Add(Sprites, "rt_sprite_" + name, 8);
        }

        Add(Sprites, "rt_sprite_high", 1);
        Add(Sprites, "rt_sprite_multicolor", 1);
        Add(Sprites, "rt_sprite_on", 1);
        return Clean(sb);
    }

    /// <summary>Takes out the empty lines of parts that were left out, and puts one before each routine.</summary>
    private static string Clean(StringBuilder sb) =>
        string.Join('\n', sb.ToString().ReplaceLineEndings("\n").Split('\n').Where(l => l.Length > 0).Select(l => l.StartsWith("//", StringComparison.Ordinal) ? "\n" + l : l)).Trim('\n');
}
