using System.Globalization;
using KickStudio.Core.Assets;

namespace KickStudio.Core.Basic;

/// <summary>
/// TILE: reads a tile of the map on the screen, or puts another one in its place. The map in memory changes too, so the new
/// tile is still there when the map is drawn again or scrolls. DRAW fills in which map it is.
/// </summary>
/// <param name="map">The map.</param>
/// <param name="row">The screen row it starts at.</param>
/// <param name="scrolls">True when SCROLL moves it.</param>
internal sealed class KsbTiles(KsbMap map, int row, bool scrolls)
{
    private readonly TileMap _tiles = map.Tiles;
    private readonly string _id = map.Include.Label;

    private string Name => string.Create(CultureInfo.InvariantCulture, $"tile_{_id}_{row}");

    private string ScrollName => string.Create(CultureInfo.InvariantCulture, $"scroll_{_id}_{row}");

    /// <summary>The part of the DRAW routine that says which map is on the screen.</summary>
    public IEnumerable<string> Draw() =>
    [
        $"        lda #<{Name}_put",
        "        sta rt_tile_put + 1",
        $"        lda #>{Name}_put",
        "        sta rt_tile_put + 2",
        $"        lda #<{Name}_place",
        "        sta rt_tile_place + 1",
        $"        lda #>{Name}_place",
        "        sta rt_tile_place + 2",
        "        lda #1",
        "        sta rt_tile_on",
    ];

    /// <summary>The routines that only work for this map.</summary>
    public string Routines()
    {
        var lines = new List<string>();
        void Add(params ReadOnlySpan<string> code)
        {
            foreach (var line in code)
            {
                lines.Add(line.Length == 0 || line[0] is '/' or '!' || line.EndsWith(':') || line.Contains(": .", StringComparison.Ordinal) ? line : "        " + line);
            }
        }

        var (width, height) = (_tiles.TileWidth, _tiles.TileHeight);
        var byRow = _tiles.Order == MapOrder.RowMajor;
        Add(string.Empty, "// Finds the tile at column rt_a, row rt_b. The carry is set when the map isn't there.", $"{Name}_place:");
        if (scrolls)
        {
            Add("lda rt_a", $"cmp #<{Number(map.Columns)}", "sta rt_tile_column", "lda rt_a + 1", "sta rt_tile_column + 1", $"sbc #>{Number(map.Columns)}", "bcs !+",
                "lda rt_b", $"cmp #<{Number(map.FullRows)}", "sta rt_tile_row", "lda rt_b + 1", "sta rt_tile_row + 1", $"sbc #>{Number(map.FullRows)}", "bcs !+",
                $"jsr {ScrollName}_find",
                "sec", "lda rt_tile_column", "sbc rt_t", "sta rt_tile_column", "lda rt_tile_column + 1", "sbc #0", "sta rt_tile_column + 1",
                "sec", "lda rt_tile_row", "sbc rt_t + 1", "sta rt_tile_row", "lda rt_tile_row + 1", "sbc #0", "sta rt_tile_row + 1",
                "clc", "!:      rts");
        }
        else
        {
            var columns = TileMapExporter.DrawSize(_tiles).Columns * width;
            Add("lda rt_a + 1", "ora rt_b + 1", "bne !none+", "ldx rt_a", $"cpx #{Number(columns)}", "bcs !+",
                "sec", "lda rt_b", $"sbc #{Number(row)}", "bcc !none+", $"cmp #{Number(map.Rows)}", "bcs !+", "tay",
                $"lda {Name}_left, x", "sta rt_tile_column", $"lda {Name}_top, y", "sta rt_tile_row", "lda #0", "sta rt_tile_column + 1", "sta rt_tile_row + 1", "clc");
            Add(byRow ? [$"lda {Name}_low, y", $"adc {Name}_along, x", "sta rt_ptr", $"lda {Name}_high, y"] : [$"lda {Name}_low, x", $"adc {Name}_along, y", "sta rt_ptr", $"lda {Name}_high, x"]);
            Add("adc #0", "sta rt_ptr + 1", "clc", "!:      rts", "!none:  sec", "rts");
            var (lineCount, lineSize, step, alongCount, alongSize) = byRow ? (map.Rows, height, _tiles.MapWidth, columns, width) : (columns, width, _tiles.MapHeight, map.Rows, height);
            Add($"{Name}_left: .fill {Number(columns)}, i - mod(i, {Number(width)})",
                $"{Name}_top: .fill {Number(map.Rows)}, i - mod(i, {Number(height)})",
                $"{Name}_along: .fill {Number(alongCount)}, floor(i / {Number(alongSize)})",
                $"{Name}_low: .fill {Number(lineCount)}, <({_id}_map + floor(i / {Number(lineSize)}) * {Number(step)})",
                $"{Name}_high: .fill {Number(lineCount)}, >({_id}_map + floor(i / {Number(lineSize)}) * {Number(step)})");
        }

        Add(string.Empty, $"{Name}_put:", $"jsr {Name}_place", "bcc !+", "!none:  rts", "!:      lda rt_tile_new");
        if (_tiles.Tiles.Count < 256)
        {
            Add($"cmp #{Number(_tiles.Tiles.Count)}", "bcs !none-");
        }

        Add("ldy #0", "sta (rt_ptr), y", "tax");
        var byTile = _tiles.Layout == TileLayout.TileMajor;
        if (byTile)
        {
            Add($"lda {(scrolls ? $"{ScrollName}_tiles" : $"{_id}_draw_cells")}, x", "tax");
        }

        for (var cell = 0; cell < width * height; cell++)
        {
            var table = Number(byTile ? cell : cell * _tiles.Tiles.Count);
            Add($"lda {_id}_tiles + {table}, x", $"sta rt_tile_chars + {Number(cell)}");
            if (!scrolls || map.Color is null)
            {
                Add($"lda {_id}_tile_colors + {table}, x", $"sta rt_tile_colors + {Number(cell)}");
            }
        }

        Add($"lda #{Number(width)}", "sta rt_tile_width", $"lda #{Number(height)}", "sta rt_tile_height");
        if (scrolls)
        {
            Add("lda rt_scroll_columns", "sta rt_tile_columns", "lda rt_scroll_rows", "sta rt_tile_rows", "jmp rt_tile_scroll");
        }
        else
        {
            Add($"lda #{Number(TileMapExporter.DrawSize(_tiles).Columns * width)}", "sta rt_tile_columns", $"lda #{Number(map.Rows)}", "sta rt_tile_rows",
                $"lda #<{Number(row * TileMapExporter.ScreenColumns)}", $"ldx #>{Number(row * TileMapExporter.ScreenColumns)}", "jmp rt_tile_fixed");
        }

        return string.Join('\n', lines);
    }

