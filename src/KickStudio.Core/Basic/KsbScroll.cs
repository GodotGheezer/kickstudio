using System.Globalization;
using System.Numerics;
using System.Text;
using KickStudio.Core.Assets;

namespace KickStudio.Core.Basic;

/// <summary>
/// A map that is bigger than its place on the screen, drawn from one row down. SCROLL moves it: the VIC-II shifts the picture
/// by up to 7 pixels, and a second screen gets the picture one character further on, a part of it each frame. Most of that
/// picture is copied from the one on the screen. Only a new row or column at the edge comes from the map.
/// </summary>
/// <param name="map">The map.</param>
/// <param name="row">The screen row it starts at.</param>
internal sealed class KsbScroll(KsbMap map, int row)
{
    /// <summary>The second screen. The sprites and charsets are below it.</summary>
    public const int SecondScreen = 0x3c00;

    /// <summary>The colours for the next picture, for maps with several.</summary>
    private const string Shadow = "rt_scroll_shadow";

    private const int ScreenColumns = TileMapExporter.ScreenColumns;

    private const int ScreenRows = TileMapExporter.ScreenRows;

    private readonly TileMap _tiles = map.Tiles;
    private readonly string _id = map.Include.Label;

    /// <summary>What the labels of its routines begin with.</summary>
    private string Name => string.Create(CultureInfo.InvariantCulture, $"scroll_{_id}_{row}");

    private bool IsWide => map.Columns > ScreenColumns;

    private bool IsTall => map.FullRows > ScreenRows;

    // In a wide map the VIC-II hides a part of the first and last columns, and never shows the 40th at all.
    private int Columns => IsWide ? ScreenColumns - 1 : map.Columns;

    private int Rows => Math.Min(map.FullRows, ScreenRows);

    private int Offset => row * ScreenColumns;

    public static bool IsNeeded(KsbMap map) => map.Columns > ScreenColumns || map.FullRows > ScreenRows;

    public bool HasColors => map.Color is null;

    /// <summary>The routines of the runtime this needs, for tile sizes that aren't a power of two.</summary>
    public bool Divides => !BitOperations.IsPow2(_tiles.TileWidth) || !BitOperations.IsPow2(_tiles.TileHeight);

    /// <summary>Why this map can't scroll, or null.</summary>
    public static string? Problem(KsbMap map) => map.Tiles.Layout == TileLayout.TileMajor && map.Tiles.Tiles.Count * map.Tiles.TileSize > 256
        ? "has too many tiles to scroll the way they are stored. In its editor, set Tile table to Table per cell" : null;

    /// <summary>The end of the DRAW routine: sets the map up and draws it from its top left corner.</summary>
    /// <param name="memory">The charset's bits of VIC_MEMORY.</param>
    /// <param name="multicolor">The multicolour bit of VIC_CONTROL2.</param>
    /// <param name="ecm">The extended colour bit of VIC_CONTROL1.</param>
    /// <param name="flags">Whether the program uses FLAGS.</param>
    public IEnumerable<string> Draw(string memory, string multicolor, string ecm, bool flags)
    {
        var lines = new List<string>
        {
            "        ldx #0                  // the second screen",
            "        lda #32",
            string.Create(CultureInfo.InvariantCulture, $"!:      sta {Hex(SecondScreen)}, x"),
            $"        sta {Hex(SecondScreen + 0x100)}, x",
            $"        sta {Hex(SecondScreen + 0x200)}, x",
            $"        sta {Hex(SecondScreen + 1000 - 256)}, x",
            "        inx",
            "        bne !-",
        };
        if (map.Color is { } color)
        {
            // One colour for all of it never has to move.
            var length = Rows * ScreenColumns;
            var start = 0xd800 + Offset;
            lines.Add("        ldx #0");
            lines.Add($"        lda #{Number(color)}");
            lines.Add("!:");
            for (var at = 0; at + 256 <= length; at += 256)
            {
                lines.Add($"        sta {Hex(start + at)}, x");
            }

            lines.Add($"        sta {Hex(start + Math.Max(length - 256, 0))}, x");
            lines.Add("        inx");
            lines.Add(length < 256 ? $"        cpx #{Number(length)}" : string.Empty);
            lines.Add("        bne !-");
        }

        void Set(string value, params ReadOnlySpan<string> names)
        {
            lines.Add($"        lda #{value}");
            foreach (var name in names)
            {
                lines.Add($"        sta {name}");
            }
        }

        void SetWord(string value, string name, int offset = 0)
        {
            Set($"<{value}", offset == 0 ? name : $"{name} + {offset}");
            Set($">{value}", $"{name} + {offset + 1}");
        }

        SetWord($"{Name}_start", "rt_scroll_start", 1);
        SetWord($"{Name}_row", "rt_scroll_row", 1);
        SetWord($"{Name}_copy", "rt_scroll_copy", 1);
        SetWord($"{Name}_column", "rt_scroll_column", 1);
        SetWord($"{Name}_colors", "rt_scroll_colors", 1);
        if (flags)
        {
            SetWord($"{Name}_flags", "rt_scroll_flags", 1);
        }

        SetWord(Hex(IsWide ? (map.Columns * 8) - 304 : 0), "rt_scroll_max");
        SetWord(Hex(IsTall ? (map.FullRows * 8) - 192 : 0), "rt_scroll_max + 2");
        SetWord(Hex(IsWide ? map.Columns - 38 : 0), "rt_scroll_last");
        SetWord(Hex(IsTall ? map.FullRows - 24 : 0), "rt_scroll_last + 2");
        Set(Number(Rows), "rt_scroll_rows");
        SetWord(Number(Offset), "rt_scroll_offset");
        Set(Number(Columns), "rt_scroll_columns");
        Set(HasColors ? "1" : "0", "rt_scroll_many");
        Set($"{(IsTall ? "$17" : "$1b")}{ecm}", "rt_scroll_control1");
        Set($"{(IsWide ? "$07" : "$08")}{multicolor}", "rt_scroll_control2");
        Set($"$08{multicolor}", "rt_scroll_still_control2");
        Set($"({memory}) & $0f", "rt_scroll_memory");

        // Rows above and below a map that goes sideways stay where they are.
        Set(IsWide && row > 0 ? Number(SplitLine(row)) : "0", "rt_scroll_top");
        Set(IsWide && row + Rows < ScreenRows ? Number(SplitLine(row + Rows)) : "0", "rt_scroll_bottom");
        lines.Add("        jsr rt_scroll_first");
        return lines.Where(l => l.Length > 0);
    }

