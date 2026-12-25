using System.Globalization;

namespace KickStudio.Core.Basic;

/// <summary>Turns text typed on a PC into PETSCII, with the usual names in braces for keys a PC doesn't have.</summary>
public static class Petscii
{
    private static readonly Dictionary<string, byte> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["wht"] = 0x05, ["white"] = 0x05, ["down"] = 0x11, ["rvon"] = 0x12, ["rvs on"] = 0x12, ["reverse on"] = 0x12,
        ["home"] = 0x13, ["del"] = 0x14, ["red"] = 0x1c, ["rght"] = 0x1d, ["right"] = 0x1d, ["grn"] = 0x1e, ["green"] = 0x1e,
        ["blu"] = 0x1f, ["blue"] = 0x1f, ["orng"] = 0x81, ["orange"] = 0x81, ["f1"] = 0x85, ["f3"] = 0x86, ["f5"] = 0x87,
        ["f7"] = 0x88, ["f2"] = 0x89, ["f4"] = 0x8a, ["f6"] = 0x8b, ["f8"] = 0x8c, ["blk"] = 0x90, ["black"] = 0x90, ["up"] = 0x91,
        ["rvof"] = 0x92, ["rvs off"] = 0x92, ["reverse off"] = 0x92, ["clr"] = 0x93, ["clear"] = 0x93, ["inst"] = 0x94,
        ["brn"] = 0x95, ["brown"] = 0x95, ["lred"] = 0x96, ["pink"] = 0x96, ["light red"] = 0x96, ["gry1"] = 0x97,
        ["dark gray"] = 0x97, ["dark grey"] = 0x97, ["gry2"] = 0x98, ["gray"] = 0x98, ["grey"] = 0x98, ["lgrn"] = 0x99,
        ["light green"] = 0x99, ["lblu"] = 0x9a, ["light blue"] = 0x9a, ["gry3"] = 0x9b, ["light gray"] = 0x9b,
        ["light grey"] = 0x9b, ["pur"] = 0x9c, ["purple"] = 0x9c, ["left"] = 0x9d, ["yel"] = 0x9e, ["yellow"] = 0x9e,
        ["cyn"] = 0x9f, ["cyan"] = 0x9f, ["space"] = 0x20, ["shift-space"] = 0xa0, ["pi"] = 0xff, ["lower"] = 0x0e, ["upper"] = 0x8e,
        ["return"] = 0x0d, ["quote"] = 0x22,
    };

    // Commodore key plus A to Z.
    private static readonly byte[] CommodoreKeys =
    [
        0xb0, 0xbf, 0xbc, 0xac, 0xb1, 0xbb, 0xa5, 0xb4, 0xa2, 0xb5, 0xa1, 0xb6, 0xa7,
        0xaa, 0xb9, 0xaf, 0xab, 0xb2, 0xae, 0xa3, 0xb8, 0xbe, 0xb3, 0xbd, 0xb7, 0xad,
    ];

    /// <summary>One character, or null when the C64 has no such key.</summary>
    /// <param name="c">The character.</param>
    /// <param name="shiftedCapitals">True to turn capitals into shifted letters, as in listings written in lower case.</param>
    public static byte? FromChar(char c, bool shiftedCapitals) => c switch
    {
        >= 'a' and <= 'z' => (byte)(c - 'a' + 0x41),
        >= 'A' and <= 'Z' => (byte)(c - 'A' + (shiftedCapitals ? 0xc1 : 0x41)),
        >= ' ' and <= '@' or '[' or ']' => (byte)c,
        '£' or '\\' => 0x5c,
        '^' or '↑' => 0x5e,
        '_' or '←' => 0x5f,
        'π' => BasicKeywords.Pi,
        _ => null,
    };

    /// <summary>The bytes for what stands between braces: clr, 5 down, down*5, $93, 147, shift-a or cbm-a. Null when unknown.</summary>
    public static byte[]? FromName(string name)
    {
        name = name.Trim();
        var count = 1;
        var star = name.LastIndexOf('*');
        var space = name.IndexOf(' ');
        if (star > 0 && int.TryParse(name.AsSpan(star + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var after))
        {
            (name, count) = (name[..star].Trim(), after);
        }
        else if (space > 0 && int.TryParse(name.AsSpan(0, space), NumberStyles.None, CultureInfo.InvariantCulture, out var before))
        {
            (name, count) = (name[(space + 1)..].Trim(), before);
        }

        return count is >= 1 and <= 255 && Single(name) is { } code ? [.. Enumerable.Repeat(code, count)] : null;
    }

    private static byte? Single(string name)
    {
        if (Names.TryGetValue(name, out var code))
        {
            return code;
        }

        if (name.StartsWith('$') && byte.TryParse(name.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var hex))
        {
            return hex;
        }

        if (byte.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            return number;
        }

        var dash = name.IndexOf('-');
        if (dash > 0 && dash == name.Length - 2)
        {
            var key = char.ToUpperInvariant(name[^1]);
            switch (name[..dash].ToLowerInvariant())
            {
                case "shift" when key is >= 'A' and <= 'Z':
                    return (byte)(key - 'A' + 0xc1);
                case "cbm" or "c=" when key is >= 'A' and <= 'Z':
                    return CommodoreKeys[key - 'A'];
            }
        }

        return null;
    }
}
