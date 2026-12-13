namespace KickStudio.Core.Assets;

/// <summary>What a picture import found: the cells' pixels as C64 data, and the colours it chose.</summary>
public sealed class ImportedCell
{
    /// <summary>Hires: one bit per pixel. Multicolour: bit pairs (01 = shared 1, 10 = own colour, 11 = shared 2).</summary>
    public byte[] Data { get; init; } = [];

    public bool Multicolor { get; init; }

    public byte Color { get; init; }

    /// <summary>True when every pixel is background.</summary>
    public bool Empty { get; init; }
}

public sealed record PictureImport(List<ImportedCell> Cells, int Columns, int Rows, byte Background, byte Shared1, byte Shared2);

/// <summary>
/// Cuts a picture into sprites (24x21) or chars (8x8) and turns each into C64 data, the way the sprite and charset
/// editors import PNGs. Pixels map to the nearest C64 colour; transparent pixels are background. Each cell picks hires
/// or multicolour, whichever looks closer, with its own colour, and multicolour cells share two colours.
/// </summary>
public static class PictureImporter
{
    /// <summary>
    /// <paramref name="argb"/> holds 0xAARRGGBB pixels (alpha below 128 is transparent). A picture with transparent pixels
    /// uses <paramref name="background"/>; one without takes its top-left pixel's colour as the background.
    /// <paramref name="shared1"/>/<paramref name="shared2"/> null means pick the two colours that help most.
    /// <paramref name="ownColours"/> limits each cell's own colour: 16, or 8 in a multicolour charset (colour RAM 0-7).
    /// </summary>
    public static PictureImport Import(
        int[] argb, int width, int height, int cellWidth, int cellHeight, byte background, byte? shared1, byte? shared2,
        bool allowHires, bool allowMulticolor, int ownColours = 16)
    {
        var columns = Math.Max(1, (width + cellWidth - 1) / cellWidth);
        var rows = Math.Max(1, (height + cellHeight - 1) / cellHeight);
        var transparent = argb.Any(p => ((p >> 24) & 255) < 128);
        var bg = transparent || argb.Length == 0 ? (byte)(background & 15) : Nearest(argb[0]);

        // Every pixel as a C64 colour (-1 = background).
        var c64 = new int[width * height];
        for (var i = 0; i < c64.Length; i++)
        {
            var p = argb[i];
            c64[i] = ((p >> 24) & 255) < 128 ? -1 : Nearest(p);
            if (c64[i] == bg)
            {
                c64[i] = -1;
            }
        }

        int Pixel(int cell, int x, int y)
        {
            var px = ((cell % columns) * cellWidth) + x;
            var py = ((cell / columns) * cellHeight) + y;
            return px < width && py < height ? c64[(py * width) + px] : -1;
        }

        // Per cell: how often each colour and each multicolour pixel pair (two screen pixels) occurs.
        var cellCount = columns * rows;
        var hist = new int[cellCount][];
        var pairs = new Dictionary<int, int>[cellCount];
        for (var cell = 0; cell < cellCount; cell++)
        {
            hist[cell] = new int[16];
            pairs[cell] = [];
            for (var y = 0; y < cellHeight; y++)
            {
                for (var x = 0; x < cellWidth; x++)
                {
                    var c = Pixel(cell, x, y);
                    hist[cell][c < 0 ? bg : c]++;
                    if (x % 2 == 0)
                    {
                        var d = Pixel(cell, x + 1, y);
                        var key = ((c < 0 ? bg : c) << 4) | (d < 0 ? bg : d);
                        pairs[cell][key] = pairs[cell].GetValueOrDefault(key) + 1;
                    }
                }
            }
        }

        // Shared multicolour colours: the pair that leaves the least error over all cells (each cell taking hires or
        // multicolour, whichever is closer).
        if (allowMulticolor && (shared1 is null || shared2 is null))
        {
            var hiresError = Enumerable.Range(0, cellCount).Select(c => allowHires ? HiresFit(hist[c], bg, ownColours).Error : double.MaxValue).ToArray();
            var bestTotal = double.MaxValue;
            (byte, byte)? chosen = null;
            for (var a = 0; a < 16; a++)
            {
                for (var b = a + 1; b < 16; b++)
                {
                    if (a == bg || b == bg || (shared1 is { } f1 && f1 != a && f1 != b) || (shared2 is { } f2 && f2 != a && f2 != b))
                    {
                        continue;
                    }

                    var total = 0.0;
                    for (var cell = 0; cell < cellCount && total < bestTotal; cell++)
                    {
                        total += Math.Min(hiresError[cell], MulticolorFit(pairs[cell], bg, (byte)a, (byte)b, ownColours).Error);
                    }

                    if (total < bestTotal)
                    {
                        bestTotal = total;
                        chosen = shared1 is { } k1 ? (k1, (byte)(k1 == a ? b : a))
                            : shared2 is { } k2 ? ((byte)(k2 == a ? b : a), k2)
                            : ((byte)a, (byte)b);
                    }
                }
            }

            if (chosen is { } pair)
            {
                (shared1, shared2) = pair;
            }
        }

        var s1 = shared1 ?? 11;
        var s2 = shared2 ?? 12;
        var cells = new List<ImportedCell>();
        for (var cell = 0; cell < cellCount; cell++)
        {
            var counts = new int[16];
            var any = false;
            for (var y = 0; y < cellHeight; y++)
            {
                for (var x = 0; x < cellWidth; x++)
                {
                    var c = Pixel(cell, x, y);
                    if (c >= 0)
                    {
                        counts[c]++;
                        any = true;
                    }
                }
            }

            if (!any)
            {
                cells.Add(new ImportedCell { Data = new byte[cellHeight * cellWidth / 8], Multicolor = false, Color = 1, Empty = true });
                continue;
            }

            ImportedCell? best = null;
            var bestError = double.MaxValue;
            if (allowHires)
            {
                var own = HiresFit(hist[cell], bg, ownColours).Own;
                var data = new byte[cellHeight * cellWidth / 8];
                var error = 0.0;
                for (var y = 0; y < cellHeight; y++)
                {
                    for (var x = 0; x < cellWidth; x++)
                    {
                        var c = Pixel(cell, x, y);
                        var colour = c < 0 ? bg : c;
                        var dBg = Distance(colour, bg);
                        var dOwn = Distance(colour, own);
                        if (dOwn < dBg)
                        {
                            data[((y * cellWidth) + x) / 8] |= (byte)(0x80 >> (x % 8));
                        }

                        error += Math.Min(dBg, dOwn);
                    }
                }

                best = new ImportedCell { Data = data, Multicolor = false, Color = own };
                bestError = error;
            }

            if (allowMulticolor)
            {
                // The own colour that fits best (limited to 0-7 for multicolour chars).
                var own = MulticolorFit(pairs[cell], bg, (byte)s1, (byte)s2, ownColours).Own;
                byte[] palette = [bg, (byte)s1, own, (byte)s2];
                var data = new byte[cellHeight * cellWidth / 8];
                var error = 0.0;
                for (var y = 0; y < cellHeight; y++)
                {
                    for (var x = 0; x < cellWidth; x += 2)
                    {
                        var a = Pixel(cell, x, y);
                        var b = Pixel(cell, x + 1, y);
                        var ca = a < 0 ? bg : a;
                        var cb = b < 0 ? bg : b;
                        var pick = 0;
                        var pickError = double.MaxValue;
                        for (var v = 0; v < 4; v++)
                        {
                            var e = Distance(ca, palette[v]) + Distance(cb, palette[v]);
                            if (e < pickError)
                            {
                                pickError = e;
                                pick = v;
                            }
                        }

                        error += pickError;
                        data[((y * cellWidth) + x) / 8] |= (byte)(pick << (6 - (x % 8)));
                    }
                }

                // Hires keeps full resolution, so it wins ties.
                if (best is null || error < bestError * 0.999)
                {
                    best = new ImportedCell { Data = data, Multicolor = true, Color = own };
                }
            }

            cells.Add(best!);
        }

        return new PictureImport(cells, columns, rows, bg, (byte)s1, (byte)s2);
    }

