using System.Text.Json;
using System.Text.Json.Serialization;

namespace KickStudio.Core.Assets;

public enum BitmapMode
{
    /// <summary>320x200, 2 colours per 8x8 cell, both from screen RAM.</summary>
    Hires,

    /// <summary>160x200 double-wide pixels, 3 colours per 4x8 cell (screen RAM and colour RAM) plus the shared background.</summary>
    Multicolor,

    /// <summary>
    /// Multicolour FLI: a new screen RAM every raster line, so 2 colours per 4x1 strip, plus colour RAM per 4x8 cell and
    /// the shared background. The leftmost 3 columns can't be used (the FLI bug).
    /// </summary>
    Fli,

    /// <summary>Hires FLI (AFLI): 2 colours per 8x1 strip from 8 screens. The leftmost 3 columns can't be used.</summary>
    Afli,
}

/// <summary>Which machine the FLI display routine is timed for: PAL has 63 cycles per raster line, NTSC 65.</summary>
public enum VideoTiming
{
    /// <summary>Detect PAL or NTSC when the routine starts (costs two extra pages of tables).</summary>
    Auto,
    Pal,
    Ntsc,
}

/// <summary>
/// A <c>.bitmap.json</c> asset: a full-screen VIC-II bitmap in the exact C64 layout: 8000 bitmap bytes, 1000 screen RAM bytes
/// (two colours per cell, high nibble first) and, for multicolour, 1000 colour RAM bytes.
/// </summary>
public sealed class C64Bitmap
{
    public const string Extension = ".bitmap.json";
    public const int Columns = 40;
    public const int Rows = 25;
    public const int Cells = Columns * Rows;
    public const int BitmapSize = 8000;
    public const int KoalaSize = 10003;
    public const int ArtStudioSize = 9009;

    public int FormatVersion { get; set; } = 1;

    public BitmapMode Mode { get; set; } = BitmapMode.Multicolor;

    /// <summary>$d020.</summary>
    public byte BorderColor { get; set; }

    /// <summary>$d021: the shared background of a multicolour bitmap (bit pair 00). Not used by hires bitmaps.</summary>
    public byte BackgroundColor { get; set; }

    /// <summary>
    /// Where the bitmap goes: $2000, $6000, $a000 or $e000. Empty means $6000 (VIC bank 1), which leaves bank 0 free for the
    /// normal text screen, charsets and sprites.
    /// </summary>
    public string? Address { get; set; }

    /// <summary>FLI and AFLI: the machine the display routine is timed for.</summary>
    public VideoTiming Timing { get; set; } = VideoTiming.Auto;

    /// <summary>8 bytes per cell, cells row by row, like the VIC-II reads them.</summary>
    public byte[] Bitmap { get; set; } = new byte[BitmapSize];

    /// <summary>Screen RAM: hires bit 1 is the high nibble, bit 0 the low; multicolour 01 is the high nibble, 10 the low.</summary>
    public byte[] Screen { get; set; } = new byte[Cells];

    /// <summary>Colour RAM: multicolour bit pair 11 (low nibble).</summary>
    public byte[] ColorRam { get; set; } = new byte[Cells];

    /// <summary>FLI and AFLI: 8 screens of 1000 bytes; screen n holds the colours of line n of every cell.</summary>
    public byte[]? FliScreens { get; set; }

    /// <summary>The leftmost columns the FLI bug spoils: the VIC-II shows light grey there instead of screen colours.</summary>
    public const int FliBugColumns = 3;

    /// <summary>The VIC-II can't force a badline below raster $f7, so FLI lines 197-199 reuse the colours of line 196.</summary>
    public const int FliLastLine = 196;

    [JsonIgnore]
    public bool IsFli => Mode is BitmapMode.Fli or BitmapMode.Afli;

    /// <summary>Double-wide pixels with bit pairs: multicolour and FLI.</summary>
    [JsonIgnore]
    public bool IsMulticolorLayout => Mode is BitmapMode.Multicolor or BitmapMode.Fli;

    [JsonIgnore]
    public int Width => IsMulticolorLayout ? 160 : 320;

    [JsonIgnore]
    public int Height => 200;

