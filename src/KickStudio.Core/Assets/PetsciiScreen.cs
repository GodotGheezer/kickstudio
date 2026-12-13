using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace KickStudio.Core.Assets;

/// <summary>Which half of the C64 character ROM a screen uses when it has no charset of its own.</summary>
public enum RomCharset
{
    /// <summary>Upper case and graphics: the power-on font ($d018 = $15).</summary>
    Upper,

    /// <summary>Lower and upper case ($d018 = $17).</summary>
    Lower,
}

/// <summary>
/// A <c>.screen.json</c> asset: a PETSCII screen (normally 40x25) of screen codes and colour RAM values,
/// plus border and background colours.
/// </summary>
public sealed partial class PetsciiScreen
{
    public const string Extension = ".screen.json";
    public const int MaxSide = 256;
    public const int DefaultWidth = 40;
    public const int DefaultHeight = 25;

    public int FormatVersion { get; set; } = 1;

    /// <summary>The charset the screen is drawn with, relative to this file. Empty uses the ROM font.</summary>
    public string? Charset { get; set; }

    /// <summary>Which ROM font to use when <see cref="Charset"/> is empty.</summary>
    public RomCharset RomFont { get; set; } = RomCharset.Upper;

    /// <summary>$d020.</summary>
    public byte BorderColor { get; set; } = 14;

    /// <summary>$d021. A custom charset's own background is ignored in favour of this.</summary>
    public byte BackgroundColor { get; set; } = 6;

    /// <summary>Where the screen and colour data go, such as "$4000". Empty means wherever assets.asm is imported.</summary>
    public string? Address { get; set; }

    public int Width { get; set; } = DefaultWidth;

    public int Height { get; set; } = DefaultHeight;

    /// <summary>Screen codes, row by row.</summary>
    [JsonConverter(typeof(ByteArrayAsNumbersConverter))]
    public byte[] Chars { get; set; } = [];

    /// <summary>Colour RAM values (0-15), row by row.</summary>
    [JsonConverter(typeof(ByteArrayAsNumbersConverter))]
    public byte[] Colors { get; set; } = [];

    public static PetsciiScreen CreateDefault(string? charset = null)
    {
        var screen = new PetsciiScreen { Charset = charset };
        screen.Normalize();
        return screen;
    }

