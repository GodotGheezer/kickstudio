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

    /// <summary>How many sprites the program has: 8, or more from DIM SPRITE.</summary>
    public int SpriteCount { get; set; } = KsbSprites.Hardware;

    /// <summary>True when the sprites have to share the 8 of the C64.</summary>
    public bool IsShared => SpriteCount > KsbSprites.Hardware;

    /// <summary>Whether HIT works with boxes, which every sprite then has.</summary>
    public bool Boxes { get; set; }

    /// <summary>True when the program uses SPRITE COLORS, so SPRITE has to look if it may set them.</summary>
    public bool SharedColors { get; set; }

    /// <summary>True when the program gives sprites colors of their own.</summary>
    public bool OwnColors { get; set; }

    /// <summary>True when the program changes the size of sprites.</summary>
    public bool Sizes { get; set; }

    /// <summary>True when sprites can be behind the picture.</summary>
    public bool Behind { get; set; }

    /// <summary>True when rt_sprite_look is in use: bit 0 for double width, bit 1 for double height, bit 2 for behind the picture.</summary>
    public bool Looks => Sizes || Behind;

    /// <summary>The registers for the bits of rt_sprite_look that are in use, with the variable that has the bits of all sprites.</summary>
    public IEnumerable<(string Name, string Register, int Bit)> LookRegisters()
    {
        if (Sizes)
        {
            yield return ("wide", "VIC_SPRITE_EXPAND_X", 1);
            yield return ("tall", "VIC_SPRITE_EXPAND_Y", 2);
        }

        if (Behind)
        {
            yield return ("behind", "VIC_SPRITE_PRIORITY", 4);
        }
    }

    /// <summary>True when the program uses a mouse.</summary>
    public bool Mouse { get; set; }

    /// <summary>True when the mouse can be in port 2, which the KERNAL doesn't leave connected to the SID.</summary>
    public bool MouseInPort2 { get; set; }

    /// <summary>As many zones as there can be.</summary>
    public const int MostZones = 64;

    /// <summary>The highest number of a zone, or 0 when the program has none.</summary>
    public int Zones { get; set; }

    /// <summary>True when the program asks which zone a place is in.</summary>
    public bool FindsZones { get; set; }

    /// <summary>True when the program uses PRESSED, so the interrupt watches the joysticks.</summary>
    public bool Presses { get; set; }

    public bool Pauses { get; set; }

    /// <summary>The boxes of the pictures: left, top, width and height. The first stands for no box.</summary>
    public List<(int Left, int Top, int Width, int Height)> BoxList { get; } = [(0, 0, 0, 0)];

    /// <summary>True when the VIC-II's own collisions are used.</summary>
    public bool Hits { get; set; }

    /// <summary>Whether HIT(n) works with boxes.</summary>
    public bool HitsAny { get; set; }

    public bool Vsync { get; set; }

    public bool Random { get; set; }

    public bool Sound { get; set; }

    /// <summary>True when SHOW or DRAW is used, so the end of the program has to bring the normal screen back.</summary>
    public bool Display { get; set; }

    public bool Bitmaps { get; set; }

    /// <summary>Where the 16 KB that the VIC-II sees begin, for each bitmap the program shows.</summary>
    public HashSet<int> Banks { get; } = [];

    /// <summary>True when SHOW has a number of rows, with text below the picture.</summary>
    public bool TextBelow { get; set; }

    /// <summary>True when the program uses PATCH.</summary>
    public bool Patches { get; set; }

    /// <summary>True when a bitmap with sprites isn't in the same 16 KB as the sprite sheets.</summary>
    public bool Views => ShowsSprites && Banks.Any(b => b != 0);

    /// <summary>True when the program has a SPRITE that shows a picture, which has to be known before the code is made.</summary>
    public bool ShowsSprites { get; set; }

    /// <summary>True when sprites come from the cartridge while the program runs.</summary>
    public bool Streams { get; set; }

    /// <summary>True when the pictures of sprites are copied to where the VIC-II sees them.</summary>
    public bool Images => Views || Streams;

    /// <summary>True when SPRITE shows objects of several sprites.</summary>
    public bool Objects { get; set; }

    /// <summary>The slots that the pictures go to.</summary>
    public KsbImages Slots => field ??= new KsbImages(this);

    private KsbPictures Pictures => field ??= new KsbPictures(this);

    public bool Flags { get; set; }

    /// <summary>True when a sound effect is held with SOUND ... ON.</summary>
    public bool HeldSounds { get; set; }

    /// <summary>True when the program uses TILE.</summary>
    public bool Tiles { get; set; }

    /// <summary>True when the program draws a map that doesn't scroll.</summary>
    public bool FixedMaps { get; set; }

    /// <summary>The size of the biggest tile, in characters.</summary>
    public int TileCells { get; set; } = 1;

    /// <summary>True when the program draws a map that SCROLL can move.</summary>
    public bool Scroll { get; set; }

    /// <summary>True when such a map has more than one color.</summary>
    public bool ScrollColors { get; set; }

    /// <summary>True when the program has parts.</summary>
    public bool Parts { get; set; }

    /// <summary>True when a part has more than sprites, charsets and bitmaps, so that there is memory that the parts share for it.</summary>
    public bool PartData { get; set; }

    /// <summary>True when an interrupt can come while an EasyFlash is in the way of the program's memory.</summary>
    public bool InterruptsCartridge { get; set; }

    /// <summary>True when the program saves games on a disk. Sprites are hidden meanwhile, as they take the time that the KERNAL needs.</summary>
    public bool UsesDisk { get; set; }

    /// <summary>True when the interrupt has to look at rt_sprites_hidden.</summary>
    public bool HidesSprites => Sprites && UsesDisk;

    /// <summary>Whether the program needs the frame interrupt.</summary>
    public bool HasInterrupt => Sprites || Hits || Vsync || Sound || Scroll || Mouse || Presses || Rasters.Any;

    /// <summary>The subroutines of ON RASTER.</summary>
    public KsbRasters Rasters { get; } = new();

    /// <summary>True when interrupts at different lines of the picture take turns, so one place has to know which is next.</summary>
    public bool HasLines => IsShared || Rasters.Any;

    /// <summary>True when the interrupt at the end of a frame lets others in, so the next one can come before it is done.</summary>
    private bool CanNest => HasLines || Scroll;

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

        if (IsShared)
        {
            sb.AppendLine(new KsbSprites(this).Start());
        }

        if (Mouse)
        {
            sb.AppendLine(KsbMouseCode.Start);
        }

        if (Bitmaps)
        {
            sb.AppendLine(Pictures.Start());
        }

        if (Images)
        {
            sb.AppendLine(Slots.Start());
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
    public string Interrupt()
    {
        var sb = new StringBuilder();
        if (HasInterrupt)
        {
            if (InterruptsCartridge)
            {
                // Not with the other variables. In a long program those can be at $8000 and up, and while the cartridge is there, this
                // would be read from the cartridge.
                sb.AppendLine("rt_cartridge: .byte 0");
            }

            sb.AppendLine($"""
                rt_interrupt:
                {(InterruptsCartridge ? "        lda rt_cartridge\n        pha" : "")}
                        lda CPU_PORT
                        pha
                        lda #$36
                        sta CPU_PORT
                {(InterruptsCartridge ? CartridgeOff : "")}
                        jsr rt_frame_interrupt
                {(Banks.Contains(0xc000) ? KernalWithChips : "")}
                {(InterruptsCartridge ? CartridgeBack : "        pla\n        sta CPU_PORT")}
                {(MouseInPort2 ? KsbMouseCode.SelectPort2 : "")}
                        jmp KERNAL_IRQ
                """);
        }

        if (Scroll || HasLines)
        {
            sb.AppendLine($"""
                rt_interrupt_exit:              // the way out for the ones between the rows
                        pla
                        pla
                {(InterruptsCartridge ? CartridgeBack : "        pla\n        sta CPU_PORT")}
                        jmp KERNAL_IRQ_EXIT
                """);
        }

        return Clean(sb);
    }

    // Below the I/O chips is memory for a bitmap at $e000, and they are off while something is copied there. The KERNAL's interrupt
    // would write to that memory when it reads the keyboard, so then it runs with the chips on, and returns to
    // rt_interrupt_back as if that had been interrupted. CPU_PORT only goes back to what it was after that.
    private string KernalWithChips => $"""
                tsx
                lda $0101, x            // CPU_PORT
                and #4
                bne !on+
        {(MouseInPort2 ? "        lda #$7f                // the KERNAL looks for the STOP key in this column\n        sta CIA1_PORT_A" : "")}
                lda #>rt_interrupt_back
                pha
                lda #<rt_interrupt_back
                pha
                php
                pha                     // for A, X and Y
                pha
                pha
                jmp KERNAL_IRQ
        rt_interrupt_back:
        {(MouseInPort2 ? "        lda rt_mouse_port\n        cmp #2\n        bne !+\n        lda #$bf\n        sta CIA1_PORT_A\n!:" : "")}
        {(InterruptsCartridge ? CartridgeBack : "        pla\n        sta CPU_PORT")}
                jmp KERNAL_IRQ_EXIT
        !on:
        """;

    // An interrupt can come while a part loads from an EasyFlash, and another one while that runs. Each puts back what it found.
    // While it changes the cartridge, its registers have to be there, which isn't so for all that CPU_PORT can be.
    private const string CartridgeOff = """
                lda #0
                sta rt_cartridge
                lda #$04
                sta $de02
        """;

    private const string CartridgeBack = """
                pla
                tax
                pla
                sta rt_cartridge
                beq !+
                sta $de02
        !:      stx CPU_PORT
        """;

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
                {string.Concat(LookRegisters().Select(l => $"        sta {l.Register}\n"))}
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

    // The disk drive can hold up an interrupt near the end of the picture for so long that the line of the next one, which begins
    // a frame, is over too. Without the check, that one would only come a frame later, and the music would miss a beat.
    private const string NextLine = """
                lda rt_between
                beq !frame+
                lda VIC_CONTROL1
                bmi !+
                lda VIC_RASTER
                cmp rt_line             // before the line that this was for: the next picture has begun
                bcc !late+
        !:      jsr rt_next_line
                lda rt_between
                bne !exit+
                lda VIC_CONTROL1
                bmi !late+
                lda VIC_RASTER
                cmp #$fd
                bcs !late+
                cmp #$08
                bcc !late+
        !exit:  jmp rt_interrupt_exit
        !late:  asl VIC_IRQ_STATUS
        !frame:
        """;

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
                {(HasLines ? NextLine : Scroll ? "        lda rt_split\n        beq !+\n        jmp rt_scroll_split\n!:" : "")}
                        inc rt_frame
                {(Rasters.Any ? KsbRasters.NewFrame(Rasters.Count) : "")}
                {(TextBelow ? KsbPictures.NewFrame : "")}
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

            else if (HasLines)
            {
                sb.AppendLine($"        jsr {(IsShared ? "rt_sprites_first" : "rt_next_line")}\n        cli                     // what follows can be interrupted again");
            }

            if (Sprites && !IsShared)
            {
                sb.AppendLine($"""
                    {(Objects ? "        lda rt_sprites_hold     // not while an object moves\n        beq !+\n        jmp !held+\n!:" : "")}
                            ldx #7
                            ldy #14
                    !:      lda rt_sprite_x, x
                            sta VIC_SPRITE0_X, y
                            lda rt_sprite_y, x
                            sta VIC_SPRITE0_Y, y
                            lda rt_sprite_pointer, x
                            sta {KsbGenerator.Hex(Screen + 0x3f8)}, x
                    {(Scroll ? $"        sta {KsbGenerator.Hex(KsbScroll.SecondScreen + 0x3f8)}, x" : "")}
                    {(Views ? string.Join('\n', Slots.LowPointers.Select(p => $"        sta {KsbGenerator.Hex(p)}, x").Prepend("        lda rt_sprite_view, x")) : "")}
                    {(Images ? "        lda rt_sprite_slot, x\n        sta rt_slot_shown, x" : "")}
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
                    {string.Concat(LookRegisters().Select(l => $"        lda rt_sprites_{l.Name}\n        sta {l.Register}\n"))}
                    {(!Slots.HasHigh ? "" : $"""
                                lda rt_view
                                cmp #$c0
                                bne !+
                                lda #$32                // writes go below the VIC-II, where these pointers are
                                sta CPU_PORT
                                ldx #7
                        !loop:  lda rt_sprite_view, x
                                sta {KsbGenerator.Hex(KsbImages.HighPointers)}, x
                                dex
                                bpl !loop-
                                lda #$36
                                sta CPU_PORT
                        !:
                        """)}
                            lda rt_sprite_on
                    {(HidesSprites ? "        ldx rt_sprites_hidden\n        beq !+\n        lda #0\n!:" : "")}
                            sta VIC_SPRITE_ENABLE
                    !held:
                    """);
            }

            if (Mouse)
            {
                sb.AppendLine("        jsr rt_mouse_follow");
            }

            if (Presses)
            {
                sb.AppendLine("        jsr rt_press_follow");
            }

            sb.AppendLine(!Sound ? "        rts" : !CanNest ? "        jsr sound_play\n        rts" : """
                        lda rt_playing          // this interrupt can come late, such as while the disk drive works, and
                        bne !+                  // then the next one comes before the player is done with this frame
                        inc rt_playing
                        jsr sound_play
                        dec rt_playing
                !:      rts
                """);
        }

        if (Scroll)
        {
            sb.AppendLine(KsbScroll.Interrupt(HasLines, IsShared));
            sb.AppendLine(KsbScroll.Shared(HasLines));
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
                {(IsShared ? "        jsr rt_sprites_sort" : "")}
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

            if (Presses)
            {
                sb.AppendLine(KsbInputCode.PressedAtVsync);
            }

            sb.AppendLine("        rts");
        }

        if (Pauses)
        {
            sb.AppendLine(KsbInputCode.Pause);
        }

        if (Presses)
        {
            sb.AppendLine(KsbInputCode.Pressed);
        }

        if (Zones > 0)
        {
            sb.AppendLine(KsbInputCode.ZoneRoutines(Zones, FindsZones));
        }

        if (Mouse)
        {
            sb.AppendLine(KsbMouseCode.Routines);
        }

        if (Bitmaps)
        {
            sb.AppendLine(Pictures.Routines());
        }

        if (Images)
        {
            sb.AppendLine(Slots.Routines());
        }

        if (Objects)
        {
            sb.AppendLine(KsbObjects.Routines(this));
        }

        var sprites = new KsbSprites(this);
        if (IsShared || Boxes)
        {
            sb.AppendLine(sprites.Set());
        }

        sb.AppendLine(sprites.Looks());

        if (IsShared)
        {
            sb.AppendLine(sprites.Share());
        }

        if (HasLines)
        {
            sb.AppendLine(new KsbLines(this).Code());
        }

        if (Rasters.Any)
        {
            sb.AppendLine(Rasters.Routines(this));
        }

        if (Boxes)
        {
            sb.AppendLine(sprites.Hit(BoxList, HitsAny));
        }

        if (Sprites && !IsShared)
        {
            sb.AppendLine($"""

                // Sets sprite X: x in rt_a, y and pointer in rt_b, color in rt_r with bit 7 for multicolor. The interrupt shows it.
                rt_sprite:
                {(Images ? "        jsr rt_image_find" : "")}
                rt_sprite_set:
                {(Boxes ? "        lda rt_box\n        sta rt_sprite_box, x\n        lda rt_a + 1\n        and #1\n        sta rt_sprite_x_high, x" : "")}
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
                {(Images ? Slots.Store() : "        lda rt_b + 1\n        sta rt_sprite_pointer, x")}
                        lda rt_r
                {KsbSprites.StoreColor(this)}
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

        if (HeldSounds)
        {
            sb.AppendLine("""
                rt_sound_on:
                        sei
                        jsr sfx_hold
                        cli
                        rts
                rt_sound_off:
                        sei
                        jsr sfx_release
                        cli
                        rts
                """);
        }

        if (Tiles)
        {
            sb.AppendLine(KsbTiles.Shared(FixedMaps, Scroll, ScrollColors));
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
        Add(Sound && CanNest, "rt_playing", 1);
        Add(HidesSprites, "rt_sprites_hidden", 1);
        Add(Parts, "rt_part", 1);
        Add(Parts, "rt_part_file", 1);
        Add(Parts, "rt_part_last", 1);
        Add(Hits, "rt_hit", 2);
        Add(Hits, "rt_hit_background", 2);
        Add(Random, "rt_seed", 2);
        foreach (var (name, size) in KsbMouseCode.Variables)
        {
            Add(Mouse, name, size);
        }

        foreach (var (name, size) in KsbInputCode.PressedVariables)
        {
            Add(Presses, name, size);
        }

        Add(Pauses, "rt_pause_left", 2);
        foreach (var (name, size) in KsbInputCode.ZoneVariables(Zones))
        {
            Add(Zones > 0, name, size);
        }

        Add(Flags, "rt_flag_table", 2);
        foreach (var (name, size) in Bitmaps ? Pictures.Variables() : [])
        {
            Add(true, name, size);
        }

        foreach (var (name, size) in Slots.Variables())
        {
            Add(true, name, size);
        }

        foreach (var (name, size) in KsbScroll.Variables)
        {
            Add(Scroll, name, size);
        }

        Add(ScrollColors, "rt_scroll_shadow", 1000);
        foreach (var (name, size) in KsbTiles.Variables(TileCells))
        {
            Add(Tiles, name, size);
        }

        Add(HasLines, "rt_between", 1);     // 1 when the next interrupt comes before the end of the picture
        Add(HasLines, "rt_line", 1);
        Add(HasLines && Scroll, "rt_split_line", 1);
        foreach (var (name, size) in Rasters.Variables())
        {
            Add(Rasters.Any, name, size);
        }

        foreach (var (name, size) in new KsbSprites(this).Variables())
        {
            Add(Sprites, name, size);
        }

        return Clean(sb);
    }

    /// <summary>Takes out the empty lines of parts that were left out, and puts one before each routine.</summary>
    private static string Clean(StringBuilder sb) =>
        string.Join('\n', sb.ToString().ReplaceLineEndings("\n").Split('\n').Where(l => l.Length > 0).Select(l => l.StartsWith("//", StringComparison.Ordinal) ? "\n" + l : l)).Trim('\n');
}