    /// <summary>Pixels per cell across: 8 in hires, 4 in multicolour.</summary>
    [JsonIgnore]
    public int CellWidth => IsMulticolorLayout ? 4 : 8;

    /// <summary>Colour slots per cell: hires 0-1, multicolour 0-3 (0 is the shared background).</summary>
    [JsonIgnore]
    public int SlotCount => IsMulticolorLayout ? 4 : 2;

    public static C64Bitmap CreateDefault(BitmapMode mode = BitmapMode.Multicolor)
    {
        var bitmap = new C64Bitmap { Mode = mode, BorderColor = 0, BackgroundColor = 0 };

        // Something to draw with: hires cells are white on black; multicolour cells offer white, light grey and grey.
        var hires = mode is BitmapMode.Hires or BitmapMode.Afli;
        Array.Fill(bitmap.Screen, hires ? (byte)0x10 : (byte)0x1f);
        Array.Fill(bitmap.ColorRam, (byte)12);
        if (bitmap.IsFli)
        {
            bitmap.FliScreens = new byte[8 * Cells];
            Array.Fill(bitmap.FliScreens, hires ? (byte)0x10 : (byte)0x1f);
        }

        return bitmap;
    }

    /// <summary>The FLI screen (0-7) that colours raster line <paramref name="y"/> of the picture.</summary>
    public static int FliScreenOf(int y) => Math.Min(y, FliLastLine) & 7;

    /// <summary>Whether pixel x sits in the FLI bug columns, where only the background (multicolour) shows correctly.</summary>
    public bool InFliBug(int x) => IsFli && x / CellWidth < FliBugColumns;

    public static int CellOf(int x, int y, BitmapMode mode) => ((y / 8) * Columns) + (x / (mode is BitmapMode.Multicolor or BitmapMode.Fli ? 4 : 8));

    public int CellOf(int x, int y) => CellOf(x, y, Mode);

    /// <summary>The slot (bit value) of pixel (x, y): hires 0-1, multicolour 0-3.</summary>
    public int GetSlot(int x, int y)
    {
        var b = Bitmap[(CellOf(x, y) * 8) + (y & 7)];
        return IsMulticolorLayout ? (b >> (6 - ((x & 3) * 2))) & 3 : (b >> (7 - (x & 7))) & 1;
    }

    public void SetSlot(int x, int y, int slot)
    {
        var i = (CellOf(x, y) * 8) + (y & 7);
        if (!IsMulticolorLayout)
        {
            var mask = 1 << (7 - (x & 7));
            Bitmap[i] = (byte)(slot != 0 ? Bitmap[i] | mask : Bitmap[i] & ~mask);
        }
        else
        {
            var shift = 6 - ((x & 3) * 2);
            Bitmap[i] = (byte)((Bitmap[i] & ~(3 << shift)) | ((slot & 3) << shift));
        }
    }

    /// <summary>The C64 colour that slot <paramref name="slot"/> shows in cell <paramref name="cell"/> (line 0 of the cell for FLI).</summary>
    public byte SlotColor(int cell, int slot) => SlotColor(cell, cell / Columns * 8, slot);

    /// <summary>The C64 colour that slot <paramref name="slot"/> shows in cell <paramref name="cell"/> on picture line <paramref name="y"/>.</summary>
    public byte SlotColor(int cell, int y, int slot)
    {
        var screen = ScreenByte(cell, y);
        if (!IsMulticolorLayout)
        {
            return (byte)(slot != 0 ? screen >> 4 : screen & 15);
        }

        return slot switch
        {
            1 => (byte)(screen >> 4),
            2 => (byte)(screen & 15),
            3 => (byte)(ColorRam[cell] & 15),
            _ => (byte)(BackgroundColor & 15),
        };
    }

    /// <summary>Sets the colour of a cell's slot. Slot 0 of a multicolour bitmap is the shared background, so it is left alone.</summary>
    public void SetSlotColor(int cell, int slot, byte colour) => SetSlotColor(cell, cell / Columns * 8, slot, colour);

