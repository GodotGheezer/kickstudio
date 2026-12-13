using System.Text.Json;
using System.Text.Json.Serialization;

namespace KickStudio.Core.Assets;

/// <summary>How map bytes are stored: row by row, or column by column (handy for sideways scrollers).</summary>
public enum MapOrder
{
    RowMajor,
    ColumnMajor,
}

/// <summary>How the tile table is laid out in memory.</summary>
public enum TileLayout
{
    /// <summary>One table per cell position: cell k of tile t is at tiles + k * TILE_COUNT + t, so <c>lda tiles + k * COUNT, x</c> works.</summary>
    CellMajor,

    /// <summary>Each tile's cells together, row by row: cell k of tile t is at tiles + t * TILE_SIZE + k.</summary>
    TileMajor,
}

/// <summary>Where a tile cell's colour RAM value comes from.</summary>
public enum TileColorMode
{
    /// <summary>Each cell uses the colour of its char in the charset.</summary>
    Charset,

    /// <summary>Each cell has its own colour, stored in the tile.</summary>
    Cell,
}

/// <summary>A metatile: <see cref="TileMap.TileWidth"/> x <see cref="TileMap.TileHeight"/> screen codes, colours and 8 flag bits.</summary>
public sealed class Tile
{
    /// <summary>Screen codes, row by row. In ECM the top 2 bits pick the background.</summary>
    [JsonConverter(typeof(ByteArrayAsNumbersConverter))]
    public byte[] Chars { get; set; } = [];

    /// <summary>Colour RAM value per cell, used when <see cref="TileMap.ColorMode"/> is <see cref="TileColorMode.Cell"/>.</summary>
    [JsonConverter(typeof(ByteArrayAsNumbersConverter))]
    public byte[] Colors { get; set; } = [];

    /// <summary>Free for the game: solid, ladder, deadly and so on.</summary>
    public byte Flags { get; set; }
}

/// <summary>A <c>.map.json</c> asset: a table of metatiles built from a charset, and a map of tile numbers.</summary>
public sealed class TileMap
{
    public const string Extension = ".map.json";
    public const int MaxTiles = 256;
    public const int MaxTileSide = 8;
    public const int MaxMapSide = 1024;
    public const int MaxMapCells = 65536;

    public int FormatVersion { get; set; } = 1;

    /// <summary>The charset the tiles are drawn with, relative to this file, such as "font.charset.json". Empty uses the ROM font.</summary>
    public string? Charset { get; set; }

    public int TileWidth { get; set; } = 2;

    public int TileHeight { get; set; } = 2;

    public TileColorMode ColorMode { get; set; } = TileColorMode.Charset;

    public TileLayout Layout { get; set; } = TileLayout.CellMajor;

    public MapOrder Order { get; set; } = MapOrder.RowMajor;

    /// <summary>Where the tile and map data go, such as "$4000". Empty means wherever assets.asm is imported.</summary>
    public string? Address { get; set; }

    public List<Tile> Tiles { get; set; } = [];

    public int MapWidth { get; set; } = 20;

    public int MapHeight { get; set; } = 12;

    /// <summary>Tile numbers, row by row (whatever <see cref="Order"/> says for export).</summary>
    [JsonConverter(typeof(ByteArrayAsNumbersConverter))]
    public byte[] Map { get; set; } = [];

    [JsonIgnore]
    public int TileSize => TileWidth * TileHeight;

    public static TileMap CreateDefault(string? charset = null)
    {
        var map = new TileMap { Charset = charset };
        map.Normalize();
        map.ResizeTiles(16);
        for (var t = 0; t < map.Tiles.Count; t++)
        {
            // Tile 0 is blank (spaces); the rest start as solid blocks so there is something to paint with.
            Array.Fill(map.Tiles[t].Chars, t == 0 ? (byte)32 : (byte)160);
            Array.Fill(map.Tiles[t].Colors, (byte)(t == 0 ? 14 : t % 16));
        }

        return map;
    }

    public byte GetCell(int x, int y) => Map[(y * MapWidth) + x];

    public void SetCell(int x, int y, byte tile) => Map[(y * MapWidth) + x] = tile;

    /// <summary>The colour RAM value of cell <paramref name="cell"/> of tile <paramref name="tile"/>.</summary>
    public byte CellColor(int tile, int cell, CharSet? set)
    {
        var t = Tiles[tile];
        if (ColorMode == TileColorMode.Cell)
        {
            return (byte)(t.Colors[cell] & 15);
        }

        if (set is null)
        {
            return 14;
        }

        var ch = set.Mode == CharSetMode.Ecm ? t.Chars[cell] & 63 : t.Chars[cell];
        return ch < set.Count ? (byte)(set.Colors[ch] & 15) : (byte)14;
    }

    public void ResizeTiles(int count)
    {
        count = Math.Clamp(count, 1, MaxTiles);
        while (Tiles.Count > count)
        {
            Tiles.RemoveAt(Tiles.Count - 1);
        }

        while (Tiles.Count < count)
        {
            Tiles.Add(NewTile());
        }

        for (var i = 0; i < Map.Length; i++)
        {
            if (Map[i] >= count)
            {
                Map[i] = 0;
            }
        }
    }

    /// <summary>Changes the tile size, keeping each tile's top-left cells.</summary>
    public void ResizeTileShape(int width, int height)
    {
        width = Math.Clamp(width, 1, MaxTileSide);
        height = Math.Clamp(height, 1, MaxTileSide);
        foreach (var t in Tiles)
        {
            var chars = new byte[width * height];
            var colors = new byte[width * height];
            Array.Fill(chars, (byte)32);
            Array.Fill(colors, (byte)14);
            for (var y = 0; y < Math.Min(height, TileHeight); y++)
            {
                for (var x = 0; x < Math.Min(width, TileWidth); x++)
                {
                    chars[(y * width) + x] = t.Chars[(y * TileWidth) + x];
                    colors[(y * width) + x] = t.Colors[(y * TileWidth) + x];
                }
            }

            t.Chars = chars;
            t.Colors = colors;
        }

        TileWidth = width;
        TileHeight = height;
    }

