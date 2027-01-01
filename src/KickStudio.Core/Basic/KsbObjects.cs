using System.Globalization;

namespace KickStudio.Core.Basic;

/// <summary>
/// SPRITE with an object, which is several sprites that belong together. An object is four bytes: the address of its layout, and
/// the number of the first of its pictures. The layout is the same for most frames of an animation: how many sprites there are,
/// and then for each where it is, its color, its box for HIT, and how far its picture is behind the first.
/// </summary>
internal static class KsbObjects
{
    public static IEnumerable<(string Name, int Size)> Variables(KsbGame game)
    {
        yield return ("rt_object_found", 1);      // how many parts have their pictures
        yield return ("rt_object_count", 1);
        yield return ("rt_object_most", 1);       // what the biggest frame of the animation has
        yield return ("rt_object_at", 1);
        yield return ("rt_object_first", 1);
        yield return ("rt_object_layout", 2);
        yield return ("rt_object_image", 2);
        yield return ("rt_object_x", 2);
        yield return ("rt_object_y", 1);
        if (game.Images)
        {
            yield return ("rt_object_slot", game.SpriteCount);
            yield return ("rt_object_text", game.SpriteCount);
            if (game.Views)
            {
                yield return ("rt_object_view", game.SpriteCount);
            }
        }

        if (!game.IsShared)
        {
            yield return ("rt_sprites_hold", 1);
        }
    }

    /// <summary>The bytes for each sprite in a layout.</summary>
    private static int PartSize(KsbGame game) => 3 + (game.Boxes ? 1 : 0) + PictureSize(game);

    private static int PictureSize(KsbGame game) => game.Streams ? 2 : 1;

    /// <summary>The source of a layout.</summary>
    /// <param name="game">The game commands in use.</param>
    /// <param name="parts">The place, color and box of each sprite, and how far its picture is behind the first.</param>
    public static string Layout(KsbGame game, IReadOnlyList<(int X, int Y, int Attribute, int Box, int Picture)> parts) =>
        ".byte " + string.Join(", ", parts.SelectMany(p => (int[])[p.X, p.Y, p.Attribute, .. game.Boxes ? [p.Box] : Array.Empty<int>(), p.Picture & 0xff, .. game.Streams ? [p.Picture >> 8] : Array.Empty<int>()])
            .Prepend(parts.Count).Select(Number));

    public static string Routines(KsbGame game)
    {
        var all = Number(game.SpriteCount);
        var size = Number(PartSize(game));
        return $"""

            // Shows the object at A and Y with its corner at rt_a and rt_b, in sprite X and those behind it.
            rt_object:
                    sta rt_ptr
                    sty rt_ptr + 1
                    stx rt_object_first
                    lda rt_a
                    sta rt_object_x
                    lda rt_a + 1
                    sta rt_object_x + 1
                    lda rt_b
                    sta rt_object_y
                    ldy #0
                    lda (rt_ptr), y
                    sta rt_object_layout
                    iny
                    lda (rt_ptr), y
                    sta rt_object_layout + 1
                    iny
                    lda (rt_ptr), y
                    sta rt_object_image
                    iny
                    lda (rt_ptr), y
                    sta rt_object_image + 1
                    jsr !start+
                    sta rt_object_count
            {(game.Images ? $"""
                    // First the pictures of all parts, which can take a while.
                    !each:  ldx rt_object_found
                            cpx rt_object_count
                            beq !ready+
                            jsr !picture+
                            txa
                            clc
                            adc rt_object_first
                            cmp #{all}
                            bcs !ready+
                            tax
                            jsr rt_image_find
                            ldx rt_object_found
                            lda rt_image_slot
                            sta rt_object_slot, x
                            lda rt_image_text
                            sta rt_object_text, x
                    {(game.Views ? "        lda rt_image_view\n        sta rt_object_view, x" : "")}
                            inc rt_object_found
                            lda rt_object_at
                            clc
                            adc #{size}
                            sta rt_object_at
                            bne !each-
                    !ready:
                            jsr !start+
                    """ : "")}
            {(game.IsShared ? "" : "        inc rt_sprites_hold     // the interrupt waits, so that all parts move in the same frame")}
            !each:  ldx rt_object_found
                    cpx rt_object_count
                    beq !rest+
                    txa
                    clc
                    adc rt_object_first
                    cmp #{all}
                    bcs !out+
                    jsr !picture+
                    ldy rt_object_at
                    lda (rt_ptr), y
                    clc
                    adc rt_object_x
                    sta rt_a
                    lda rt_object_x + 1
                    adc #0
                    sta rt_a + 1
                    iny
                    cmp #2
                    beq !below+             // further right than sprites can be
                    lda (rt_ptr), y
                    clc
                    adc rt_object_y
                    bcc !+
            !below: lda #$ff
            !:      sta rt_b
                    iny
                    lda (rt_ptr), y
                    sta rt_r
            {(game.Boxes ? "        iny\n        lda (rt_ptr), y\n        sta rt_box" : "")}
            {(game.Images ? $"""
                            lda rt_object_slot, x
                            sta rt_image_slot
                            lda rt_object_text, x
                            sta rt_image_text
                    {(game.Views ? "        lda rt_object_view, x\n        sta rt_image_view" : "")}
                    """ : "")}
                    txa
                    clc
                    adc rt_object_first
                    tax
                    jsr rt_sprite_set
                    inc rt_object_found
                    lda rt_object_at
                    clc
                    adc #{size}
                    sta rt_object_at
                    bne !each-
            !rest:  lda rt_object_found       // what other frames of the animation have more
                    cmp rt_object_most
                    bcs !out+
                    adc rt_object_first
                    cmp #{all}
                    bcs !out+
                    tax
            {(game.IsShared || game.Boxes ? "        jsr rt_sprite_off" : "        lda rt_bits, x\n        eor #$ff\n        and rt_sprite_on\n        sta rt_sprite_on")}
                    inc rt_object_found
                    bne !rest-
            !out:
            {(game.IsShared ? "" : "        dec rt_sprites_hold")}
                    lda #0
                    sta rt_object_found
                    rts

            // Goes to the first part.
            !start: lda rt_object_layout
                    sta rt_ptr
                    lda rt_object_layout + 1
                    sta rt_ptr + 1
                    ldy #1
                    sty rt_object_at
                    dey
                    sty rt_object_found
                    lda (rt_ptr), y
                    rts

            // The number of the picture of a part.
            !picture:
                    lda rt_object_layout      // finding a picture can change these
                    sta rt_ptr
                    lda rt_object_layout + 1
                    sta rt_ptr + 1
                    lda rt_object_at
                    clc
                    adc #{Number(PartSize(game) - PictureSize(game))}
                    tay
                    lda (rt_ptr), y
                    clc
                    adc rt_object_image
                    sta {(game.Images ? "rt_image" : "rt_b + 1")}
            {(game.Images ? $"""
                            lda rt_object_image + 1
                    {(game.Streams ? "        iny\n        adc (rt_ptr), y" : "        adc #0")}
                            sta rt_image + 1
                    """ : "")}
                    rts
            """;
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