    /// <summary>The raster line for the interrupt before a screen row: early enough to be ready when the row begins.</summary>
    private static int SplitLine(int row) => 47 + (8 * row);

    /// <summary>The routines that only work for this map.</summary>
    public string Routines(bool flags)
    {
        var sb = new StringBuilder();
        void Line(string s) => sb.AppendLine(s.Length == 0 || s[0] is '/' or '!' || s.EndsWith(':') || s.Contains(": .", StringComparison.Ordinal) ? s : "        " + s);
        void Lines(params ReadOnlySpan<string> lines)
        {
            foreach (var line in lines)
            {
                Line(line);
            }
        }

        var step = _tiles.Order == MapOrder.RowMajor ? _tiles.MapWidth : _tiles.MapHeight;
        var count = _tiles.Order == MapOrder.RowMajor ? _tiles.MapHeight : _tiles.MapWidth;

        // Where a picture begins.
        Lines($"// Gets ready to draw {_id} with the character at column rt_a, row rt_b in the corner.",
            $"{Name}_start:",
            $"lda #<{Number(Offset)}", "sta rt_scroll_to", $"lda #>{Number(Offset)}", "ldx rt_scroll_front", "clc", "adc rt_scroll_pages, x", "sta rt_scroll_to + 1");
        if (HasColors)
        {
            Lines($"lda #<{Shadow} + {Number(Offset)}", "sta rt_scroll_colors_to", $"lda #>{Shadow} + {Number(Offset)}", "sta rt_scroll_colors_to + 1");
        }

        Lines($"jsr {Name}_find", "lda rt_ptr", "sta rt_scroll_from", "lda rt_ptr + 1", "sta rt_scroll_from + 1", "lda rt_t", "sta rt_scroll_cell", "lda rt_t + 1", "sta rt_scroll_cell + 1", "rts");

        Lines(string.Empty, "// Finds the tile at column rt_a, row rt_b in characters. rt_ptr is where it is in the map, and rt_t the cell in the tile.", $"{Name}_find:");
        Divide("rt_a", _tiles.TileWidth, "rt_t", "rt_b");
        Divide("rt_b", _tiles.TileHeight, "rt_t + 1", "rt_a");
        var (line, along) = _tiles.Order == MapOrder.RowMajor ? ("rt_b", "rt_a") : ("rt_a", "rt_b");
        if (count <= 256)
        {
            Lines($"ldy {line}", "clc", $"lda {Name}_low, y", $"adc {along}", "sta rt_ptr", $"lda {Name}_high, y", $"adc {along} + 1", "sta rt_ptr + 1", "rts");
        }
        else
        {
            Lines("ldy #0", "clc", $"lda {line}", $"adc #<{Name}_low", "sta rt_r", $"lda {line} + 1", $"adc #>{Name}_low", "sta rt_r + 1", "clc", "lda (rt_r), y", $"adc {along}", "sta rt_ptr", "php",
                "clc", $"lda {line}", $"adc #<{Name}_high", "sta rt_r", $"lda {line} + 1", $"adc #>{Name}_high", "sta rt_r + 1", "plp", "lda (rt_r), y", $"adc {along} + 1", "sta rt_ptr + 1", "rts");
        }

        Line(string.Create(CultureInfo.InvariantCulture, $"{Name}_low: .fill {count}, <({_id}_map + i * {step})"));
        Line(string.Create(CultureInfo.InvariantCulture, $"{Name}_high: .fill {count}, >({_id}_map + i * {step})"));
        if (_tiles.Layout == TileLayout.TileMajor)
        {
            Line(string.Create(CultureInfo.InvariantCulture, $"{Name}_tiles: .fill {_tiles.Tiles.Count}, i * {_tiles.TileSize}"));
        }

        if (flags)
        {
            Lines(string.Empty, $"// The flags of the tile at column rt_a, row rt_b of the map, or 0 outside it.", $"{Name}_flags:",
                "lda rt_a", $"cmp #<{Number(map.Columns)}", "lda rt_a + 1", $"sbc #>{Number(map.Columns)}", "bcs !+",
                "lda rt_b", $"cmp #<{Number(map.FullRows)}", "lda rt_b + 1", $"sbc #>{Number(map.FullRows)}", "bcs !+",
                $"jsr {Name}_find", "ldy #0", "lda (rt_ptr), y", "tax", $"lda {_id}_tile_flags, x", "rts",
                "!:      lda #0", "rts");
        }

        WriteRow(Lines);
        WriteColumn(Lines);
        WriteCopy(Lines);
        Lines(string.Empty, "// The colours of a new picture, ahead of the beam.", $"{Name}_colors:");
        if (HasColors)
        {
            for (var from = 0; from < Rows; from += 8)
            {
                Lines(string.Create(CultureInfo.InvariantCulture, $"ldx #{Columns - 1}"), "!:");
                for (var r = from; r < Math.Min(from + 8, Rows); r++)
                {
                    var at = Offset + (r * ScreenColumns);
                    Lines($"lda {Shadow} + {Number(at)}, x", $"sta {Hex(0xd800 + at)}, x");
                }

                Lines("dex", "bpl !-");
            }
        }

        Line("rts");
        return sb.ToString().TrimEnd();

        void Divide(string value, int by, string rest, string other)
        {
            if (by == 1)
            {
                Lines("lda #0", $"sta {rest}");
            }
            else if (BitOperations.IsPow2(by))
            {
                Lines($"lda {value}", $"and #{Number(by - 1)}", $"sta {rest}");
                for (var i = 0; i < BitOperations.Log2((uint)by); i++)
                {
                    Lines($"lsr {value} + 1", $"ror {value}");
                }
            }
            else
            {
                Lines($"lda {other}", "sta rt_ptr", $"lda {other} + 1", "sta rt_ptr + 1");
                if (value != "rt_a")
                {
                    Lines($"lda {value}", "sta rt_a", $"lda {value} + 1", "sta rt_a + 1");
                }

                Lines($"lda #{Number(by)}", "sta rt_b", "lda #0", "sta rt_b + 1", "jsr rt_div16", "lda rt_r", $"sta {rest}");
                if (value != "rt_a")
                {
                    Lines("lda rt_a", $"sta {value}", "lda rt_a + 1", $"sta {value} + 1");
                }

                Lines("lda rt_ptr", $"sta {other}", "lda rt_ptr + 1", $"sta {other} + 1");
            }
        }
    }

