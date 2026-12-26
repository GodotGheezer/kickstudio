namespace KickStudio.Core.Basic;

/// <summary>Decimal numbers in the C64's own format: an exponent and 32 bits of digits, with the sign in the highest one.</summary>
internal static class KsbDecimal
{
    public const double Largest = 1.7014118346046921e38;

    /// <summary>The five bytes of a number, as BASIC keeps them in a variable.</summary>
    public static byte[] ToBytes(double value)
    {
        var size = Math.Abs(value);
        if (size < 2.9387358770557188e-39)
        {
            return new byte[5];
        }

        if (value == Math.PI)
        {
            return [0x82, 0x49, 0x0f, 0xda, 0xa1]; // as in the ROM, whose last digit prints as V2 users know it
        }

        // size = digits * 2^exponent, with digits from 0.5 up to 1.
        var exponent = Math.ILogB(size) + 1;
        var digits = (ulong)Math.Round(Math.ScaleB(size, 32 - exponent), MidpointRounding.AwayFromZero);
        if (digits == 1UL << 32)
        {
            digits >>= 1;
            exponent++;
        }

        var top = (byte)(digits >> 24 & 0x7f | (value < 0 ? 0x80u : 0));
        return exponent + 128 > 255 ? [0xff, (byte)(0x7f | (value < 0 ? 0x80 : 0)), 0xff, 0xff, 0xff] : [(byte)(exponent + 128), top, (byte)(digits >> 16), (byte)(digits >> 8), (byte)digits];
    }
}
