using System.Text.Json;
using System.Text.Json.Serialization;

namespace KickStudio.Core.Assets;

/// <summary>One 24x21 sprite: 63 bytes in the VIC-II layout (3 bytes per row, 21 rows).</summary>
public sealed class Sprite
{
    public const int Width = 24;
    public const int Height = 21;
    public const int DataSize = 63;

    public string Name { get; set; } = "sprite";

    /// <summary>Multicolor mode: 12x21 double-wide pixels with four values per pixel.</summary>
    public bool Multicolor { get; set; }

    /// <summary>The sprite's own color ($d027-$d02e), 0-15.</summary>
    public byte Color { get; set; } = 1;

    /// <summary>The 63 data bytes, stored as base64 in JSON.</summary>
    public byte[] Data { get; set; } = new byte[DataSize];

    /// <summary>Pixel columns: 24 in hires, 12 in multicolor.</summary>
    [JsonIgnore]
    public int PixelWidth => Multicolor ? Width / 2 : Width;

    /// <summary>
    /// The value of a pixel. Hires: 0 transparent, 1 sprite color.
    /// Multicolor (bit pairs): 0 transparent, 1 shared color 1 ($d025), 2 sprite color, 3 shared color 2 ($d026).
    /// </summary>
    public int GetPixel(int x, int y)
    {
        Check(x, y);
        if (Multicolor)
        {
            var b = Data[(y * 3) + (x / 4)];
            return (b >> (6 - ((x % 4) * 2))) & 3;
        }

        return (Data[(y * 3) + (x / 8)] >> (7 - (x % 8))) & 1;
    }

    public void SetPixel(int x, int y, int value)
    {
        Check(x, y);
        if (Multicolor)
        {
            var index = (y * 3) + (x / 4);
            var shift = 6 - ((x % 4) * 2);
            Data[index] = (byte)((Data[index] & ~(3 << shift)) | ((value & 3) << shift));
        }
        else
        {
            var index = (y * 3) + (x / 8);
            var mask = 1 << (7 - (x % 8));
            Data[index] = (byte)(value != 0 ? Data[index] | mask : Data[index] & ~mask);
        }
    }

    public Sprite Clone() => new() { Name = Name, Multicolor = Multicolor, Color = Color, Data = (byte[])Data.Clone() };

    public void Clear() => Array.Clear(Data);

    /// <summary>Mirrors the sprite left to right, keeping multicolor pixel pairs intact.</summary>
    public void FlipHorizontal()
    {
        var copy = Clone();
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < PixelWidth; x++)
            {
                SetPixel(x, y, copy.GetPixel(PixelWidth - 1 - x, y));
            }
        }
    }

    public void FlipVertical()
    {
        var copy = Clone();
        for (var y = 0; y < Height; y++)
        {
            Array.Copy(copy.Data, (Height - 1 - y) * 3, Data, y * 3, 3);
        }
    }

    /// <summary>Moves every pixel by (dx, dy), wrapping around the edges.</summary>
    public void Shift(int dx, int dy)
    {
        var copy = Clone();
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < PixelWidth; x++)
            {
                var sx = ((x - dx) % PixelWidth + PixelWidth) % PixelWidth;
                var sy = ((y - dy) % Height + Height) % Height;
                SetPixel(x, y, copy.GetPixel(sx, sy));
            }
        }
    }

    private void Check(int x, int y)
    {
        if ((uint)x >= (uint)PixelWidth || (uint)y >= Height)
        {
            throw new ArgumentOutOfRangeException(nameof(x), $"Pixel ({x},{y}) is outside the sprite.");
        }
    }
}

/// <summary>A named animation: a list of sprite or object indexes and a speed.</summary>
public sealed class SpriteAnimation
{
    public string Name { get; set; } = "anim";

    public List<int> Frames { get; set; } = [];

    /// <summary>True when the frames are objects of the sheet instead of single sprites.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool OfObjects { get; set; }

    /// <summary>Frames shown per second in the preview (the game decides its own speed).</summary>
    public int Fps { get; set; } = 8;
}

/// <summary>
/// One layer of a <see cref="SpriteObject"/>: a grid of sprites (row by row) drawn at an offset from the object's corner.
/// </summary>
public sealed class SpriteLayer
{
    /// <summary>Sprite indexes, Columns x Rows, row by row.</summary>
    public List<int> Sprites { get; set; } = [];