    private delegate void Writer(params ReadOnlySpan<string> lines);

    /// <summary>Draws one screen row. There is a loop for each row of cells in a tile, which goes from tile to tile.</summary>
    private void WriteRow(Writer write)
    {
        var (width, height) = (_tiles.TileWidth, _tiles.TileHeight);
        write(string.Empty, "// Draws the next row of the picture.", $"{Name}_row:",
            "lda rt_scroll_from", "sta rt_ptr", "lda rt_scroll_from + 1", "sta rt_ptr + 1",
            "lda rt_scroll_to", "sta rt_a", "lda rt_scroll_to + 1", "sta rt_a + 1");
        if (HasColors)
        {
            write("lda rt_scroll_colors_to", "sta rt_b", "lda rt_scroll_colors_to + 1", "sta rt_b + 1");
        }

        write("ldy #0", "sty rt_t + 1", "lda (rt_ptr), y");
        ToTile(write);
        Advance(first: true);
        write("ldy #0");
        for (var cell = 0; cell < height; cell++)
        {
            if (cell < height - 1)
            {
                write("lda rt_scroll_cell + 1", $"cmp #{Number(cell)}", "beq !+", $"jmp {Name}_cells_{Number(cell + 1)}", "!:");
            }

            // The first tile can begin in its middle.
            for (var c = 1; c < width && IsWide; c++)
            {
                if (c == 1)
                {
                    write("lda rt_scroll_cell");
                }

                write($"cmp #{Number(c)}", "bne !+", $"jmp {Name}_cell_{Number(cell)}_{Number(c)}", "!:");
            }

            write($"jmp {Name}_cell_{Number(cell)}_0");
            write($"{Name}_loop_{Number(cell)}:");
            if (_tiles.Order == MapOrder.RowMajor)
            {
                write("ldy rt_t", "lda (rt_ptr), y");
            }
            else
            {
                write("ldy #0", "lda (rt_ptr), y");
            }

            ToTile(write);
            Advance(first: false);
            write("ldy rt_t + 1");
            for (var c = 0; c < width; c++)
            {
                var k = (cell * width) + c;
                var table = Table(k);
                write($"{Name}_cell_{Number(cell)}_{Number(c)}:", $"lda {_id}_tiles + {Number(table)}, x", "sta (rt_a), y");
                if (HasColors)
                {
                    write($"lda {_id}_tile_colors + {Number(table)}, x", "sta (rt_b), y");
                }

                write("iny");
                if (c == width - 1)
                {
                    // The beginning of the loop is too far away for a branch when the tiles are wide.
                    write("sty rt_t + 1", $"cpy #{Number(Columns)}", "bcs !+", $"jmp {Name}_loop_{Number(cell)}", "!:");
                }
                else if (c % 2 == 1)
                {
                    // One column too many is out of sight. More would reach the next row.
                    write($"cpy #{Number(Columns)}", "bcc !+", $"jmp {Name}_next", "!:");
                }
            }

            if (cell < height - 1)
            {
                write($"jmp {Name}_next", $"{Name}_cells_{Number(cell + 1)}:");
            }
        }

        write($"{Name}_next:", "clc", "lda rt_scroll_to", "adc #40", "sta rt_scroll_to", "bcc !+", "inc rt_scroll_to + 1", "!:");
        if (HasColors)
        {
            write("clc", "lda rt_scroll_colors_to", "adc #40", "sta rt_scroll_colors_to", "bcc !+", "inc rt_scroll_colors_to + 1", "!:");
        }

        write("inc rt_scroll_line");
        if (height > 1)
        {
            write("ldx rt_scroll_cell + 1", "inx", "stx rt_scroll_cell + 1", $"cpx #{Number(height)}", "bne !+", "ldx #0", "stx rt_scroll_cell + 1");
        }

        var step = _tiles.Order == MapOrder.RowMajor ? _tiles.MapWidth : 1;
        write("clc", "lda rt_scroll_from", $"adc #<{Number(step)}", "sta rt_scroll_from", "lda rt_scroll_from + 1", $"adc #>{Number(step)}", "sta rt_scroll_from + 1", "!:", "rts");

        // On to the next tile of the map.
        void Advance(bool first)
        {
            if (_tiles.Order == MapOrder.RowMajor)
            {
                write(first ? ["iny", "sty rt_t"] : ["inc rt_t"]);
            }
            else
            {
                write("clc", "lda rt_ptr", $"adc #<{Number(_tiles.MapHeight)}", "sta rt_ptr", "lda rt_ptr + 1", $"adc #>{Number(_tiles.MapHeight)}", "sta rt_ptr + 1");
            }
        }
    }

