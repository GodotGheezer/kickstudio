using System.Globalization;
using System.Text;

namespace KickStudio.Core.Basic;

/// <summary>
/// Sprites over a bitmap, and sprites that stay in the cartridge. The VIC-II sees 16 KB at a time. The sprite sheets are in the
/// 16 KB that the text screen uses, and most bitmaps are in others. So these have slots, and SPRITE copies a picture to a slot
/// when it isn't in one yet.
/// </summary>
/// <param name="game">The game commands in use.</param>
internal sealed class KsbImages(KsbGame game)
{
    /// <summary>The colors of a bitmap at $e000 are at $d000, and what is behind them has room for 48 sprites.</summary>
    private const int HighSlots = 48, HighFirst = 0x1400 / 64;

    /// <summary>Numbers from here on are pictures in the cartridge. Those below are sprite pointers on the text screen.</summary>
    public const int FirstStreamed = 256;

    /// <summary>The slots for the 16 KB at $4000 and at $8000: how many, and the pointer of the first.</summary>
    private (int Count, int First) LowSlots => game.IsShared ? (32, 0x800 / 64) : (16, 0);

    /// <summary>The slots on the text screen for pictures from the cartridge. One more sprite is empty, for what is below a bitmap.</summary>
    public int TextSlots { get; set; }

    /// <summary>The memory that the text screen's slots need.</summary>
    public int TextMemory => game.Streams ? (TextSlots + 1) * 64 : 0;

    /// <summary>The memory the slots for bitmaps at $6000 and $a000 take, with the screen beside them and its sprite pointers.</summary>
    public IEnumerable<(int Start, int End)> Reserved => !game.Views ? [] :
        new[] { 0x4000, 0x8000 }.Where(game.Banks.Contains).Select(b => game.IsShared ? (b + 0x400, b + 0xfff) : (b, b + 0x7ff));

    /// <summary>The bits of a bank's number, for messages and code: the screens whose sprite pointers the interrupt sets.</summary>
    public IEnumerable<int> LowPointers => !game.Views ? [] : new[] { 0x4000, 0x8000 }.Where(game.Banks.Contains).Select(b => b + 0x7f8);

    public bool HasHigh => game.Views && game.Banks.Contains(0xc000);

    public const int HighPointers = 0xd3f8;

    /// <summary>What the start of the program does.</summary>
    public string Start() => $"""
                jsr rt_images_forget
        {(game.Streams ? $"""
                    lda #{Number(TextSlots)}
                    sta rt_slots
                    lda #(rt_stream_slots & $3fff) / 64
                    sta rt_slot_first
                    ldx #63                 // behind the slots is an empty picture
                    lda #0
            !:      sta rt_stream_slots + {Number(TextSlots * 64)}, x
                    dex
                    bpl !-
                    jsr rt_stream_find
            """ : "")}
        """;

    /// <summary>Stores what rt_image found for sprite X.</summary>
    public string Store() => $"""
                lda rt_image_text
                sta rt_sprite_pointer, x
        {(game.Views ? "        lda rt_image_view\n        sta rt_sprite_view, x" : "")}
                lda rt_image_slot
                sta rt_sprite_slot, x
                lda rt_image
                sta rt_sprite_image, x
                lda rt_image + 1
                sta rt_sprite_image + {Number(game.SpriteCount)}, x
        """;