    /// <summary>Offset in hires pixels (overlays are often shifted by a pixel or two).</summary>
    public int OffsetX { get; set; }

    public int OffsetY { get; set; }
}

/// <summary>
/// A big object made of several sprites: panels side by side and below each other (such as 2x2 for 48x42 pixels), and
/// stacked layers on top of each other (such as a hires outline over a multicolor body for more colors).
/// Layers are listed front first: give them the lowest hardware sprite numbers, because lower sprites are drawn in front.
/// </summary>
public sealed class SpriteObject
{
    public const int MaxSide = 4;
    public const int MaxLayers = 4;

    public string Name { get; set; } = "object";

    public int Columns { get; set; } = 2;

    public int Rows { get; set; } = 2;

    /// <summary>Front layer first.</summary>
    public List<SpriteLayer> Layers { get; set; } = [];

    [JsonIgnore]
    public int SpriteCount => Columns * Rows * Layers.Count;

    /// <summary>Width and height in hires pixels, including layer offsets.</summary>
    [JsonIgnore]
    public (int Width, int Height) Size =>
        Layers.Count == 0 ? (Columns * Sprite.Width, Rows * Sprite.Height)
        : ((Columns * Sprite.Width) + Layers.Max(l => l.OffsetX) - Math.Min(0, Layers.Min(l => l.OffsetX)),
           (Rows * Sprite.Height) + Layers.Max(l => l.OffsetY) - Math.Min(0, Layers.Min(l => l.OffsetY)));

    /// <summary>The top-left corner of the drawing in object coordinates (negative when a layer is shifted up or left).</summary>
    [JsonIgnore]
    public (int X, int Y) Origin => Layers.Count == 0 ? (0, 0) : (Math.Min(0, Layers.Min(l => l.OffsetX)), Math.Min(0, Layers.Min(l => l.OffsetY)));

    /// <summary>
    /// The sprite and its pixel under a hires point (object coordinates) on a layer, or null outside it.
    /// Multicolor sprites return their double-wide pixel column.
    /// </summary>
    public (int Sprite, int X, int Y)? Locate(SpriteSheet sheet, int layer, int x, int y)
    {
        if (layer < 0 || layer >= Layers.Count)
        {
            return null;
        }

        var l = Layers[layer];
        x -= l.OffsetX;
        y -= l.OffsetY;
        if (x < 0 || y < 0 || x >= Columns * Sprite.Width || y >= Rows * Sprite.Height)
        {
            return null;
        }

        var cell = ((y / Sprite.Height) * Columns) + (x / Sprite.Width);
        if (cell >= l.Sprites.Count || l.Sprites[cell] < 0 || l.Sprites[cell] >= sheet.Sprites.Count)
        {
            return null;
        }

        var index = l.Sprites[cell];
        var px = x % Sprite.Width;
        return (index, sheet.Sprites[index].Multicolor ? px / 2 : px, y % Sprite.Height);
    }

    /// <summary>The C64 color seen at a hires point: the front-most layer with a set pixel, or null for background.</summary>
    public byte? ColorAt(SpriteSheet sheet, int x, int y, int onlyLayer = -1)
    {
        for (var layer = 0; layer < Layers.Count; layer++)
        {
            if (onlyLayer >= 0 && layer != onlyLayer)
            {
                continue;
            }

            if (Locate(sheet, layer, x, y) is { } hit)
            {
                var sprite = sheet.Sprites[hit.Sprite];
                var value = sprite.GetPixel(hit.X, hit.Y);
                if (value != 0)
                {
                    return SpriteSheet.ColorOf(sheet, sprite, value);
                }
            }
        }

        return null;
    }

    /// <summary>Points sprite indexes at their new places after sprites are removed or reordered (-1 = removed).</summary>
    public void Remap(Func<int, int> map)
    {
        foreach (var layer in Layers)
        {
            layer.Sprites = layer.Sprites.Select(map).ToList();
        }
    }
}

/// <summary>A <c>.sprites.json</c> asset: sprites that share the background and the two multicolor registers.</summary>
public sealed class SpriteSheet
{
    public const string Extension = ".sprites.json";

    public int FormatVersion { get; set; } = 1;

    /// <summary>$d021, used for the preview only.</summary>
    public byte BackgroundColor { get; set; } = 6;

    /// <summary>$d025.</summary>
    public byte MultiColor1 { get; set; } = 11;