    /// <summary>Draws the first or last column of the picture.</summary>
    private void WriteColumn(Writer write)
    {
        write(string.Empty, "// Draws column X of the hidden screen, with the map's column rt_a from row rt_b on.", $"{Name}_column:");
        if (!IsWide)
        {
            write("rts");
            return;
        }

        var (width, height) = (_tiles.TileWidth, _tiles.TileHeight);
        write("stx rt_scroll_todo", $"jsr {Name}_find", "clc", "lda rt_scroll_todo", $"adc #<{Number(Offset)}", "sta rt_a", $"lda #>{Number(Offset)}", "ldx rt_scroll_front", "adc rt_scroll_pages, x", "sta rt_a + 1");
        if (HasColors)
        {
            write("clc", "lda rt_scroll_todo", $"adc #<{Shadow} + {Number(Offset)}", "sta rt_b", $"lda #>{Shadow} + {Number(Offset)}", "adc #0", "sta rt_b + 1");
        }

        // The place of the column in its tile goes into the instructions that read the tile.
        if (width > 1)
        {
            write("ldx rt_t");
            for (var cell = 0; cell < height; cell++)
            {
                foreach (var table in HasColors ? new[] { "chars", "colors" } : ["chars"])
                {
                    write($"lda {Name}_{table}_low + {Number(cell * width)}, x", $"sta {Name}_{table}_{Number(cell)} + 1", $"lda {Name}_{table}_high + {Number(cell * width)}, x", $"sta {Name}_{table}_{Number(cell)} + 2");
                }
            }
        }

        write("lda rt_scroll_rows", "sta rt_scroll_todo", "ldy #0", "jsr !tile+");
        for (var cell = 1; cell < height; cell++)
        {
            write("lda rt_t + 1", $"cmp #{Number(cell)}", "bne !+", $"jmp {Name}_chars_{Number(cell)}", "!:");
        }

        write($"jmp {Name}_chars_0", $"{Name}_column_loop:", "jsr !tile+");
        for (var cell = 0; cell < height; cell++)
        {
            write($"{Name}_chars_{Number(cell)}:", $"lda {_id}_tiles + {Number(Table(cell * width))}, x", "sta (rt_a), y");
            if (HasColors)
            {
                write($"{Name}_colors_{Number(cell)}:", $"lda {_id}_tile_colors + {Number(Table(cell * width))}, x", "sta (rt_b), y");
            }

            // Y goes down the first six rows of the screen, and the pointer after them.
            write("dec rt_scroll_todo", "bne !+", "rts", "!:", "tya", "clc", "adc #40", "tay", "cmp #240", "bne !+", "jsr !down+", "!:");
        }

        write($"jmp {Name}_column_loop");
        write("!down:", "ldy #0", "clc", "lda rt_a", "adc #240", "sta rt_a", "bcc !+", "inc rt_a + 1", "!:");
        if (HasColors)
        {
            write("clc", "lda rt_b", "adc #240", "sta rt_b", "bcc !+", "inc rt_b + 1", "!:");
        }

        write("rts");
        var step = _tiles.Order == MapOrder.RowMajor ? _tiles.MapWidth : 1;
        write("!tile:", "sty rt_t", "ldy #0", "lda (rt_ptr), y");
        ToTile(write);
        write("clc", "lda rt_ptr", $"adc #<{Number(step)}", "sta rt_ptr", "lda rt_ptr + 1", $"adc #>{Number(step)}", "sta rt_ptr + 1", "ldy rt_t", "rts");
        if (width > 1)
        {
            foreach (var (table, from) in new[] { ("chars", "tiles"), ("colors", "tile_colors") })
            {
                if (table == "chars" || HasColors)
                {
                    write($"{Name}_{table}_low: .fill {Number(width * height)}, <({_id}_{from} + i * {Number(Table(1))})", $"{Name}_{table}_high: .fill {Number(width * height)}, >({_id}_{from} + i * {Number(Table(1))})");
                }
            }
        }
    }

