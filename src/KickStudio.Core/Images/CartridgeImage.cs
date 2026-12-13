using System.Text;
using KickStudio.Core.Projects;

namespace KickStudio.Core.Images;

/// <summary>Writes VICE .crt cartridge files.</summary>
public static class CartridgeImage
{
    private const int Bank8K = 0x2000;

    /// <summary>The hardware id in the CRT header and the EXROM/GAME lines at power on (0 = active).</summary>
    public static (int Id, byte Exrom, byte Game) Hardware(CartridgeType type, int size = 0) => type switch
    {
        CartridgeType.Normal8K => (0, 0, 1),
        CartridgeType.Normal16K => (0, 0, 0),
        CartridgeType.Ultimax => (0, 1, 0),
        CartridgeType.Ocean => (5, 0, size == 512 * 1024 ? (byte)1 : (byte)0),
        CartridgeType.MagicDesk => (19, 0, 1),
        CartridgeType.EasyFlash => (32, 1, 0),
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    /// <summary>
    /// Makes a cartridge from a program. Normal, Ocean and Magic Desk programs load at $8000; bank n of a banked
    /// cartridge is the 8K at $8000 + n * $2000 of the program (assemble each bank with <c>.pseudopc $8000</c>).
    /// Ultimax programs load at $e000 (8K) or at $8000 with the ROMH part at $e000.
    /// Bigger images (more than 32K of banks, or EasyFlash) come from a raw binary: see <see cref="FromBinary"/>.
    /// </summary>
    public static byte[] FromProgram(CartridgeType type, byte[] prg, string name)
    {
        if (prg.Length < 3)
        {
            throw new InvalidDataException("The program is empty.");
        }

        var load = prg[0] | (prg[1] << 8);
        var body = prg[2..];
        string Where(int expected) => $"A {Describe(type)} cartridge program must start at ${expected:x4}, but this one starts at ${load:x4}. Put \"* = ${expected:x4}\" before your code (and no BasicUpstart).";
        switch (type)
        {
            case CartridgeType.Ultimax when load >= 0xe000:
                return Build(type, name, [(0, 0xe000, Place(body, load - 0xe000, Bank8K))]);
            case CartridgeType.Ultimax when load == 0x8000:
                {
                    var full = Place(body, 0, 0x8000);
                    return Build(type, name, [(0, 0x8000, full[..Bank8K]), (0, 0xe000, full[0x6000..0x8000])]);
                }

            case CartridgeType.Ultimax:
                throw new InvalidDataException($"An Ultimax cartridge program must start at $e000 (or $8000 for 16K), but this one starts at ${load:x4}.");
            default:
                if (load != 0x8000)
                {
                    throw new InvalidDataException(Where(0x8000));
                }

                return FromBinary(type, body, name);
        }
    }

    /// <summary>Makes a cartridge from a raw ROM image: banks one after another, 8K each (16K for EasyFlash: ROML then ROMH).</summary>
    public static byte[] FromBinary(CartridgeType type, byte[] image, string name)
    {
        switch (type)
        {
            case CartridgeType.Normal8K:
                Limit(image, Bank8K, type);
                return Build(type, name, [(0, 0x8000, Pad(image, Bank8K))]);
            case CartridgeType.Normal16K:
                Limit(image, 2 * Bank8K, type);
                return Build(type, name, [(0, 0x8000, Pad(image, 2 * Bank8K))]);
            case CartridgeType.Ultimax:
                Limit(image, 2 * Bank8K, type);
                return image.Length <= Bank8K
                    ? Build(type, name, [(0, 0xe000, Pad(image, Bank8K))])
                    : Build(type, name, [(0, 0x8000, image[..Bank8K]), (0, 0xe000, Pad(image[Bank8K..], Bank8K))]);
            case CartridgeType.Ocean:
                {
                    Limit(image, 512 * 1024, type);
                    var size = RoundUp(image.Length, [32 * 1024, 128 * 1024, 256 * 1024, 512 * 1024]);
                    var padded = Pad(image, size);
                    var banks = size / Bank8K;
                    var chips = Enumerable.Range(0, banks)
                        .Select(b => (b, banks == 32 && b >= 16 ? 0xa000 : 0x8000, padded[(b * Bank8K)..((b + 1) * Bank8K)]))
                        .ToList();
                    return Build(type, name, chips, size);
                }

            case CartridgeType.MagicDesk:
                {
                    Limit(image, 1024 * 1024, type);
                    var size = RoundUp(image.Length, [32 * 1024, 64 * 1024, 128 * 1024, 256 * 1024, 512 * 1024, 1024 * 1024]);
                    var padded = Pad(image, size);
                    return Build(type, name, Enumerable.Range(0, size / Bank8K).Select(b => (b, 0x8000, padded[(b * Bank8K)..((b + 1) * Bank8K)])).ToList());
                }

            case CartridgeType.EasyFlash:
                {
                    Limit(image, 1024 * 1024, type);
                    var padded = Pad(image, Math.Max(2 * Bank8K, (image.Length + (2 * Bank8K) - 1) / (2 * Bank8K) * (2 * Bank8K)));
                    var chips = new List<(int, int, byte[])>();
                    for (var b = 0; b < padded.Length / (2 * Bank8K); b++)
                    {
                        var at = b * 2 * Bank8K;
                        chips.Add((b, 0x8000, padded[at..(at + Bank8K)]));
                        chips.Add((b, 0xa000, padded[(at + Bank8K)..(at + (2 * Bank8K))]));
                    }

                    return Build(type, name, chips, chipType: 2);
                }

            default:
                throw new ArgumentOutOfRangeException(nameof(type));
        }
    }

    public static string Describe(CartridgeType type) => type switch
    {
        CartridgeType.Normal8K => "normal 8K",
        CartridgeType.Normal16K => "normal 16K",
        CartridgeType.Ultimax => "Ultimax",
        CartridgeType.Ocean => "Ocean",
        CartridgeType.MagicDesk => "Magic Desk",
        CartridgeType.EasyFlash => "EasyFlash",
        _ => type.ToString(),
    };

    private static byte[] Build(CartridgeType type, string name, IReadOnlyList<(int Bank, int Address, byte[] Data)> chips, int size = 0, int chipType = 0)
    {
        var (id, exrom, game) = Hardware(type, size);
        var ms = new MemoryStream();
        ms.Write("C64 CARTRIDGE   "u8);
        WriteBig32(ms, 0x40);
        WriteBig16(ms, 0x0100);
        WriteBig16(ms, id);
        ms.WriteByte(exrom);
        ms.WriteByte(game);
        ms.Write(new byte[6]);
        var nameBytes = new byte[32];
        var text = Encoding.ASCII.GetBytes(name.ToUpperInvariant().Select(c => c is >= ' ' and <= '~' ? c : '?').ToArray());
        Array.Copy(text, nameBytes, Math.Min(text.Length, 31));
        ms.Write(nameBytes);
        foreach (var (bank, address, data) in chips)
        {
            ms.Write("CHIP"u8);
            WriteBig32(ms, 0x10 + data.Length);
            WriteBig16(ms, chipType);
            WriteBig16(ms, bank);
            WriteBig16(ms, address);
            WriteBig16(ms, data.Length);
            ms.Write(data);
        }

        return ms.ToArray();
    }

    private static void Limit(byte[] image, int max, CartridgeType type)
    {
        if (image.Length > max)
        {
            throw new InvalidDataException($"The program is {image.Length / 1024.0:0.#}K, more than a {Describe(type)} cartridge holds ({max / 1024}K).");
        }
    }

    private static int RoundUp(int length, int[] sizes) => sizes.FirstOrDefault(s => s >= length, sizes[^1]);

    /// <summary>Copies data to a new array at an offset; the rest is $ff like an erased ROM.</summary>
    private static byte[] Place(byte[] data, int offset, int size)
    {
        if (offset + data.Length > size)
        {
            throw new InvalidDataException($"The program is too big for the cartridge ({data.Length} bytes from offset {offset}, {size} available).");
        }

        var result = Enumerable.Repeat((byte)0xff, size).ToArray();
        Array.Copy(data, 0, result, offset, data.Length);
        return result;
    }

    private static byte[] Pad(byte[] data, int size) => Place(data, 0, size);

    private static void WriteBig32(Stream s, int value)
    {
        s.WriteByte((byte)(value >> 24));
        s.WriteByte((byte)(value >> 16));
        s.WriteByte((byte)(value >> 8));
        s.WriteByte((byte)value);
    }

    private static void WriteBig16(Stream s, int value)
    {
        s.WriteByte((byte)(value >> 8));
        s.WriteByte((byte)value);
    }
}