    /// <summary>$d026.</summary>
    public byte MultiColor2 { get; set; } = 15;

    /// <summary>Where the sprite data goes, such as "$2000". Empty means wherever the generated include is imported (64-byte aligned).</summary>
    public string? Address { get; set; }

    public List<Sprite> Sprites { get; set; } = [];

    public List<SpriteAnimation> Animations { get; set; } = [];

    /// <summary>Objects made of several sprites (panels and stacked layers).</summary>
    public List<SpriteObject> Objects { get; set; } = [];

    /// <summary>The C64 color of a pixel value (0 is the background).</summary>
    public static byte ColorOf(SpriteSheet sheet, Sprite sprite, int value) => sprite.Multicolor
        ? value switch { 1 => sheet.MultiColor1, 2 => sprite.Color, 3 => sheet.MultiColor2, _ => sheet.BackgroundColor }
        : value != 0 ? sprite.Color : sheet.BackgroundColor;

    /// <summary>
    /// Adds an object with new, empty sprites: <paramref name="layers"/> layers of columns x rows, front layer first.
    /// <paramref name="multicolor"/> gives each layer's mode.
    /// </summary>
    public SpriteObject AddObject(string name, int columns, int rows, IReadOnlyList<bool> multicolor, IReadOnlyList<byte> colors)
    {
        columns = Math.Clamp(columns, 1, SpriteObject.MaxSide);
        rows = Math.Clamp(rows, 1, SpriteObject.MaxSide);
        var obj = new SpriteObject { Name = name, Columns = columns, Rows = rows };
        for (var l = 0; l < Math.Clamp(multicolor.Count, 1, SpriteObject.MaxLayers); l++)
        {
            var layer = new SpriteLayer();
            for (var r = 0; r < rows; r++)
            {
                for (var c = 0; c < columns; c++)
                {
                    var suffix = multicolor.Count > 1 ? $"_l{l + 1}" : string.Empty;
                    layer.Sprites.Add(Sprites.Count);
                    Sprites.Add(new Sprite
                    {
                        Name = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{name}{suffix}_{r}_{c}"),
                        Multicolor = multicolor[l],
                        Color = colors[Math.Min(l, colors.Count - 1)],
                    });
                }
            }

            obj.Layers.Add(layer);
        }

        Objects.Add(obj);
        return obj;
    }

    /// <summary>Adds a layer of new, empty sprites behind the object's other layers. Returns false at <see cref="SpriteObject.MaxLayers"/>.</summary>
    public bool AddLayer(SpriteObject obj, bool multicolor, byte color)
    {
        if (obj.Layers.Count >= SpriteObject.MaxLayers)
        {
            return false;
        }

        var layer = new SpriteLayer();
        var number = obj.Layers.Count + 1;
        for (var r = 0; r < obj.Rows; r++)
        {
            for (var c = 0; c < obj.Columns; c++)
            {
                layer.Sprites.Add(Sprites.Count);
                Sprites.Add(new Sprite
                {
                    Name = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{obj.Name}_l{number}_{r}_{c}"),
                    Multicolor = multicolor,
                    Color = color,
                });
            }
        }

        obj.Layers.Add(layer);
        return true;
    }

    /// <summary>Removes a layer and its sprites. The last layer of an object stays.</summary>
    public bool RemoveLayer(SpriteObject obj, int layer)
    {
        if (obj.Layers.Count <= 1 || layer < 0 || layer >= obj.Layers.Count)
        {
            return false;
        }

        var sprites = obj.Layers[layer].Sprites.Where(i => i >= 0).ToList();
        obj.Layers.RemoveAt(layer);
        if (sprites.Count >= Sprites.Count)
        {
            sprites.Remove(sprites.Min());
        }

        RemoveSprites(sprites);
        return true;
    }

    /// <summary>Copies an object and its sprites (for the next animation frame of a big object).</summary>
    public SpriteObject CopyObject(SpriteObject source, string name)
    {
        var copy = new SpriteObject { Name = name, Columns = source.Columns, Rows = source.Rows };
        foreach (var layer in source.Layers)
        {
            var newLayer = new SpriteLayer { OffsetX = layer.OffsetX, OffsetY = layer.OffsetY };
            foreach (var index in layer.Sprites)
            {
                if (index < 0 || index >= Sprites.Count)
                {
                    newLayer.Sprites.Add(-1);
                    continue;
                }

                var sprite = Sprites[index].Clone();
                sprite.Name = name + sprite.Name[(sprite.Name.StartsWith(source.Name, StringComparison.Ordinal) ? source.Name.Length : 0)..];
                newLayer.Sprites.Add(Sprites.Count);
                Sprites.Add(sprite);
            }

            copy.Layers.Add(newLayer);
        }

        Objects.Add(copy);
        return copy;
    }