    /// <summary>Where the values for a cell of the tiles begin.</summary>
    private int Table(int cell) => _tiles.Layout == TileLayout.CellMajor ? cell * _tiles.Tiles.Count : cell;

    /// <summary>
    /// Copies columns of the picture to their next place. There is a loop for each screen it can come from and each way up or
    /// down it can go, because that is the fastest.
    /// </summary>
    private void WriteCopy(Writer write)
    {
        int[] steps = IsTall ? [0, 1, -1] : [0];
        write(string.Empty, "// Copies rt_scroll_todo columns, from X down on the hidden screen and from Y down on the other. Y is one too high.", $"{Name}_copy:");
        foreach (var step in steps.Skip(1))
        {
            write("lda rt_scroll_step + 1", $"cmp #{Number(step & 0xff)}", "bne !+", $"jmp {Name}_copy{Way(step)}", "!:");
        }

        foreach (var step in steps)
        {
            if (step != 0)
            {
                write($"{Name}_copy{Way(step)}:");
            }

            write("lda rt_scroll_front", "beq !+", $"jmp {Name}_copy{Way(step)}_back", "!:");
            foreach (var (from, to, back) in new[] { (KsbGame.Screen, SecondScreen, string.Empty), (SecondScreen, KsbGame.Screen, "_back") })
            {
                var loop = $"{Name}_copy{Way(step)}{(back.Length > 0 ? back : "_loop")}";
                write($"{loop}:");
                for (var r = 0; r < Rows; r++)
                {
                    // The new row at the edge comes from the map afterwards.
                    if (r + step >= 0 && r + step < Rows)
                    {
                        write($"lda {Hex(from + Offset + ((r + step) * ScreenColumns) - 1)}, y", $"sta {Hex(to + Offset + (r * ScreenColumns))}, x");
                    }
                }

                if (HasColors)
                {
                    for (var r = 0; r < Rows; r++)
                    {
                        if (r + step >= 0 && r + step < Rows)
                        {
                            write($"lda {Hex(0xd800 + Offset + ((r + step) * ScreenColumns) - 1)}, y", $"sta {Shadow} + {Number(Offset + (r * ScreenColumns))}, x");
                        }
                    }
                }

                write("dey", "dex", "dec rt_scroll_todo", "beq !+", $"jmp {loop}", "!:", "rts");
            }
        }

        static string Way(int step) => step switch { 0 => "", 1 => "_down", _ => "_up" };
    }

    private void ToTile(Writer write)
    {
        if (_tiles.Layout == TileLayout.TileMajor)
        {
            write("tax", $"lda {Name}_tiles, x");
        }

        write("tax");
    }

    /// <summary>What the frame interrupt does for a map that scrolls. The colours and what follows can be interrupted again.</summary>
    /// <param name="hasLines">True when the interrupts are also for sprites or ON RASTER, which then work out what comes when.</param>
    /// <param name="hasMoreSprites">True when some of them are for sprites.</param>
    public static string Interrupt(bool hasLines, bool hasMoreSprites) => !hasLines ? InterruptCode : InterruptCode
        .Replace("sta VIC_RASTER", "sta rt_split_line", StringComparison.Ordinal)
        .Replace("jmp rt_interrupt_exit", "jmp rt_next_line", StringComparison.Ordinal)
        .Replace("beq !done+\n        lda rt_scroll_ready", "beq !ready+\n        lda rt_scroll_ready", StringComparison.Ordinal)
        .Replace("!ready: cli", $"!ready: txa\n        pha\n        jsr {(hasMoreSprites ? "rt_sprites_first" : "rt_next_line")}\n        pla\n        tax\n        cli", StringComparison.Ordinal);

