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

    /// <summary>Multicolour mode: 12x21 double-wide pixels with four values per pixel.</summary>
    public bool Multicolor { get; set; }

    /// <summary>The sprite's own colour ($d027-$d02e), 0-15.</summary>
    public byte Color { get; set; } = 1;

    /// <summary>The 63 data bytes, stored as base64 in JSON.</summary>
    public byte[] Data { get; set; } = new byte[DataSize];

    /// <summary>Pixel columns: 24 in hires, 12 in multicolour.</summary>
    [JsonIgnore]
    public int PixelWidth => Multicolor ? Width / 2 : Width;

    /// <summary>
    /// The value of a pixel. Hires: 0 transparent, 1 sprite colour.
    /// Multicolour (bit pairs): 0 transparent, 1 shared colour 1 ($d025), 2 sprite colour, 3 shared colour 2 ($d026).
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

    /// <summary>Mirrors the sprite left to right, keeping multicolour pixel pairs intact.</summary>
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

/// <summary>A named animation: a list of sprite indexes and a speed.</summary>
public sealed class SpriteAnimation
{
    public string Name { get; set; } = "anim";

    public List<int> Frames { get; set; } = [];

    /// <summary>Frames shown per second in the preview (the game decides its own speed).</summary>
    public int Fps { get; set; } = 8;
}

/// <summary>A <c>.sprites.json</c> asset: sprites that share the background and the two multicolour registers.</summary>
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
