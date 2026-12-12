using System.Text.Json;
using System.Text.Json.Serialization;

namespace KickStudio.Core.Assets;

public enum CharSetMode
{
    /// <summary>8x8, one colour per char from colour RAM.</summary>
    Hires,

    /// <summary>Chars whose colour RAM value is 8-15 show as 4x8 double-wide pixels with 4 colours.</summary>
    Multicolor,

    /// <summary>Extended colour mode: 64 chars, each screen cell picks one of 4 backgrounds.</summary>
    Ecm,
}

/// <summary>A <c>.charset.json</c> asset: up to 256 chars of 8 bytes, plus a colour RAM value per char.</summary>
public sealed class CharSet
{
    public const string Extension = ".charset.json";
    public const int BytesPerChar = 8;

    public int FormatVersion { get; set; } = 1;

    public CharSetMode Mode { get; set; } = CharSetMode.Hires;

    /// <summary>$d021.</summary>
    public byte BackgroundColor { get; set; } = 6;

    /// <summary>$d022: multicolour 1, or ECM background 1.</summary>
    public byte MultiColor1 { get; set; } = 11;

    /// <summary>$d023: multicolour 2, or ECM background 2.</summary>
    public byte MultiColor2 { get; set; } = 12;

    /// <summary>$d024: ECM background 3.</summary>
    public byte Background3 { get; set; } = 15;

    /// <summary>Where the charset goes, such as "$3000" (must be 2 KB aligned). Empty means 2 KB aligned wherever assets.asm is imported.</summary>
    public string? Address { get; set; }

    /// <summary>8 bytes per char.</summary>
    public byte[] Data { get; set; } = new byte[256 * BytesPerChar];

    /// <summary>The colour RAM value for each char (0-15). In multicolour mode 8-15 makes the char multicolour.</summary>
    [JsonConverter(typeof(ByteArrayAsNumbersConverter))]
    public byte[] Colors { get; set; } = Enumerable.Repeat((byte)14, 256).ToArray();

    [JsonIgnore]
    public int Count => Data.Length / BytesPerChar;

    /// <summary>The most chars the mode can show: 64 in ECM, 256 otherwise.</summary>
    [JsonIgnore]
    public int MaxChars => Mode == CharSetMode.Ecm ? 64 : 256;

    public bool IsMulticolorChar(int index) => Mode == CharSetMode.Multicolor && (Colors[index] & 8) != 0;

    public int PixelWidth(int index) => IsMulticolorChar(index) ? 4 : 8;

    /// <summary>
    /// Pixel value. Hires: 0 background, 1 char colour. Multicolour char (bit pairs): 0 $d021, 1 $d022, 2 $d023, 3 colour RAM (low 3 bits).
    /// </summary>
    public int GetPixel(int index, int x, int y)
    {
        var b = Data[(index * BytesPerChar) + y];
        return IsMulticolorChar(index) ? (b >> (6 - (x * 2))) & 3 : (b >> (7 - x)) & 1;
    }

    public void SetPixel(int index, int x, int y, int value)
    {
        var offset = (index * BytesPerChar) + y;
        if (IsMulticolorChar(index))
        {
            var shift = 6 - (x * 2);
            Data[offset] = (byte)((Data[offset] & ~(3 << shift)) | ((value & 3) << shift));
        }
        else
        {
            var mask = 1 << (7 - x);
            Data[offset] = (byte)(value != 0 ? Data[offset] | mask : Data[offset] & ~mask);
        }
    }

    /// <summary>
    /// The C64 colour of hires pixel (x, y), 0-7, of a screen cell holding <paramref name="screenCode"/> with colour RAM
    /// <paramref name="colorRam"/>, the way the VIC-II shows it in this charset's mode.
    /// </summary>
    public byte ScreenPixel(int screenCode, byte colorRam, int x, int y)
    {
        var ch = screenCode & 255;
        var background = 0;
        if (Mode == CharSetMode.Ecm)
        {
            ch &= 63;
            background = (screenCode >> 6) & 3;
        }

        var b = ch < Count ? Data[(ch * BytesPerChar) + y] : (byte)0;
        if (Mode == CharSetMode.Multicolor && (colorRam & 8) != 0)
        {
            return ((b >> (6 - ((x / 2) * 2))) & 3) switch
            {
                1 => MultiColor1,
                2 => MultiColor2,
                3 => (byte)(colorRam & 7),
                _ => BackgroundColor,
            };
        }

        if (((b >> (7 - x)) & 1) != 0)
        {
            return (byte)(colorRam & 15);
        }

        return background switch
        {
            1 => MultiColor1,
            2 => MultiColor2,
            3 => Background3,
            _ => BackgroundColor,
        };
    }