    private const string InterruptCode = """

        // The new place of the map takes effect while the beam is below the picture.
        rt_scroll_frame:
                ldx #0
                lda rt_scroll
                beq !done+
                lda rt_scroll_ready
                beq !+
                lda rt_scroll_next
                sta rt_scroll_shown
                lda rt_scroll_next + 1
                sta rt_scroll_shown + 1
                lda rt_scroll_next + 2
                sta rt_scroll_shown + 2
                ldx rt_scroll_swapped
                lda #0
                sta rt_scroll_swapped
                sta rt_scroll_ready
        !:      lda rt_scroll_shown
                sta VIC_CONTROL1
                lda rt_scroll_top
                beq !+
                sta VIC_RASTER          // rows that stay, and then the map
                lda #1
                sta rt_split
                lda rt_scroll_still_control2
                sta VIC_CONTROL2
                lda rt_scroll_memory
                ora #$10
                sta VIC_MEMORY
                bne !ready+
        !:      lda rt_scroll_shown + 1
                sta VIC_CONTROL2
                lda rt_scroll_shown + 2
                sta VIC_MEMORY
                lda rt_scroll_bottom
                beq !ready+
                sta VIC_RASTER
                lda #2
                sta rt_split
        !ready: cli
                txa
                beq !done+
        rt_scroll_colors:
                jmp $ffff               // DRAW fills in the map's own routine
        !done:  rts

        // The interrupt just above the map, with 1 in A, or just below it, with 2.
        rt_scroll_split:
                cmp #2
                beq !below+
                lda rt_scroll_shown + 2
                sta VIC_MEMORY          // the row on screen now has been read already
                ldy rt_scroll_shown + 1
                ldx rt_scroll_top
                jsr rt_scroll_line_end
                lda rt_scroll_bottom
                beq !+
                sta VIC_RASTER
                inc rt_split
                jmp rt_interrupt_exit
        !below: lda rt_scroll_memory
                ora #$10
                sta VIC_MEMORY
                ldy rt_scroll_still_control2
                ldx rt_scroll_bottom
                jsr rt_scroll_line_end
        !:      lda #$fc
                sta VIC_RASTER
                lda #0
                sta rt_split
                jmp rt_interrupt_exit

        // Sets VIC_CONTROL2 to Y behind the right end of the last line above the next row, three lines after line X.
        rt_scroll_line_end:
                inx
                inx
                inx
        !:      cpx VIC_RASTER
                beq !+
                bcs !-
        !:      ldx #8
        !:      dex
                bne !-
                sty VIC_CONTROL2
                rts
        """;

    /// <summary>What all maps share. rt_scroll_move does the work of SCROLL.</summary>
    /// <param name="hasLines">The same as for <see cref="Interrupt"/>.</param>
    public static string Shared(bool hasLines) => !hasLines ? SharedCode
        : SharedCode.Replace("        sta rt_split\n", "        sta rt_split\n        sta rt_between\n", StringComparison.Ordinal);