    /// <summary>The best own colour for a hires cell, and the error it leaves.</summary>
    private static (byte Own, double Error) HiresFit(int[] hist, byte bg, int ownColours)
    {
        var best = (Own: (byte)1, Error: double.MaxValue);
        for (var own = 0; own < ownColours; own++)
        {
            var error = 0.0;
            for (var c = 0; c < 16; c++)
            {
                if (hist[c] > 0)
                {
                    error += hist[c] * Math.Min(Distance(c, bg), Distance(c, own));
                }
            }

            if (error < best.Error)
            {
                best = ((byte)own, error);
            }
        }

        return best;
    }

    /// <summary>The best own colour for a multicolour cell with the given shared colours, and the error it leaves.</summary>
    private static (byte Own, double Error) MulticolorFit(Dictionary<int, int> pairs, byte bg, byte s1, byte s2, int ownColours)
    {
        var best = (Own: (byte)1, Error: double.MaxValue);
        for (var own = 0; own < ownColours; own++)
        {
            var error = 0.0;
            foreach (var (key, count) in pairs)
            {
                int a = key >> 4, b = key & 15;
                var e = Math.Min(Math.Min(Distance(a, bg) + Distance(b, bg), Distance(a, s1) + Distance(b, s1)),
                    Math.Min(Distance(a, own) + Distance(b, own), Distance(a, s2) + Distance(b, s2)));
                error += count * e;
            }

            if (error < best.Error)
            {
                best = ((byte)own, error);
            }
        }

        return best;
    }