    /// <summary>
    /// Sets the colour of a slot for the pixels of cell <paramref name="cell"/> that share line <paramref name="y"/>'s colours
    /// (the whole cell, except FLI screen colours, which belong to one line). Multicolour slot 0 is the shared background, so it is left alone.
    /// </summary>
    public void SetSlotColor(int cell, int y, int slot, byte colour)
    {
        colour &= 15;
        var (array, index) = ScreenLocation(cell, y);
        if (!IsMulticolorLayout)
        {
            array[index] = (byte)(slot != 0 ? (array[index] & 0x0f) | (colour << 4) : (array[index] & 0xf0) | colour);
            return;
        }

        switch (slot)
        {
            case 1: array[index] = (byte)((array[index] & 0x0f) | (colour << 4)); break;
            case 2: array[index] = (byte)((array[index] & 0xf0) | colour); break;
            case 3: ColorRam[cell] = colour; break;
        }
    }

    private byte ScreenByte(int cell, int y)
    {
        var (array, index) = ScreenLocation(cell, y);
        return array[index];
    }

    private (byte[] Array, int Index) ScreenLocation(int cell, int y) =>
        IsFli ? (FliScreens ??= NewFliScreens(), (FliScreenOf(y) * Cells) + cell) : (Screen, cell);

    private byte[] NewFliScreens()
    {
        var screens = new byte[8 * Cells];
        for (var n = 0; n < 8; n++)
        {
            Screen.CopyTo(screens, n * Cells);
        }

        return screens;
    }

    /// <summary>Whether a slot's colour is shared by the whole cell (true), or only by the lines that use the same FLI screen.</summary>
    public bool SlotIsCellWide(int slot) => !IsFli || (IsMulticolorLayout && slot is 0 or 3);

    /// <summary>
    /// The colour pixel (x, y) shows. In the FLI bug columns that is what the VIC-II shows: light grey,
    /// except multicolour background pixels.
    /// </summary>
    public byte GetColor(int x, int y)
    {
        var slot = GetSlot(x, y);
        if (InFliBug(x))
        {
            return IsMulticolorLayout && slot == 0 ? (byte)(BackgroundColor & 15) : (byte)15;
        }

        return SlotColor(CellOf(x, y), y, slot);
    }

    /// <summary>How many pixels of each slot a cell uses.</summary>
    public int[] SlotUse(int cell) => SlotUse(cell, cell / Columns * 8);

    /// <summary>
    /// How many pixels use each slot's colour as seen from line <paramref name="y"/>: cell-wide slots count the whole cell,
    /// FLI screen slots only the lines that share line y's screen.
    /// </summary>
    public int[] SlotUse(int cell, int y)
    {
        var use = new int[SlotCount];
        var cx = cell % Columns * CellWidth;
        var cy = cell / Columns * 8;
        var screen = FliScreenOf(y);
        for (var line = 0; line < 8; line++)
        {
            var sameScreen = !IsFli || FliScreenOf(cy + line) == screen;
            for (var x = 0; x < CellWidth; x++)
            {
                var s = GetSlot(cx + x, cy + line);
                if (sameScreen || SlotIsCellWide(s))
                {
                    use[s]++;
                }
            }
        }

        return use;
    }

    /// <summary>
    /// Paints pixel (x, y) in a C64 colour, the way C64 art tools handle colour clash: use a slot that already has the colour,
    /// else claim a slot no pixel in the cell uses, else recolour the cell's least-used slot (which changes those pixels too).
    /// Returns true if other pixels changed colour because of a clash.
    /// </summary>
    public bool Paint(int x, int y, byte colour, out bool changed)
    {
        colour &= 15;
        var cell = CellOf(x, y);
        changed = false;
        if (InFliBug(x))
        {
            return false;
        }

        var slot = FindSlot(cell, y, colour);
        var clash = false;
        if (slot < 0)
        {
            var use = SlotUse(cell, y);
            var current = GetSlot(x, y);
            var first = IsMulticolorLayout ? 1 : 0;

            // A slot only this pixel uses is free too.
            use[current]--;
            var best = -1;
            for (var s = first; s < SlotCount; s++)
            {
                if (best < 0 || use[s] < use[best])
                {
                    best = s;
                }
            }

            clash = use[best] > 0;
            slot = best;
            SetSlotColor(cell, y, slot, colour);
            changed = true;
        }

        if (GetSlot(x, y) != slot)
        {
            SetSlot(x, y, slot);
            changed = true;
        }

        return clash;
    }