    private const string SharedCode = """

        // Moves the map: the pixel at rt_a, rt_b of it goes to the corner. It is drawn on the hidden screen ahead of time, a
        // few rows for each frame until the picture has moved by a whole character.
        rt_scroll_to_place:
                lda rt_scroll_map
                bne !+
                rts
        !:      lda rt_scroll_ready     // the frame with the place before this one
                bne !-
        rt_scroll_move:
                ldx #2                  // not beyond the map
        !:      lda rt_a, x
                cmp rt_scroll_max, x
                lda rt_a + 1, x
                sbc rt_scroll_max + 1, x
                bcc !next+
                lda rt_scroll_max, x
                sta rt_a, x
                lda rt_scroll_max + 1, x
                sta rt_a + 1, x
        !next:  dex
                dex
                bpl !-

                ldx #2                  // how far it goes now is how far it probably goes next
                ldy #1
        !:      sec
                lda rt_a, x
                sbc rt_scroll_place, x
                sta rt_t
                lda rt_a + 1, x
                sbc rt_scroll_place + 1, x
                jsr rt_scroll_small
                sta rt_r, y
                lda rt_a, x
                sta rt_scroll_place, x
                and #7
                sta rt_scroll_fine, y
                lda rt_a + 1, x
                sta rt_scroll_place + 1, x
                lsr
                ror rt_a, x
                lsr
                ror rt_a, x
                lsr
                ror rt_a, x
                sta rt_a + 1, x
                dey
                dex
                dex
                bpl !-
                lda rt_r
                ora rt_r + 1
                beq !+
                lda rt_r
                sta rt_scroll_speed
                lda rt_r + 1
                sta rt_scroll_speed + 1
        !:      lda rt_scroll_fine + 1
                eor rt_scroll_control1
                sta rt_scroll_next
                lda rt_scroll_fine
                eor rt_scroll_control2
                sta rt_scroll_next + 1

                ldx #3
        !:      lda rt_a, x
                cmp rt_scroll_at, x
                bne !step+
                dex
                bpl !-
                inc rt_scroll_ready
                jmp rt_scroll_prepare
        !step:  jsr rt_scroll_aim
                sec                     // the rest of the new picture
                lda rt_scroll_total
                sbc rt_scroll_line
                beq !+
                jsr rt_scroll_work
        !:      ldx #3
        !:      lda rt_scroll_aimed, x
                sta rt_scroll_at, x
                dex
                bpl !-
                stx rt_scroll_line      // $ff: the hidden screen has no use yet
                lda rt_scroll_front
                eor #1
                sta rt_scroll_front
                tax
                lda rt_scroll_memory
                ora rt_scroll_screens, x
                sta rt_scroll_next + 2
                inc rt_scroll_swapped
                inc rt_scroll_ready
                rts

        // Draws a part of the picture that comes next if the map goes on like this.
        rt_scroll_prepare:
                lda rt_scroll_speed
                ora rt_scroll_speed + 1
                beq !done+
                lda rt_scroll_fine
                sta rt_r
                lda rt_scroll_fine + 1
                sta rt_r + 1
                lda #0
                sta rt_scroll_frames
        !:      inc rt_scroll_frames
                clc
                lda rt_r
                adc rt_scroll_speed
                sta rt_r
                clc
                lda rt_r + 1
                adc rt_scroll_speed + 1
                sta rt_r + 1
                ora rt_r
                and #$f8
                beq !-
                ldx #2
                lda rt_r + 1
                jsr rt_scroll_after
                bcc !done+
                ldx #0
                lda rt_r
                jsr rt_scroll_after
                bcc !done+
                lda rt_scroll_line
                pha
                jsr rt_scroll_aim
                pla
                bpl !+
                lda rt_scroll_many      // the interrupt has just moved the colours, which takes half a frame
                beq !+
                lda rt_scroll_frames
                cmp #2
                bcs !done+
        !:      sec
                lda rt_scroll_total
                sbc rt_scroll_line
                beq !done+
                ldx #0
        !:      inx
                sec
                sbc rt_scroll_frames
                beq !+
                bcs !-
        !:      txa
                jmp rt_scroll_work
        !done:  rts

        // Does A more rows or columns of the hidden screen.
        rt_scroll_work:
                sta rt_scroll_todo
                ldx rt_scroll_copies
                bne !copy+
        !:      jsr rt_scroll_row
                dec rt_scroll_todo
                bne !-
                rts
        !copy:  sec                     // from the right end to the left
                lda rt_scroll_columns
                sbc rt_scroll_line
                tax
                dex
                clc
                adc rt_scroll_step
                tay
                clc
                lda rt_scroll_line
                adc rt_scroll_todo
                sta rt_scroll_line
                jsr rt_scroll_copy
                lda rt_scroll_line
                cmp rt_scroll_total
                beq !+
                rts
        !:      lda rt_scroll_step      // the new column
                beq !row+
                ldx #0
                asl
                bcs !+
                ldx rt_scroll_columns
                dex
        !:      jsr rt_scroll_corner
                clc
                txa
                adc rt_a
                sta rt_a
                bcc !+
                inc rt_a + 1
        !:      jsr rt_scroll_column
        !row:   lda rt_scroll_step + 1  // the new row
                beq !done+
                pha
                jsr rt_scroll_corner
                pla
                bmi !+
                clc
                lda rt_b
                adc #24
                sta rt_b
                bcc !+
                inc rt_b + 1
        !:      jsr rt_scroll_start
                lda rt_scroll_step + 1
                bmi !+
                clc
                lda rt_scroll_to
                adc #<960
                sta rt_scroll_to
                lda rt_scroll_to + 1
                adc #>960
                sta rt_scroll_to + 1
                clc
                lda rt_scroll_colors_to
                adc #<960
                sta rt_scroll_colors_to
                lda rt_scroll_colors_to + 1
                adc #>960
                sta rt_scroll_colors_to + 1
        !:      jsr rt_scroll_row
                lda rt_scroll_total
                sta rt_scroll_line
        !done:  rts

        // The place on the map of the hidden screen's corner.
        rt_scroll_corner:
                ldy #3
        !:      lda rt_scroll_aimed, y
                sta rt_a, y
                dey
                bpl !-
                rts

        // The row or column that is A pixels on from the one in the corner. The carry is clear if the map can't go there.
        rt_scroll_after:
                ldy #0
                cmp #$80
                bcc !+
                dey
        !:      ror
                cmp #$80
                ror
                cmp #$80
                ror
                clc
                adc rt_scroll_at, x
                sta rt_a, x
                tya
                adc rt_scroll_at + 1, x
                sta rt_a + 1, x
                lda rt_scroll_last, x
                cmp rt_a, x
                lda rt_scroll_last + 1, x
                sbc rt_a + 1, x
                rts

        // Makes sure that the hidden screen is for column rt_a, row rt_b.
        rt_scroll_aim:
                ldx rt_scroll_line
                bmi !new+
                ldx #3
        !:      lda rt_a, x
                cmp rt_scroll_aimed, x
                bne !new+
                dex
                bpl !-
                rts
        !new:   ldx #3
        !:      lda rt_a, x
                sta rt_scroll_aimed, x
                dex
                bpl !-
                inx
                stx rt_scroll_line
                stx rt_scroll_copies

                ldx #2                  // one step away, most of the picture is there already
        !:      sec
                lda rt_a, x
                sbc rt_scroll_at, x
                sta rt_t
                lda rt_a + 1, x
                sbc rt_scroll_at + 1, x
                tay
                txa
                lsr
                sty rt_t + 1
                tay
                lda rt_t
                sta rt_scroll_step, y
                clc
                adc #1
                cmp #3
                bcs !all+
                lda rt_t                // the high byte has to be its sign
                asl
                lda #0
                adc #$ff
                eor #$ff
                cmp rt_t + 1
                bne !all+
                dex
                dex
                bpl !-
                inc rt_scroll_copies
                lda rt_scroll_columns
                sta rt_scroll_total
                rts
        !all:   lda rt_scroll_rows
                sta rt_scroll_total
        rt_scroll_start:
                jmp $ffff               // DRAW fills in the map's own routines
        rt_scroll_row:
                jmp $ffff
        rt_scroll_copy:
                jmp $ffff
        rt_scroll_column:
                jmp $ffff

        // The number in A (high) and rt_t (low) as one byte, or 0 for a jump to another place.
        rt_scroll_small:
                beq !+
                cmp #$ff
                bne !jump+
                lda rt_t
                cmp #$f0
                bcs !done+
        !jump:  lda #0
        !done:  rts
        !:      lda rt_t
                cmp #16
                bcs !jump-
                rts

        // The first picture of a map, from its top left corner.
        rt_scroll_first:
                lda #0
                ldx #3
        !:      sta rt_a, x
                sta rt_scroll_place, x
                dex
                bpl !-
                sta rt_scroll_speed
                sta rt_scroll_speed + 1
                sta rt_scroll_at
                ldy #$80                // nothing is there yet
                sty rt_scroll_at + 1
                stx rt_scroll_line
                lda #1
                sta rt_scroll_front
                jsr rt_scroll_move
                inc rt_scroll_map
                inc rt_scroll
                rts

        // The end of scrolling, before something else is on the screen.
        rt_scroll_off:
                sei
                lda #0
                sta rt_scroll
                sta rt_scroll_map
                sta rt_scroll_ready
                sta rt_scroll_swapped
                sta rt_split
                lda VIC_CONTROL1
                and #$7f
                sta VIC_CONTROL1
                lda #$fc
                sta VIC_RASTER
                cli
                rts
        rt_scroll_screens: .byte $10, $f0
        rt_scroll_pages: .byte $3c, $04     // the hidden one, when the first or the second is on
        """;