    public static byte Nearest(int rgb) => BitmapConverter.Nearest([(rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255]);

    private static readonly double[][] Palette = C64Palette.Rgb.Select(c => new double[] { (c >> 16) & 255, (c >> 8) & 255, c & 255 }).ToArray();

    private static readonly double[] Distances = Enumerable.Range(0, 256).Select(i => BitmapConverter.Distance(Palette[i >> 4], Palette[i & 15])).ToArray();

    private static double Distance(int a, int b) => Distances[(a << 4) | b];

    /// <summary>Imports a picture as sprites: appended to the sheet (empty cells skipped). Returns how many were added.</summary>
    public static int AddSprites(SpriteSheet sheet, int[] argb, int width, int height, string name, bool pickSharedColours)
    {
        var result = Import(argb, width, height, Sprite.Width, Sprite.Height, sheet.BackgroundColor,
            pickSharedColours ? null : sheet.MultiColor1, pickSharedColours ? null : sheet.MultiColor2, true, true);
        if (pickSharedColours)
        {
            sheet.MultiColor1 = result.Shared1;
            sheet.MultiColor2 = result.Shared2;
        }

        var added = 0;
        var baseName = AssetNames.Identifier(name);
        for (var i = 0; i < result.Cells.Count; i++)
        {
            var cell = result.Cells[i];
            if (cell.Empty)
            {
                continue;
            }

            sheet.Sprites.Add(new Sprite
            {
                Name = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{baseName}{i}"),
                Multicolor = cell.Multicolor,
                Color = cell.Color,
                Data = cell.Data,
            });
            added++;
        }

        return added;
    }

    /// <summary>
    /// Imports a picture as chars, in reading order from <paramref name="firstChar"/> (growing the charset as needed).
    /// Hires charsets take any colour; multicolour charsets pick hires or multicolour per char; ECM imports hires shapes.
    /// Returns how many chars were written.
    /// </summary>
    public static int AddChars(CharSet set, int[] argb, int width, int height, int firstChar, bool pickSharedColours)
    {
        var multicolor = set.Mode == CharSetMode.Multicolor;
        var result = Import(argb, width, height, CharSet.BytesPerChar, CharSet.BytesPerChar, set.BackgroundColor,
            pickSharedColours ? null : set.MultiColor1, pickSharedColours ? null : set.MultiColor2, true, multicolor, 8);
        if (multicolor && pickSharedColours)
        {
            set.MultiColor1 = result.Shared1;
            set.MultiColor2 = result.Shared2;
        }

        var count = Math.Min(result.Cells.Count, set.MaxChars - firstChar);
        if (count <= 0)
        {
            return 0;
        }

        if (firstChar + count > set.Count)
        {
            set.Resize(firstChar + count);
        }

        for (var i = 0; i < count; i++)
        {
            var cell = result.Cells[i];
            set.SetChar(firstChar + i, cell.Data);

            // Multicolour charsets: colour RAM 8-15 makes a char multicolour, and only colours 0-7 work for hires chars.
            set.Colors[firstChar + i] = multicolor
                ? (byte)(cell.Multicolor ? 8 | (cell.Color & 7) : cell.Color & 7)
                : cell.Color;
        }

        return count;
    }
}