    public bool Contains(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height;

    public byte GetChar(int x, int y) => Chars[(y * Width) + x];

    public byte GetColor(int x, int y) => Colors[(y * Width) + x];

    /// <summary>Sets a cell. A null char or colour leaves that part alone. Returns whether anything changed.</summary>
    public bool Set(int x, int y, byte? code, byte? colour)
    {
        if (!Contains(x, y))
        {
            return false;
        }

        var i = (y * Width) + x;
        var changed = false;
        if (code is { } c && Chars[i] != c)
        {
            Chars[i] = c;
            changed = true;
        }

        if (colour is { } k && Colors[i] != (k & 15))
        {
            Colors[i] = (byte)(k & 15);
            changed = true;
        }

        return changed;
    }

    public void Clear(byte code = 32, byte colour = 14)
    {
        Array.Fill(Chars, code);
        Array.Fill(Colors, (byte)(colour & 15));
    }

    /// <summary>Changes the size, keeping the top-left part. New cells are spaces in light blue.</summary>
    public void Resize(int width, int height)
    {
        width = Math.Clamp(width, 1, MaxSide);
        height = Math.Clamp(height, 1, MaxSide);
        var chars = new byte[width * height];
        var colors = new byte[width * height];
        Array.Fill(chars, (byte)32);
        Array.Fill(colors, (byte)14);
        for (var y = 0; y < Math.Min(height, Height); y++)
        {
            for (var x = 0; x < Math.Min(width, Width); x++)
            {
                chars[(y * width) + x] = Chars[(y * Width) + x];
                colors[(y * width) + x] = Colors[(y * Width) + x];
            }
        }

        Chars = chars;
        Colors = colors;
        Width = width;
        Height = height;
    }

    /// <summary>Flood fills the 4-connected area with the same char and colour as (x, y). Null parts are kept.</summary>
    public int Fill(int x, int y, byte? code, byte? colour)
    {
        if (!Contains(x, y))
        {
            return 0;
        }

        var targetChar = GetChar(x, y);
        var targetColour = GetColor(x, y);
        if ((code ?? targetChar) == targetChar && ((colour ?? targetColour) & 15) == targetColour)
        {
            return 0;
        }

        var filled = 0;
        var stack = new Stack<(int X, int Y)>();
        stack.Push((x, y));
        while (stack.Count > 0)
        {
            var (cx, cy) = stack.Pop();
            if (!Contains(cx, cy) || GetChar(cx, cy) != targetChar || GetColor(cx, cy) != targetColour)
            {
                continue;
            }

            Set(cx, cy, code, colour);
            filled++;
            stack.Push((cx + 1, cy));
            stack.Push((cx - 1, cy));
            stack.Push((cx, cy + 1));
            stack.Push((cx, cy - 1));
        }

        return filled;
    }

    /// <summary>Draws a straight line of cells from (x0, y0) to (x1, y1).</summary>
    public void Line(int x0, int y0, int x1, int y1, byte? code, byte? colour)
    {
        var dx = Math.Abs(x1 - x0);
        var dy = -Math.Abs(y1 - y0);
        var sx = x0 < x1 ? 1 : -1;
        var sy = y0 < y1 ? 1 : -1;
        var err = dx + dy;
        while (true)
        {
            Set(x0, y0, code, colour);
            if (x0 == x1 && y0 == y1)
            {
                return;
            }

            var e2 = 2 * err;
            if (e2 >= dy)
            {
                err += dy;
                x0 += sx;
            }

            if (e2 <= dx)
            {
                err += dx;
                y0 += sy;
            }
        }
    }

    /// <summary>Draws a rectangle between two corners, outlined or filled.</summary>
    public void Box(int x0, int y0, int x1, int y1, byte? code, byte? colour, bool filled)
    {
        var (left, right) = (Math.Min(x0, x1), Math.Max(x0, x1));
        var (top, bottom) = (Math.Min(y0, y1), Math.Max(y0, y1));
        for (var y = top; y <= bottom; y++)
        {
            for (var x = left; x <= right; x++)
            {
                if (filled || y == top || y == bottom || x == left || x == right)
                {
                    Set(x, y, code, colour);
                }
            }
        }
    }

    /// <summary>Copies a rectangle of cells as a new screen.</summary>
    public PetsciiScreen Copy(int x0, int y0, int x1, int y1)
    {
        var (left, right) = (Math.Clamp(Math.Min(x0, x1), 0, Width - 1), Math.Clamp(Math.Max(x0, x1), 0, Width - 1));
        var (top, bottom) = (Math.Clamp(Math.Min(y0, y1), 0, Height - 1), Math.Clamp(Math.Max(y0, y1), 0, Height - 1));
        var part = new PetsciiScreen { Width = right - left + 1, Height = bottom - top + 1 };
        part.Chars = new byte[part.Width * part.Height];
        part.Colors = new byte[part.Width * part.Height];
        for (var y = 0; y < part.Height; y++)
        {
            for (var x = 0; x < part.Width; x++)
            {
                part.Chars[(y * part.Width) + x] = GetChar(left + x, top + y);
                part.Colors[(y * part.Width) + x] = GetColor(left + x, top + y);
            }
        }

        return part;
    }

    /// <summary>Pastes <paramref name="part"/> with its top-left cell at (x, y), clipped to the screen.</summary>
    public void Paste(PetsciiScreen part, int x, int y)
    {
        for (var py = 0; py < part.Height; py++)
        {
            for (var px = 0; px < part.Width; px++)
            {
                Set(x + px, y + py, part.GetChar(px, py), part.GetColor(px, py));
            }
        }
    }

    /// <summary>Moves every cell by (dx, dy), wrapping around the edges.</summary>
    public void Scroll(int dx, int dy)
    {
        var chars = new byte[Chars.Length];
        var colors = new byte[Colors.Length];
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var tx = (((x + dx) % Width) + Width) % Width;
                var ty = (((y + dy) % Height) + Height) % Height;
                chars[(ty * Width) + tx] = Chars[(y * Width) + x];
                colors[(ty * Width) + tx] = Colors[(y * Width) + x];
            }
        }