    /// <summary>Removes an object with its sprites, except the last sprite of the sheet, and takes it out of animations.</summary>
    public void RemoveObject(int index)
    {
        var sprites = Objects[index].Layers.SelectMany(l => l.Sprites).Where(i => i >= 0).ToHashSet();
        if (sprites.Count >= Sprites.Count)
        {
            sprites.Remove(sprites.Min());
        }

        Objects.RemoveAt(index);
        foreach (var anim in Animations.Where(a => a.OfObjects))
        {
            anim.Frames = anim.Frames.Where(f => f != index).Select(f => f > index ? f - 1 : f).ToList();
        }

        RemoveSprites(sprites);
    }

    /// <summary>Removes sprites, fixing animations and objects that point at later sprites.</summary>
    public void RemoveSprites(IEnumerable<int> indexes)
    {
        var remove = indexes.Where(i => i >= 0 && i < Sprites.Count).ToHashSet();
        var map = new int[Sprites.Count];
        var next = 0;
        for (var i = 0; i < Sprites.Count; i++)
        {
            map[i] = remove.Contains(i) ? -1 : next++;
        }

        Sprites = Sprites.Where((_, i) => !remove.Contains(i)).ToList();
        int Map(int i) => i >= 0 && i < map.Length ? map[i] : -1;
        foreach (var anim in Animations.Where(a => !a.OfObjects))
        {
            anim.Frames = anim.Frames.Select(Map).Where(f => f >= 0).ToList();
        }

        foreach (var obj in Objects)
        {
            obj.Remap(Map);
        }
    }

    /// <summary>Swaps two sprites, fixing animations and objects.</summary>
    public void SwapSprites(int a, int b)
    {
        (Sprites[a], Sprites[b]) = (Sprites[b], Sprites[a]);
        int Map(int f) => f == a ? b : f == b ? a : f;
        foreach (var anim in Animations.Where(a => !a.OfObjects))
        {
            anim.Frames = anim.Frames.Select(Map).ToList();
        }

        foreach (var obj in Objects)
        {
            obj.Remap(Map);
        }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
    };

    public static SpriteSheet CreateDefault() => new() { Sprites = [new Sprite { Name = "frame0" }] };

    public static SpriteSheet Load(string path) => FromJson(File.ReadAllText(path));

    public static SpriteSheet FromJson(string json)
    {
        var sheet = JsonSerializer.Deserialize<SpriteSheet>(json, JsonOptions) ?? throw new InvalidDataException("Empty sprite file.");
        sheet.Objects ??= [];
        foreach (var obj in sheet.Objects)
        {
            obj.Columns = Math.Clamp(obj.Columns, 1, SpriteObject.MaxSide);
            obj.Rows = Math.Clamp(obj.Rows, 1, SpriteObject.MaxSide);
            obj.Layers = (obj.Layers ?? []).Where(l => l is not null).Take(SpriteObject.MaxLayers).ToList();
            foreach (var layer in obj.Layers)
            {
                layer.Sprites = (layer.Sprites ?? []).Select(i => i >= 0 && i < sheet.Sprites.Count ? i : -1).ToList();
                while (layer.Sprites.Count < obj.Columns * obj.Rows)
                {
                    layer.Sprites.Add(-1);
                }

                layer.OffsetX = Math.Clamp(layer.OffsetX, -Sprite.Width, Sprite.Width);
                layer.OffsetY = Math.Clamp(layer.OffsetY, -Sprite.Height, Sprite.Height);
            }
        }

        foreach (var sprite in sheet.Sprites)
        {
            if (sprite.Data.Length != Sprite.DataSize)
            {
                var data = new byte[Sprite.DataSize];
                Array.Copy(sprite.Data, data, Math.Min(data.Length, sprite.Data.Length));
                sprite.Data = data;
            }
        }

        return sheet;
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public void Save(string path) => File.WriteAllText(path, ToJson());
}
