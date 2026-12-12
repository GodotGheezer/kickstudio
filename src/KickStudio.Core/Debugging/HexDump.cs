using System.Globalization;
using System.Text;

namespace KickStudio.Core.Debugging;

/// <summary>Formatting and parsing for the memory viewer.</summary>
public static class HexDump
{
    /// <summary>Formats bytes as rows of "ADDR  XX XX ...  text", 16 bytes per row.</summary>
    public static string Format(ushort start, ReadOnlySpan<byte> data, int bytesPerRow = 16)
    {
        var sb = new StringBuilder();
        for (var row = 0; row < data.Length; row += bytesPerRow)
        {
            var count = Math.Min(bytesPerRow, data.Length - row);
            sb.Append(((start + row) & 0xffff).ToString("X4", CultureInfo.InvariantCulture)).Append("  ");
            for (var i = 0; i < bytesPerRow; i++)
            {
                sb.Append(i < count ? data[row + i].ToString("X2", CultureInfo.InvariantCulture) : "  ");
                sb.Append(i == 7 ? "  " : " ");
            }

            sb.Append(' ');
            for (var i = 0; i < count; i++)
            {
                sb.Append(ToText(data[row + i]));
            }

            sb.Append('\n');
        }

        return sb.ToString();
    }

    /// <summary>
    /// Shows a byte as a printable character, reading it as a screen code for letters (1-26 = A-Z) and
    /// as PETSCII/ASCII for the printable range, so both screen memory and text strings are readable.
    /// </summary>
    public static char ToText(byte b) => b switch
    {
        >= 1 and <= 26 => (char)('A' + b - 1),
        >= 0x20 and <= 0x5f => (char)b,
        >= 0xc1 and <= 0xda => (char)('A' + b - 0xc1),
        _ => '.',
    };

    /// <summary>
    /// Parses an address: <c>$0810</c>, <c>0x0810</c> and plain <c>0810</c> are hex (as in the VICE monitor),
    /// <c>#2064</c> is decimal, and anything else is looked up as a label.
    /// </summary>
    public static bool TryParseAddress(string text, DebugInfo? debugInfo, out ushort address)
    {
        address = 0;
        text = text.Trim();
        if (text.Length == 0)
        {
            return false;
        }

        if (text.StartsWith('#'))
        {
            return ushort.TryParse(text.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out address);
        }

        var hex = text.StartsWith('$') ? text[1..]
            : text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? text[2..]
            : text;
        if (ushort.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out address))
        {
            return true;
        }

        var label = debugInfo?.Labels.FirstOrDefault(l => string.Equals(l.Name, text, StringComparison.OrdinalIgnoreCase));
        if (label is not null)
        {
            address = label.Address;
            return true;
        }

        return false;
    }
}