    /// <summary>The C64 colour a pixel value shows as, for char <paramref name="index"/> on ECM background <paramref name="ecmBackground"/>.</summary>
    public byte ColourOf(int index, int value, int ecmBackground = 0)
    {
        if (IsMulticolorChar(index))
        {
            return value switch
            {
                1 => MultiColor1,
                2 => MultiColor2,
                3 => (byte)(Colors[index] & 7),
                _ => BackgroundColor,
            };
        }

        if (value != 0)
        {
            return (byte)(Colors[index] & 15);
        }

        return Mode == CharSetMode.Ecm
            ? (ecmBackground & 3) switch { 1 => MultiColor1, 2 => MultiColor2, 3 => Background3, _ => BackgroundColor }
            : BackgroundColor;
    }

    public byte[] GetChar(int index) => Data.AsSpan(index * BytesPerChar, BytesPerChar).ToArray();

    public void SetChar(int index, ReadOnlySpan<byte> bytes) => bytes[..BytesPerChar].CopyTo(Data.AsSpan(index * BytesPerChar));

    public void ClearChar(int index) => Data.AsSpan(index * BytesPerChar, BytesPerChar).Clear();

    public void InvertChar(int index)
    {
        for (var i = 0; i < BytesPerChar; i++)
        {
            Data[(index * BytesPerChar) + i] ^= 0xff;
        }
    }

    public void FlipHorizontal(int index) => Transform(index, (x, y, w) => (w - 1 - x, y));

    public void FlipVertical(int index) => Transform(index, (x, y, _) => (x, 7 - y));

    /// <summary>Moves pixels by (dx, dy) with wrap-around.</summary>
    public void Shift(int index, int dx, int dy) => Transform(index, (x, y, w) => ((((x - dx) % w) + w) % w, (((y - dy) % 8) + 8) % 8));

    /// <summary>Rotates a hires char 90 degrees clockwise (multicolour chars aren't square, so they are left alone).</summary>
    public void RotateClockwise(int index)
    {
        if (!IsMulticolorChar(index))
        {
            Transform(index, (x, y, _) => (y, 7 - x));
        }
    }

    /// <summary>Sets every pixel (x, y) to the old pixel at source(x, y).</summary>
    private void Transform(int index, Func<int, int, int, (int X, int Y)> source)
    {
        var w = PixelWidth(index);
        var old = new int[w, 8];
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < w; x++)
            {
                old[x, y] = GetPixel(index, x, y);
            }
        }

        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var (sx, sy) = source(x, y, w);
                SetPixel(index, x, y, old[sx, sy]);
            }
        }
    }

    /// <summary>Changes the number of chars, keeping existing data.</summary>
    public void Resize(int count)
    {
        count = Math.Clamp(count, 1, 256);
        var data = new byte[count * BytesPerChar];
        Array.Copy(Data, data, Math.Min(Data.Length, data.Length));
        var colors = Enumerable.Repeat((byte)14, count).ToArray();
        Array.Copy(Colors, colors, Math.Min(Colors.Length, colors.Length));
        Data = data;
        Colors = colors;
    }

    /// <summary>Copies raw charset bytes (such as a 2 KB .bin or the C64 character ROM) starting at char <paramref name="firstChar"/>.</summary>
    public int ImportBinary(ReadOnlySpan<byte> bytes, int firstChar = 0)
    {
        var chars = Math.Min(bytes.Length / BytesPerChar, Count - firstChar);
        if (chars <= 0)
        {
            return 0;
        }

        bytes[..(chars * BytesPerChar)].CopyTo(Data.AsSpan(firstChar * BytesPerChar));
        return chars;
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

    public static CharSet Load(string path) => FromJson(File.ReadAllText(path));

    public static CharSet FromJson(string json)
    {
        var set = JsonSerializer.Deserialize<CharSet>(json, JsonOptions) ?? throw new InvalidDataException("Empty charset file.");
        var count = Math.Clamp(set.Data.Length / BytesPerChar, 1, 256);
        if (set.Data.Length != count * BytesPerChar || set.Colors.Length != count)
        {
            var data = set.Data;
            var colors = set.Colors;
            set.Data = new byte[count * BytesPerChar];
            set.Colors = Enumerable.Repeat((byte)14, count).ToArray();
            Array.Copy(data, set.Data, Math.Min(data.Length, set.Data.Length));
            Array.Copy(colors, set.Colors, Math.Min(colors.Length, set.Colors.Length));
        }

        return set;
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public void Save(string path) => File.WriteAllText(path, ToJson());
}