    /// <summary>The routines that can be anywhere in memory.</summary>
    public string Routines()
    {
        var all = Number(game.SpriteCount);
        var most = MostSlots;
        var sb = new StringBuilder();
        sb.AppendLine($"""

            // Nothing is in a slot any more.
            rt_images_forget:
                    lda #$ff
                    ldx #{all} - 1
            !:      sta rt_sprite_image + {all}, x
                    sta rt_sprite_slot, x
                    dex
                    bpl !-
            rt_slots_forget:
                    lda #$ff
                    ldx #{Number(most)} - 1
            !:      sta rt_slot_image + {Number(most)}, x
                    dex
                    bpl !-
                    rts

            // Finds the picture with the number in rt_image for sprite X, and copies it to where the VIC-II sees it if it isn't there.
            // Below 256 the number is a sprite pointer on the text screen. X stays as it is.
            rt_image_find:
                    stx rt_image_for
                    lda rt_image
                    sta rt_image_text
            {(game.Streams ? $"""
                        lda rt_image + 1
                        beq !+
                        lda #(rt_stream_slots & $3fff) / 64 + {Number(TextSlots)}
                        sta rt_image_text
                        bne !look+
                """ : "")}
            !:
            {(game.Views ? "        lda rt_view\n        bne !look+" : "")}
                    lda #$ff                // its sheet is where the text screen's sprites are
                    sta rt_image_slot
                    rts
            !look:  lda rt_image            // the same as the last time?
                    cmp rt_sprite_image, x
                    bne !search+
                    lda rt_image + 1
                    cmp rt_sprite_image + {all}, x
                    bne !search+
                    ldy rt_sprite_slot, x
                    jmp !found+
            !search:
                    ldx rt_image            // where the last picture with this low byte went
                    ldy rt_slot_of, x
                    txa
                    cmp rt_slot_image, y
                    bne !new+
                    lda rt_slot_image + {Number(most)}, y
                    cmp rt_image + 1
                    beq !found+
            !new:
                    lda rt_slots            // the slots take turns, but not one that a sprite is using
                    sta rt_t + 1
            !pick:  ldy rt_slot_next
                    iny
                    cpy rt_slots
                    bcc !+
                    ldy #0
            !:      sty rt_slot_next
                    tya
                    dec rt_t + 1
                    beq !take+
                    ldx #{all} - 1
            !:      cmp rt_sprite_slot, x
                    beq !pick-
            {(game.IsShared ? "" : "        cmp rt_slot_shown, x\n        beq !pick-")}
                    dex
                    bpl !-
            {(game.Objects ? """
                        ldx rt_object_found       // nor one for another part of the same object
                        beq !take+
                !:      cmp rt_object_slot - 1, x
                        beq !pick-
                        dex
                        bne !-
                """ : "")}
            !take:  lda rt_image
                    sta rt_slot_image, y
                    lda rt_image + 1
                    sta rt_slot_image + {Number(most)}, y
                    ldx rt_image
                    tya
                    sta rt_slot_of, x
                    jsr rt_image_copy
                    ldy rt_image_slot
            !found: sty rt_image_slot
                    tya
                    clc
                    adc rt_slot_first
            {(game.Views ? """
                        ldx rt_view
                        beq !+
                        sta rt_image_view
                        bne !done+
                !:
                """ : "")}
                    sta rt_image_text
            !done:  ldx rt_image_for
                    rts

            // Copies the picture to slot Y.
            rt_image_copy:
                    sty rt_image_slot
                    tya
                    clc
                    adc rt_slot_first
                    jsr rt_image_address
            {(game.Views ? "        ora rt_view" : "")}
                    sta rt_from + 1
                    sty rt_from
            {(game.Streams ? "        lda rt_image + 1\n        beq !+\n        jmp rt_stream_get\n!:" : "")}
            {(game.Views ? $"""
                        lda rt_image
                        jsr rt_image_address
                        sta rt_ptr + 1
                        sty rt_ptr
                {(HasHigh ? "        lda #$32                // writes go below the VIC-II and the SID\n        sta CPU_PORT" : "")}
                {Move}
                {(HasHigh ? "        lda #$36\n        sta CPU_PORT" : "")}
                """ : "")}
                    rts

            // Where the picture of pointer A is in its 16 KB: the low byte in Y, and the high byte in A.
            rt_image_address:
                    sta rt_t
                    ror
                    ror
                    ror
                    and #$c0
                    tay
                    lda rt_t
                    lsr
                    lsr
                    rts
            """);
        if (game.Views)
        {
            var (count, first) = LowSlots;
            sb.AppendLine($"""

                // The VIC-II sees the 16 KB at page A from now on, so all sprites need their pictures there.
                rt_view_set:
                        cmp rt_view
                        beq !out+
                        sta rt_view
                        asl
                        rol
                        rol
                        and #3
                        tax
                        lda rt_view_slots, x
                        sta rt_slots
                        lda rt_view_first, x
                        sta rt_slot_first
                {(game.IsShared ? """
                            sei                     // none until the next VSYNC
                            lda rt_sprites_shown
                            sta rt_sprites_end
                            sta rt_sprites_next
                            lda #0
                            sta rt_sprites_ready
                            sta VIC_SPRITE_ENABLE
                            cli
                    """ : "")}
                        jsr rt_slots_forget
                        ldx #{all} - 1
                !next:  lda rt_sprite_image + {all}, x
                        cmp #$ff
                        beq !skip+
                        sta rt_image + 1
                        lda rt_sprite_image, x
                        sta rt_image
                        lda #$ff
                        sta rt_sprite_image + {all}, x
                        sta rt_sprite_slot, x
                        jsr rt_image_find
                {Store()}
                !skip:  dex
                        bpl !next-
                !out:   rts
                rt_view_slots: .byte {Number(TextSlots)}, {Number(count)}, {Number(count)}, {Number(HighSlots)}
                rt_view_first: .byte {(game.Streams ? "(rt_stream_slots & $3fff) / 64" : "0")}, {Number(first)}, {Number(first)}, {Number(HighFirst)}
                """);
        }

        return sb.ToString();
    }