    /// <summary>What all maps share.</summary>
    /// <param name="fixedMaps">True when the program draws maps that don't scroll.</param>
    /// <param name="scrollMaps">True when it draws some that do.</param>
    /// <param name="scrollColors">True when one of those has several colours.</param>
    public static string Shared(bool fixedMaps, bool scrollMaps, bool scrollColors)
    {
        var code = Common;
        if (fixedMaps)
        {
            code += Fixed;
        }

        if (scrollMaps)
        {
            code += ScrollStart + (scrollColors ? ScrollShadow : string.Empty) + Scroll + (scrollColors ? ScrollScreenColors : "        rts\n");
        }

        return code + $"\nrt_tile_lines_low: .fill {TileMapExporter.ScreenRows}, <(i * 40)\nrt_tile_lines_high: .fill {TileMapExporter.ScreenRows}, >(i * 40)\n";
    }

    private const string Common = """

        // Puts tile rt_tile_new at column rt_a, row rt_b.
        rt_tile_set:
                lda rt_tile_on
                beq !+
        rt_tile_put:
                jmp $ffff               // DRAW fills in the map's own routines
        !:      rts

        // The number of the tile at column rt_a, row rt_b, or 0.
        rt_tile_get:
                lda rt_tile_on
                beq !+
                jsr rt_tile_place
                lda #0
                bcs !+
                tay
                lda (rt_ptr), y
        !:      rts
        rt_tile_place:
                jmp $ffff

        // Draws the characters or colours at rt_b as a tile, where the picture at rt_a shows it.
        rt_tile_plane:
                sec
                lda rt_tile_row
                sbc rt_tile_corner + 2
                sta rt_t + 1
                lda rt_tile_row + 1
                sbc rt_tile_corner + 3
                ldx rt_t + 1
                jsr rt_tile_near
                bcs !out+
                sec
                lda rt_tile_column
                sbc rt_tile_corner
                sta rt_t
                lda rt_tile_column + 1
                sbc rt_tile_corner + 1
                ldx rt_t
                jsr rt_tile_near
                bcs !out+
                lda #0
                sta rt_sign
                lda rt_tile_height
                sta rt_r + 1
        !row:   ldx rt_t + 1
                cpx rt_tile_rows
                bcs !hidden+
                clc
                lda rt_tile_lines_low, x
                adc rt_a
                sta rt_ptr
                lda rt_tile_lines_high, x
                adc rt_a + 1
                sta rt_ptr + 1
                lda rt_tile_width
                sta rt_r
                ldx rt_t
        !cell:  ldy rt_sign
                cpx rt_tile_columns
                bcs !+
                lda (rt_b), y
                pha
                txa
                tay
                pla
                sta (rt_ptr), y
        !:      inc rt_sign
                inx
                dec rt_r
                bne !cell-
                beq !next+
        !hidden:
                clc
                lda rt_sign
                adc rt_tile_width
                sta rt_sign
        !next:  inc rt_t + 1
                dec rt_r + 1
                bne !row-
        !out:   rts

        // The carry is set when the number in A (high) and X (low) is too far from the picture for any of the tile to show.
        rt_tile_near:
                cmp #0
                bne !+
                cpx #$f0
                rts
        !:      cmp #$ff
                bne !+
                cpx #$f0
                bcc !+
                clc
                rts
        !:      sec
                rts

        rt_tile_draw_chars:
                lda #<rt_tile_chars
                ldx #>rt_tile_chars
                bne !+
        rt_tile_draw_colors:
                lda #<rt_tile_colors
                ldx #>rt_tile_colors
        !:      sta rt_b
                stx rt_b + 1
                jmp rt_tile_plane

        """;