    /// <summary>Changes the map size, keeping the top-left part. New cells are tile 0.</summary>
    public void ResizeMap(int width, int height)
    {
        width = Math.Clamp(width, 1, MaxMapSide);
        height = Math.Clamp(height, 1, MaxMapSide);
        if (width * height > MaxMapCells)
        {
            throw new InvalidDataException($"A map can have at most {MaxMapCells} cells; {width}x{height} is {width * height}.");
        }

        var map = new byte[width * height];
        for (var y = 0; y < Math.Min(height, MapHeight); y++)
        {
            for (var x = 0; x < Math.Min(width, MapWidth); x++)
            {
                map[(y * width) + x] = Map[(y * MapWidth) + x];
            }
        }

        Map = map;
        MapWidth = width;
        MapHeight = height;
    }

    /// <summary>Flood fills the 4-connected area of the same tile as (x, y) with <paramref name="tile"/>.</summary>
    public int Fill(int x, int y, byte tile)
    {
        var target = GetCell(x, y);
        if (target == tile)
        {
            return 0;
        }

        var filled = 0;
        var stack = new Stack<(int X, int Y)>();
        stack.Push((x, y));
        while (stack.Count > 0)
        {
            var (cx, cy) = stack.Pop();
            if (cx < 0 || cy < 0 || cx >= MapWidth || cy >= MapHeight || GetCell(cx, cy) != target)
            {
                continue;
            }

            SetCell(cx, cy, tile);
            filled++;
            stack.Push((cx + 1, cy));
            stack.Push((cx - 1, cy));
            stack.Push((cx, cy + 1));
            stack.Push((cx, cy - 1));
        }

        return filled;
    }

    /// <summary>The map bytes in export order.</summary>
    public byte[] MapBytes()
    {
        if (Order == MapOrder.RowMajor)
        {
            return (byte[])Map.Clone();
        }

        var bytes = new byte[Map.Length];
        var i = 0;
        for (var x = 0; x < MapWidth; x++)
        {
            for (var y = 0; y < MapHeight; y++)
            {
                bytes[i++] = GetCell(x, y);
            }
        }

        return bytes;
    }

    public byte[] TileCharBytes() => TileTable((t, k) => Tiles[t].Chars[k]);

    /// <summary>Colour RAM values for every tile cell, laid out like the char table.</summary>
    public byte[] TileColorBytes(CharSet? set) => TileTable((t, k) => CellColor(t, k, set));

    public byte[] TileFlagBytes() => Tiles.Select(t => t.Flags).ToArray();

    private byte[] TileTable(Func<int, int, byte> cell)
    {
        var bytes = new byte[Tiles.Count * TileSize];
        for (var t = 0; t < Tiles.Count; t++)
        {
            for (var k = 0; k < TileSize; k++)
            {
                bytes[Layout == TileLayout.CellMajor ? (k * Tiles.Count) + t : (t * TileSize) + k] = cell(t, k);
            }
        }

        return bytes;
    }

    private Tile NewTile()
    {
        var t = new Tile { Chars = new byte[TileSize], Colors = new byte[TileSize] };
        Array.Fill(t.Chars, (byte)32);
        Array.Fill(t.Colors, (byte)14);
        return t;
    }

    /// <summary>Repairs sizes after loading a hand-edited file.</summary>
    private void Normalize()
    {
        TileWidth = Math.Clamp(TileWidth, 1, MaxTileSide);
        TileHeight = Math.Clamp(TileHeight, 1, MaxTileSide);
        MapWidth = Math.Clamp(MapWidth, 1, MaxMapSide);
        MapHeight = Math.Clamp(MapHeight, 1, MaxMapSide);
        if (MapWidth * MapHeight > MaxMapCells)
        {
            MapHeight = MaxMapCells / MapWidth;
        }

        if (Tiles.Count > MaxTiles)
        {
            Tiles.RemoveRange(MaxTiles, Tiles.Count - MaxTiles);
        }

        if (Tiles.Count == 0)
        {
            Tiles.Add(NewTile());
        }

        foreach (var t in Tiles)
        {
            t.Chars = Fit(t.Chars, TileSize, 32);
            t.Colors = Fit(t.Colors, TileSize, 14);
        }

        Map = Fit(Map, MapWidth * MapHeight, 0);
        for (var i = 0; i < Map.Length; i++)
        {
            if (Map[i] >= Tiles.Count)
            {
                Map[i] = 0;
            }
        }
    }

    private static byte[] Fit(byte[]? source, int length, byte fill)
    {
        if (source is not null && source.Length == length)
        {
            return source;
        }

        var result = new byte[length];
        Array.Fill(result, fill);
        if (source is not null)
        {
            Array.Copy(source, result, Math.Min(source.Length, length));
        }

        return result;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static TileMap Load(string path) => FromJson(File.ReadAllText(path));

    public static TileMap FromJson(string json)
    {
        var map = JsonSerializer.Deserialize<TileMap>(json, JsonOptions) ?? throw new InvalidDataException("Empty map file.");
        map.Normalize();
        return map;
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public void Save(string path) => File.WriteAllText(path, ToJson());

    /// <summary>The charset file this map uses, as a full path, or null for the ROM font.</summary>
    public string? CharsetPath(string mapPath) => string.IsNullOrWhiteSpace(Charset)
        ? null
        : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(mapPath)) ?? string.Empty, Charset));
}