    /// <summary>
    /// Whether (x, y) can show <paramref name="colour"/> without changing any of its cell's colours: the "lock cell colours"
    /// brush only paints there, so touching up a converted picture never recolours other pixels.
    /// </summary>
    public bool HasColourInCell(int x, int y, byte colour) => FindSlot(CellOf(x, y), y, (byte)(colour & 15)) >= 0;

    /// <summary>
    /// Paints (x, y) only if its cell already shows <paramref name="colour"/>. Returns false (and paints nothing) otherwise.
    /// </summary>
    public bool PaintLocked(int x, int y, byte colour, out bool changed)
    {
        changed = false;
        if (InFliBug(x) || !HasColourInCell(x, y, colour))
        {
            return false;
        }

        Paint(x, y, colour, out changed);
        return true;
    }

    /// <summary>The slot of a cell that shows <paramref name="colour"/>, or -1.</summary>
    public int FindSlot(int cell, byte colour) => FindSlot(cell, cell / Columns * 8, colour);

    /// <summary>The slot that shows <paramref name="colour"/> on line <paramref name="y"/> of a cell, or -1.</summary>
    public int FindSlot(int cell, int y, byte colour)
    {
        // Prefer the background in multicolour (it costs nothing), then the cell's own slots.
        for (var s = 0; s < SlotCount; s++)
        {
            if (SlotColor(cell, y, s) == colour)
            {
                return s;
            }
        }

        return -1;
    }

    /// <summary>Flood fills the 4-connected area of the same colour as (x, y). Returns the number of pixels painted.</summary>
    public int Fill(int x, int y, byte colour) => Fill(x, y, colour, false);

    /// <summary>
    /// Flood fills the 4-connected area of the same colour as (x, y). With <paramref name="locked"/>, pixels whose cell
    /// doesn't already show the colour are left alone (the fill still spreads through them). Returns the pixels painted.
    /// </summary>
    public int Fill(int x, int y, byte colour, bool locked)
    {
        var target = GetColor(x, y);
        if (target == (colour & 15))
        {
            return 0;
        }

        var seen = new bool[Width * Height];
        var stack = new Stack<(int X, int Y)>();
        stack.Push((x, y));
        var count = 0;
        while (stack.Count > 0)
        {
            var (px, py) = stack.Pop();
            if (px < 0 || py < 0 || px >= Width || py >= Height || seen[(py * Width) + px] || GetColor(px, py) != target)
            {
                continue;
            }

            seen[(py * Width) + px] = true;
            if (locked)
            {
                if (PaintLocked(px, py, colour, out _))
                {
                    count++;
                }
            }
            else
            {
                Paint(px, py, colour, out _);
                count++;
            }

            stack.Push((px + 1, py));
            stack.Push((px - 1, py));
            stack.Push((px, py + 1));
            stack.Push((px, py - 1));
        }

        return count;
    }