    private const string Fixed = """

        // A tile of a map that doesn't scroll, and begins at A (low) and X (high) on the screen.
        rt_tile_fixed:
                sta rt_a
                pha
                txa
                pha
                ora #$04
                sta rt_a + 1
                lda #0
                ldx #3
        !:      sta rt_tile_corner, x
                dex
                bpl !-
                jsr rt_tile_draw_chars
                pla
                ora #$d8
                sta rt_a + 1
                pla
                sta rt_a
                jmp rt_tile_draw_colors

        """;

    private const string ScrollStart = """

        // A tile of a map that scrolls: on the screen, and in what is ready of the next picture.
        rt_tile_scroll:

        """;

    // The colours of the next picture come first. If the interrupt takes them to the screen after that, the new tile is there
    // already. If it doesn't, they are for a later picture, and the ones on the screen change at the end.
    private const string ScrollShadow = """
                ldy #4
                jsr rt_tile_corner_of
                lda rt_scroll_many
                beq !+
                clc
                lda rt_scroll_offset
                adc #<rt_scroll_shadow
                sta rt_a
                lda rt_scroll_offset + 1
                adc #>rt_scroll_shadow
                sta rt_a + 1
                jsr rt_tile_draw_colors
        !:

        """;

    private const string Scroll = """
                ldy #4
                jsr rt_tile_corner_of
                lda rt_scroll_line
                bmi !+
                ldx rt_scroll_front
                jsr rt_tile_draw_screen
        !:      ldy #0
                jsr rt_tile_corner_of
                lda rt_scroll_front
                eor #1
                tax
                jsr rt_tile_draw_screen
                jmp rt_tile_screen_colors

        rt_tile_draw_screen:
                clc
                lda rt_scroll_offset
                sta rt_a
                lda rt_scroll_offset + 1
                adc rt_scroll_pages, x
                sta rt_a + 1
                jmp rt_tile_draw_chars

        // The corner of the picture on the screen, or of the hidden one with 4 in Y.
        rt_tile_corner_of:
                ldx #0
        !:      lda rt_scroll_at, y     // rt_scroll_aimed is right behind it
                sta rt_tile_corner, x
                iny
                inx
                cpx #4
                bne !-
                rts
        rt_tile_screen_colors:

        """;

    private const string ScrollScreenColors = """
                lda rt_scroll_many
                beq !+
                lda rt_scroll_swapped
                bne !+
                lda rt_scroll_offset
                sta rt_a
                lda rt_scroll_offset + 1
                ora #$d8
                sta rt_a + 1
                jmp rt_tile_draw_colors
        !:      rts

        """;

    /// <summary>The variables, with their sizes.</summary>
    /// <param name="cells">The size of the biggest tile.</param>
    public static IEnumerable<(string Name, int Size)> Variables(int cells) =>
    [
        ("rt_tile_on", 1),          // 1 while a map from DRAW is there
        ("rt_tile_new", 1),
        ("rt_tile_column", 2),      // where the tile begins, from the corner of the map
        ("rt_tile_row", 2),
        ("rt_tile_corner", 4),      // where the picture begins, on the map
        ("rt_tile_width", 1),
        ("rt_tile_height", 1),
        ("rt_tile_columns", 1),     // the size of the picture
        ("rt_tile_rows", 1),
        ("rt_tile_chars", cells),
        ("rt_tile_colors", cells),
    ];

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
