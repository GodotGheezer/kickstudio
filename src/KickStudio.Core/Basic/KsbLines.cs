namespace KickStudio.Core.Basic;

/// <summary>
/// The place that knows which raster interrupt comes next, for programs in which the rows around a map that scrolls, ON RASTER
/// and more than 8 sprites can each need one.
/// </summary>
/// <param name="game">The game commands in use.</param>
internal sealed class KsbLines(KsbGame game)
{
    /// <summary>The routine, which has to follow <see cref="KsbSprites.Share"/> when the sprites share.</summary>
    public string Code() => $"""

        // Does what is due at this raster line, and sets the interrupt for the next. At the start of a frame nothing is due.
        rt_next_line:
                lda #$ff
                sta rt_line
        {(game.Scroll ? SplitDue : "")}
        {(game.Rasters.Any ? RasterDue(game.Scroll) : "")}
        {(game.IsShared ? SpriteDue : "")}
        !set:   lda rt_line
                cmp #$ff
                beq !end+
                sta VIC_RASTER
                lda #1
                sta rt_between
                rts
        !end:   lda #$fc
                sta VIC_RASTER
                lda #0
                sta rt_between
                rts
        """;

    // The rows around a map come first: a sprite can wait for a line or two, but they can't.
    private const string SplitDue = """
                lda rt_split
                beq !+
                lda rt_split_line
                sta rt_line
                lda rt_between
                beq !+
                lda VIC_CONTROL1
                bmi !+
                lda VIC_RASTER
                clc
                adc #2
                cmp rt_split_line
                bcc !+
                lda rt_split
                jmp rt_scroll_split
        !:
        """;

    private static string RasterDue(bool scroll) => $"""
                lda #$ff
                sta rt_raster_start
                ldx rt_raster_next
                cpx rt_raster_end
                beq !next+
        {(scroll ? "        lda rt_split            // not while the rows around the map would have to wait for it\n        beq !+\n        lda rt_raster_list_line, x\n        clc\n        adc #3\n        cmp rt_split_line\n        bcs !next+\n!:" : "")}
                lda rt_raster_list_start, x
                sta rt_raster_start
                cmp rt_line
                bcs !next+
                sta rt_line
                lda rt_between
                beq !next+
                lda VIC_CONTROL1
                bmi !end+
                lda VIC_RASTER
                cmp #{KsbSprites.Bottom}
                bcs !end+
                adc #3
                cmp rt_line
                bcc !next+
                jmp rt_raster_run
        !next:
        """;

    private string SpriteDue => $"""
                ldx rt_sprites_next
                cpx rt_sprites_end
                beq !set+
                lda rt_list_y - 8, x    // the one whose hardware sprite it takes
                clc
                adc {(game.Sizes ? "rt_list_height - 8, x" : "#21")}
                bcs !set+
                cmp #{KsbSprites.Bottom}
                bcs !set+
                cmp rt_line
                bcs !set+
                sta rt_line
                tay
                lda rt_between
                beq !set+
                lda VIC_CONTROL1
                bmi !end+
                lda VIC_RASTER
                cmp #{KsbSprites.Bottom}
                bcs !end+
                adc #1
                cmp rt_line
                bcc !set+
                iny                     // that sprite is still on its last line
        !:      cpy VIC_RASTER
                beq !+
                bcs !-
        !:      txa
                and #7
                tay
                lda rt_write_low, y
                sta rt_write_jump + 1
                lda rt_write_high, y
                sta rt_write_jump + 2
        rt_write_jump:
                jmp $ffff
        """;
}