    /// <summary>Every pixel as a C64 colour, row by row, at the bitmap's own resolution.</summary>
    public byte[] Colors()
    {
        var result = new byte[Width * Height];
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                result[(y * Width) + x] = GetColor(x, y);
            }
        }

        return result;
    }

    /// <summary>Switches mode, keeping the picture as close as it can (every pixel is repainted through the clash rules).</summary>
    public void ChangeMode(BitmapMode mode)
    {
        if (mode == Mode)
        {
            return;
        }

        var old = Colors();
        var oldWidth = Width;
        Mode = mode;
        Array.Clear(Bitmap);

        // Start every cell from the background colour, so painting the old picture back claims slots as needed.
        Array.Fill(Screen, (byte)((BackgroundColor << 4) | BackgroundColor));
        Array.Fill(ColorRam, BackgroundColor);
        FliScreens = IsFli ? NewFliScreens() : null;

        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var sx = oldWidth == Width ? x : oldWidth > Width ? x * 2 : x / 2;
                Paint(x, y, old[(y * oldWidth) + Math.Min(sx, oldWidth - 1)], out _);
            }
        }
    }

    // ----- C64 file formats -----

    /// <summary>A Koala Painter file: load address $6000, bitmap, screen, colour RAM, background.</summary>
    public byte[] ToKoala()
    {
        var bytes = new byte[KoalaSize];
        bytes[1] = 0x60;
        Bitmap.CopyTo(bytes, 2);
        Screen.CopyTo(bytes, 2 + BitmapSize);
        ColorRam.CopyTo(bytes, 2 + BitmapSize + Cells);
        bytes[^1] = BackgroundColor;
        return bytes;
    }

    /// <summary>An Art Studio hires file: load address $2000, bitmap, screen, border, padding.</summary>
    public byte[] ToArtStudio()
    {
        var bytes = new byte[ArtStudioSize];
        bytes[1] = 0x20;
        Bitmap.CopyTo(bytes, 2);
        Screen.CopyTo(bytes, 2 + BitmapSize);
        bytes[2 + BitmapSize + Cells] = BorderColor;
        return bytes;
    }

    /// <summary>Reads a Koala (multicolour, 10001-10003 bytes) or Art Studio (hires, 9002-9009 bytes) file.</summary>
    public static C64Bitmap FromC64File(ReadOnlySpan<byte> bytes)
    {
        var bitmap = new C64Bitmap();
        if (bytes.Length is KoalaSize or KoalaSize - 2)
        {
            var data = bytes.Length == KoalaSize ? bytes[2..] : bytes;
            bitmap.Mode = BitmapMode.Multicolor;
            data[..BitmapSize].CopyTo(bitmap.Bitmap);
            data.Slice(BitmapSize, Cells).CopyTo(bitmap.Screen);
            for (var i = 0; i < Cells; i++)
            {
                bitmap.ColorRam[i] = (byte)(data[BitmapSize + Cells + i] & 15);
            }

            bitmap.BackgroundColor = (byte)(data[BitmapSize + (2 * Cells)] & 15);
            return bitmap;
        }

        if (bytes.Length is >= 9002 and <= ArtStudioSize)
        {
            var data = bytes[2..];
            bitmap.Mode = BitmapMode.Hires;
            data[..BitmapSize].CopyTo(bitmap.Bitmap);
            data.Slice(BitmapSize, Cells).CopyTo(bitmap.Screen);
            if (data.Length > BitmapSize + Cells)
            {
                bitmap.BorderColor = (byte)(data[BitmapSize + Cells] & 15);
            }

            return bitmap;
        }

        throw new InvalidDataException($"Not a Koala ({KoalaSize} bytes) or Art Studio ({ArtStudioSize} bytes) picture: this file has {bytes.Length} bytes.");
    }

    public const ushort DefaultAddress = 0x6000;

    /// <summary>The bitmap's address, or $6000. Only $2000, $6000, $a000 and $e000 work: the VIC-II needs it 8 KB aligned, clear of the char ROM shadow and zero page.</summary>
    public static bool TryParseBitmapAddress(string? text, out ushort address)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            address = DefaultAddress;
            return true;
        }

        return AssetNames.TryParseAddress(text, out address) && (address & 0x1fff) == 0 && (address & 0x2000) != 0;
    }

    // ----- Files -----

    private void Normalize()
    {
        Bitmap = Fit(Bitmap, BitmapSize);
        Screen = Fit(Screen, Cells);
        ColorRam = Fit(ColorRam, Cells);
        FliScreens = IsFli ? (FliScreens is null ? NewFliScreens() : Fit(FliScreens, 8 * Cells)) : null;
        BorderColor &= 15;
        BackgroundColor &= 15;
    }

    private static byte[] Fit(byte[]? source, int length)
    {
        if (source is not null && source.Length == length)
        {
            return source;
        }

        var result = new byte[length];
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

    public static C64Bitmap Load(string path) => FromJson(File.ReadAllText(path));

    public static C64Bitmap FromJson(string json)
    {
        var bitmap = JsonSerializer.Deserialize<C64Bitmap>(json, JsonOptions) ?? throw new InvalidDataException("Empty bitmap file.");
        bitmap.Normalize();
        return bitmap;
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public void Save(string path) => File.WriteAllText(path, ToJson());

    public C64Bitmap Clone() => FromJson(ToJson());
}