    /// <summary>
    /// For before a part loads. That keeps the interrupts waiting, so the rows around the map would jump, and the map may be
    /// in the part that goes.
    /// </summary>
    public const string Freeze = """

        // Makes the map a normal picture on the normal screen, which stays there without the interrupt.
        rt_scroll_freeze:
                lda rt_scroll
                bne !+
                rts
        !:      jsr rt_scroll_off
                lda rt_scroll_front
                beq !shown+
                clc
                lda rt_scroll_offset
                sta rt_ptr
                sta rt_a
                lda rt_scroll_offset + 1
                adc #$3c
                sta rt_ptr + 1
                sec
                sbc #$38
                sta rt_a + 1
                ldx rt_scroll_rows
        !row:   ldy #39
        !:      lda (rt_ptr), y
                sta (rt_a), y
                dey
                bpl !-
                clc
                lda rt_a
                adc #40
                sta rt_a
                sta rt_ptr
                bcc !+
                inc rt_a + 1
                inc rt_ptr + 1
        !:      dex
                bne !row-
        !shown: lda rt_scroll_memory
                ora #$10
                sta VIC_MEMORY
                lda rt_scroll_still_control2
                sta VIC_CONTROL2
                lda rt_scroll_control1
                and #$f8
                ora #$0b
                sta VIC_CONTROL1
                rts
        """;

    /// <summary>The variables, with their sizes.</summary>
    public static readonly IReadOnlyList<(string Name, int Size)> Variables =
    [
        ("rt_scroll", 1),           // 1 while a map that scrolls is on the screen
        ("rt_scroll_map", 1),       // 1 while that map is in memory
        ("rt_split", 1),            // which interrupt is next: 0 for the frame, 1 above the map, 2 below it
        ("rt_scroll_ready", 1),     // 1 when the interrupt has something new to show
        ("rt_scroll_swapped", 1),
        ("rt_scroll_next", 3),      // VIC_CONTROL1, VIC_CONTROL2 and VIC_MEMORY
        ("rt_scroll_shown", 3),
        ("rt_scroll_control1", 1),
        ("rt_scroll_control2", 1),
        ("rt_scroll_still_control2", 1),
        ("rt_scroll_memory", 1),
        ("rt_scroll_top", 1),
        ("rt_scroll_bottom", 1),
        ("rt_scroll_rows", 1),
        ("rt_scroll_offset", 2),    // where they begin on the screen
        ("rt_scroll_columns", 1),
        ("rt_scroll_many", 1),      // 1 for a map with several colours
        ("rt_scroll_max", 4),       // x and y in pixels
        ("rt_scroll_last", 4),      // column and row
        ("rt_scroll_place", 4),     // x and y in pixels
        ("rt_scroll_fine", 2),
        ("rt_scroll_speed", 2),
        ("rt_scroll_at", 4),        // the column and row in the corner
        ("rt_scroll_aimed", 4),     // the same for the hidden screen
        ("rt_scroll_front", 1),
        ("rt_scroll_copies", 1),    // 1 when it can be copied, column by column
        ("rt_scroll_step", 2),      // how far away that is, across and down
        ("rt_scroll_total", 1),     // how many rows or columns it takes, and how many are done
        ("rt_scroll_line", 1),
        ("rt_scroll_frames", 1),
        ("rt_scroll_todo", 1),
        ("rt_scroll_from", 2),
        ("rt_scroll_to", 2),
        ("rt_scroll_colors_to", 2),
        ("rt_scroll_cell", 2),
    ];

    private static string Hex(int value) => KsbGenerator.Hex(value);

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