    /// <summary>The routines that read the cartridge. It shows up at $8000, so they have to be below that.</summary>
    /// <param name="easyFlash">True for an EasyFlash, false for a Magic Desk cartridge.</param>
    /// <param name="entry">Where the list of files in the first bank has the one with the pictures.</param>
    public string FromCartridge(bool easyFlash, int entry)
    {
        var on = "        lda #$37                // the cartridge is at $8000\n        sta CPU_PORT"
            + (easyFlash ? "\n        lda #$87\n        sta rt_cartridge\n        sta $de02" : "");
        var off = (easyFlash ? "        lda #0\n        sta rt_cartridge\n        lda #$04                // the cartridge is off\n        sta $de02" : "        lda #$80                // the cartridge is off\n        sta $de00")
            + "\n        lda #$36\n        sta CPU_PORT";
        return $"""
            // Finds out where the pictures are in the cartridge.
            rt_stream_find:
            {on}
                    lda #0
                    sta $de00
                    lda {KsbGenerator.Hex(entry)}
                    sta rt_t
                    lda {KsbGenerator.Hex(entry + 1)}
                    and #$7f
                    sta rt_t + 1
            {off}
                    lda rt_t
                    sta rt_stream_bank
                    lda rt_t + 1
                    sta rt_stream_page
                    rts

            // Copies the picture with the number in rt_image from the cartridge to rt_from.
            rt_stream_get:
                    ldx rt_image + 1
                    dex
                    stx rt_t + 1
                    lda rt_image
                    sta rt_t
                    ror                     // four pictures in a page
                    ror
                    ror
                    and #$c0
                    sta rt_ptr
                    lsr rt_t + 1
                    ror rt_t
                    lsr rt_t + 1
                    ror rt_t
                    clc
                    lda rt_t
                    adc rt_stream_page
                    bcc !+
                    inc rt_t + 1
            !:      tay
                    and #{(easyFlash ? "$3f" : "$1f")}
                    ora #$80
                    sta rt_ptr + 1
                    tya                     // {(easyFlash ? "64" : "32")} pages in a bank
                    asl
                    rol rt_t + 1
                    asl
                    rol rt_t + 1
            {(easyFlash ? "" : "        asl\n        rol rt_t + 1")}
                    lda rt_t + 1
                    clc
                    adc rt_stream_bank
                    tax
            {on}
                    stx $de00
            {(!HasHigh ? "" : """
                        lda rt_from + 1         // not rt_view, which can be below the cartridge
                        cmp #$c0
                        bcc !+
                        lda #$33                // writes go below the VIC-II and the SID
                        sta CPU_PORT
                !:
                """)}
            {Move}
            {(HasHigh ? "        lda #$37\n        sta CPU_PORT" : "")}
            {off}
                    rts
            """;
    }

    // Copies 63 bytes from rt_ptr to rt_from. Both begin at a multiple of 64, so OR adds to them.
    private const string Move = """
                lda rt_ptr
                sta !move+ + 1
                ora #21
                sta !move+ + 7
                eor #63
                sta !move+ + 13
                lda rt_ptr + 1
                sta !move+ + 2
                sta !move+ + 8
                sta !move+ + 14
                lda rt_from
                sta !move+ + 4
                ora #21
                sta !move+ + 10
                eor #63
                sta !move+ + 16
                lda rt_from + 1
                sta !move+ + 5
                sta !move+ + 11
                sta !move+ + 17
                ldy #20
        !move:  lda $ffff, y
                sta $ffff, y
                lda $ffff, y
                sta $ffff, y
                lda $ffff, y
                sta $ffff, y
                dey
                bpl !move-
        """;

    private int MostSlots => Math.Max(Math.Max(TextSlots, 1), !game.Views ? 0 : HasHigh ? HighSlots : LowSlots.Count);

    /// <summary>The variables, with their sizes.</summary>
    public IEnumerable<(string Name, int Size)> Variables()
    {
        if (game.Objects)
        {
            foreach (var variable in KsbObjects.Variables(game))
            {
                yield return variable;
            }
        }

        if (!game.Images)
        {
            yield break;
        }

        yield return ("rt_image", 2);           // the number of a picture, and its pointers
        yield return ("rt_image_text", 1);
        yield return ("rt_image_slot", 1);
        yield return ("rt_image_for", 1);
        yield return ("rt_sprite_image", 2 * game.SpriteCount);     // low bytes, and then high bytes
        yield return ("rt_sprite_slot", game.SpriteCount);
        yield return ("rt_slot_image", 2 * MostSlots);
        yield return ("rt_slot_of", 256);       // the slot of a picture, by the low byte of its number
        yield return ("rt_slot_next", 1);
        yield return ("rt_slot_first", 1);
        yield return ("rt_slots", 1);
        if (!game.IsShared)
        {
            yield return ("rt_slot_shown", game.SpriteCount);
        }

        if (game.Views)
        {
            yield return ("rt_image_view", 1);
            yield return ("rt_sprite_view", game.SpriteCount);
            yield return ("rt_view", 1);        // the page where the VIC-II's 16 KB begin
            if (game.IsShared)
            {
                yield return ("rt_list_view", KsbSprites.SecondList + game.SpriteCount);
            }
        }

        if (game.Streams)
        {
            yield return ("rt_stream_bank", 1);
            yield return ("rt_stream_page", 1);
        }
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