        Chars = chars;
        Colors = colors;
    }

    /// <summary>
    /// The screen code a typed character gives, or null if it has none. With the upper case font, letters are the
    /// upper case letters (1-26); with the lower case font, a-z are 1-26 and A-Z are 65-90.
    /// </summary>
    public static byte? ScreenCode(char c, bool lowerCaseFont) => c switch
    {
        >= 'a' and <= 'z' => (byte)(c - 'a' + 1),
        >= 'A' and <= 'Z' => (byte)(c - 'A' + (lowerCaseFont ? 65 : 1)),
        '@' => 0,
        '[' => 27,
        '£' => 28,
        ']' => 29,
        '^' or '↑' => 30,
        '←' => 31,
        >= ' ' and <= '?' => (byte)c,
        _ => null,
    };

    /// <summary>Total bytes the export takes: screen codes plus colour RAM.</summary>
    [JsonIgnore]
    public int ByteCount => Width * Height * 2;

    // ----- Import -----

    /// <summary>
    /// Reads a Marq's PETSCII editor ".c" export (border, background, then screen codes and colours), or raw bytes:
    /// 1000 screen codes, optionally followed by 1000 colours (a 2000-byte dump), as a 40x25 screen.
    /// </summary>
    public static PetsciiScreen Import(string path)
    {
        var bytes = File.ReadAllBytes(path);
        return path.EndsWith(".c", StringComparison.OrdinalIgnoreCase) ? FromPetsciiC(File.ReadAllText(path)) : FromRaw(bytes);
    }

    public static PetsciiScreen FromRaw(ReadOnlySpan<byte> bytes)
    {
        // A .prg starts with a 2-byte load address; 1002 or 2002 bytes is a screen saved as a program.
        if (bytes.Length is 1002 or 2002)
        {
            bytes = bytes[2..];
        }

        if (bytes.Length < 1000)
        {
            throw new InvalidDataException($"A raw screen needs at least 1000 bytes (40x25 screen codes); this file has {bytes.Length}.");
        }

        var screen = CreateDefault();
        bytes[..1000].CopyTo(screen.Chars);
        if (bytes.Length >= 2000)
        {
            for (var i = 0; i < 1000; i++)
            {
                screen.Colors[i] = (byte)(bytes[1000 + i] & 15);
            }
        }

        return screen;
    }

    /// <summary>Parses the first frame of a PETSCII editor .c file: { border, background, 1000 chars, 1000 colours }.</summary>
    public static PetsciiScreen FromPetsciiC(string text)
    {
        var open = text.IndexOf('{');
        var close = open < 0 ? -1 : text.IndexOf('}', open);
        if (open < 0 || close < 0)
        {
            throw new InvalidDataException("This .c file has no { ... } array of screen data.");
        }

        var body = CommentPattern().Replace(text[(open + 1)..close], " ");
        var numbers = NumberPattern().Matches(body)
            .Select(m => m.Value.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? int.Parse(m.Value[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                : int.Parse(m.Value, CultureInfo.InvariantCulture))
            .ToList();
        if (numbers.Count < 2002)
        {
            throw new InvalidDataException($"A PETSCII .c screen has 2002 numbers (border, background, 1000 chars, 1000 colours); this one has {numbers.Count}.");
        }

        var screen = CreateDefault();
        screen.BorderColor = (byte)(numbers[0] & 15);
        screen.BackgroundColor = (byte)(numbers[1] & 15);
        for (var i = 0; i < 1000; i++)
        {
            screen.Chars[i] = (byte)numbers[2 + i];
            screen.Colors[i] = (byte)(numbers[1002 + i] & 15);
        }

        return screen;
    }

    [GeneratedRegex(@"//[^\n]*|/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex CommentPattern();

    [GeneratedRegex(@"0[xX][0-9a-fA-F]+|\d+")]
    private static partial Regex NumberPattern();

    // ----- Files -----

    /// <summary>Repairs sizes after loading a hand-edited file.</summary>
    private void Normalize()
    {
        Width = Math.Clamp(Width, 1, MaxSide);
        Height = Math.Clamp(Height, 1, MaxSide);
        BorderColor &= 15;
        BackgroundColor &= 15;
        Chars = Fit(Chars, Width * Height, 32);
        Colors = Fit(Colors, Width * Height, 14);
        for (var i = 0; i < Colors.Length; i++)
        {
            Colors[i] &= 15;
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

    public static PetsciiScreen Load(string path) => FromJson(File.ReadAllText(path));

    public static PetsciiScreen FromJson(string json)
    {
        var screen = JsonSerializer.Deserialize<PetsciiScreen>(json, JsonOptions) ?? throw new InvalidDataException("Empty screen file.");
        screen.Normalize();
        return screen;
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public void Save(string path) => File.WriteAllText(path, ToJson());

    /// <summary>The charset file this screen uses, as a full path, or null for the ROM font.</summary>
    public string? CharsetPath(string screenPath) => string.IsNullOrWhiteSpace(Charset)
        ? null
        : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(screenPath)) ?? string.Empty, Charset));
}
