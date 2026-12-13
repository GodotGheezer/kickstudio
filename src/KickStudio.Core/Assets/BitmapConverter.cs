namespace KickStudio.Core.Assets;

public enum DitherMode
{
    None,

    /// <summary>A 4x4 Bayer pattern: regular, and the usual look for C64 art.</summary>
    Ordered,

    /// <summary>Floyd-Steinberg error diffusion: smoother, noisier.</summary>
    FloydSteinberg,
}

public enum FitMode
{
    /// <summary>Scale to fit inside the screen, keeping the aspect ratio; the rest is background.</summary>
    Fit,

    /// <summary>Scale to cover the screen, keeping the aspect ratio; the edges are cropped.</summary>
    Fill,

    /// <summary>Stretch to exactly 320x200.</summary>
    Stretch,
}

public sealed record ConvertOptions
{
    public BitmapMode Mode { get; init; } = BitmapMode.Multicolor;

    public DitherMode Dither { get; init; } = DitherMode.Ordered;

    public FitMode Fit { get; init; } = FitMode.Fit;

    /// <summary>The multicolour background, or null to pick the one that fits best.</summary>
    public byte? Background { get; init; }
}

/// <summary>
/// Turns a picture into a C64 bitmap: scales it to the screen, matches the C64 palette, picks the best colours for every
/// cell (and the best shared background in multicolour), then dithers each cell with only the colours it may use.
/// </summary>
public static class BitmapConverter
{
    private static readonly double[][] Palette = C64Palette.Rgb.Select(c => new double[] { (c >> 16) & 255, (c >> 8) & 255, c & 255 }).ToArray();

    private static readonly int[,] Bayer =
    {
        { 0, 8, 2, 10 },
        { 12, 4, 14, 6 },
        { 3, 11, 1, 9 },
        { 15, 7, 13, 5 },
    };

    /// <summary>Converts 0xRRGGBB pixels (row by row, <paramref name="width"/> x <paramref name="height"/>).</summary>
    public static C64Bitmap Convert(int[] rgb, int width, int height, ConvertOptions options)
    {
        if (width <= 0 || height <= 0 || rgb.Length < width * height)
        {
            throw new InvalidDataException("The picture has no pixels.");
        }

        var target = C64Bitmap.CreateDefault(options.Mode);
        var w = target.Width;
        var h = target.Height;
        var image = Resample(rgb, width, height, w, h, options.Fit, target.IsMulticolorLayout ? 2 : 1);
        var mixes = options.Dither != DitherMode.None;
        var dist = Distances(image, mixes);
        switch (options.Mode)
        {
            case BitmapMode.Hires:
                for (var cell = 0; cell < C64Bitmap.Cells; cell++)
                {
                    var (a, b, _) = BestPair(CellPixels(w, cell, 8), dist, Candidates(dist, CellPixels(w, cell, 8), 8), mixes);
                    target.Screen[cell] = (byte)((b << 4) | a);
                }

                break;

            case BitmapMode.Multicolor:
            {
                var background = options.Background ?? BestBackground(dist, w, mixes, BestTriple);
                target.BackgroundColor = background;
                for (var cell = 0; cell < C64Bitmap.Cells; cell++)
                {
                    var (c1, c2, c3, _) = BestTriple(dist, w, cell, background, mixes);
                    target.Screen[cell] = (byte)((c1 << 4) | c2);
                    target.ColorRam[cell] = c3;
                }

                break;
            }

            case BitmapMode.Afli:
                Parallel.For(0, C64Bitmap.Cells, cell =>
                {
                    var all = CellPixels(w, cell, 8);
                    var candidates = Candidates(dist, all, 8);
                    foreach (var (screen, pixels) in FliLines(w, cell, 8))
                    {
                        var (a, b, _) = BestPair(pixels, dist, candidates, mixes);
                        target.FliScreens![(screen * C64Bitmap.Cells) + cell] = (byte)((b << 4) | a);
                    }
                });
                break;

            case BitmapMode.Fli:
            {
                var background = options.Background ?? BestBackground(dist, w, mixes, BestFliCell);
                target.BackgroundColor = background;
                Parallel.For(0, C64Bitmap.Cells, cell =>
                {
                    var (colorRam, pairs, _) = FliCell(dist, w, cell, background, mixes);
                    target.ColorRam[cell] = colorRam;
                    for (var screen = 0; screen < 8; screen++)
                    {
                        target.FliScreens![(screen * C64Bitmap.Cells) + cell] = (byte)((pairs[screen].A << 4) | pairs[screen].B);
                    }
                });
                break;
            }
        }

        Dither(target, image, options);
        if (target.IsFli)
        {
            BlankFliBug(target);
        }

        return target;
    }

    /// <summary>
    /// The FLI bug columns show light grey instead of screen colours, so the converter leaves them empty:
    /// background in multicolour FLI; in AFLI the bug's grey shows whatever the bitmap holds.
    /// </summary>
    private static void BlankFliBug(C64Bitmap target)
    {
        for (var row = 0; row < C64Bitmap.Rows; row++)
        {
            for (var column = 0; column < C64Bitmap.FliBugColumns; column++)
            {
                var cell = (row * C64Bitmap.Columns) + column;
                Array.Clear(target.Bitmap, cell * 8, 8);
            }
        }
    }

    /// <summary>The pixels of a cell grouped by the FLI screen that colours them (lines 197-199 share line 196's screen).</summary>
    private static List<(int Screen, int[] Pixels)> FliLines(int w, int cell, int cellWidth)
    {
        var cy = cell / C64Bitmap.Columns * 8;
        var cx = cell % C64Bitmap.Columns * cellWidth;
        var groups = new Dictionary<int, List<int>>();
        for (var line = 0; line < 8; line++)
        {
            var screen = C64Bitmap.FliScreenOf(cy + line);
            if (!groups.TryGetValue(screen, out var list))
            {
                groups[screen] = list = [];
            }

            for (var x = 0; x < cellWidth; x++)
            {
                list.Add(((cy + line) * w) + cx + x);
            }
        }

        return groups.Select(g => (g.Key, g.Value.ToArray())).ToList();
    }

    /// <summary>
    /// Multicolour FLI: for each colour RAM choice, the best screen pair for every line; keeps the colour RAM with the least error.
    /// Screens that colour no line (in the last cell row) copy line 196's pair.
    /// </summary>
    private static (byte ColorRam, (byte A, byte B)[] Pairs, double Error) FliCell(float[] dist, int w, int cell, int background, bool mixes)
    {
        var all = CellPixels(w, cell, 4);

        // Each line can bring its own colours, so a cell needs more candidates than a plain multicolour one.
        var candidates = Candidates(dist, all, 10, background);
        var lines = FliLines(w, cell, 4);
        (byte, (byte, byte)[], double) best = ((byte)background, new (byte, byte)[8], double.MaxValue);
        Span<int> set = stackalloc int[4];
        foreach (var c3 in candidates.Append(background))
        {
            var pairs = new (byte, byte)[8];
            double total = 0;
            foreach (var (screen, pixels) in lines)
            {
                var lineBest = double.MaxValue;
                for (var i = 0; i < candidates.Length && total < best.Item3; i++)
                {
                    for (var j = i; j < candidates.Length; j++)
                    {
                        set[0] = background;
                        set[1] = candidates[i];
                        set[2] = candidates[j];
                        set[3] = c3;
                        var error = CellError(dist, pixels, set, mixes);
                        if (error < lineBest)
                        {
                            lineBest = error;
                            pairs[screen] = ((byte)candidates[i], (byte)candidates[j]);
                        }
                    }
                }

                total += lineBest;
            }

            if (total < best.Item3)
            {
                for (var screen = 0; screen < 8; screen++)
                {
                    if (lines.All(l => l.Screen != screen))
                    {
                        pairs[screen] = pairs[C64Bitmap.FliScreenOf(C64Bitmap.FliLastLine)];
                    }
                }

                best = ((byte)c3, pairs, total);
            }
        }

        return best;
    }

    private static (byte, byte, byte, double Error) BestFliCell(float[] dist, int w, int cell, int background, bool mixes) =>
        (0, 0, 0, FliCell(dist, w, cell, background, mixes).Error);


    /// <summary>Colours a pixel can be shown as: the 16 C64 colours, then the 120 even mixes of two (dithered 50/50).</summary>
    private const int Virtuals = 16 + 120;

    private static readonly int[,] MixIndex = BuildMixIndex();

    private static readonly double[][] VirtualRgb = BuildVirtuals();

    /// <summary>Mixing two very different colours looks noisy, so a mix costs extra in proportion to how far apart they are.</summary>
    private const double MixPenalty = 0.12;

    private static int[,] BuildMixIndex()
    {
        var index = new int[16, 16];
        var next = 16;
        for (var a = 0; a < 16; a++)
        {
            index[a, a] = a;
            for (var b = a + 1; b < 16; b++)
            {
                index[a, b] = index[b, a] = next++;
            }
        }

        return index;
    }

    private static double[][] BuildVirtuals()
    {
        var result = new double[Virtuals][];
        for (var a = 0; a < 16; a++)
        {
            for (var b = a; b < 16; b++)
            {
                result[MixIndex[a, b]] = [(Palette[a][0] + Palette[b][0]) / 2, (Palette[a][1] + Palette[b][1]) / 2, (Palette[a][2] + Palette[b][2]) / 2];
            }
        }

        return result;
    }

    /// <summary>Error of showing each pixel as each virtual colour (pure colours only when not dithering).</summary>
    private static float[] Distances(double[][] image, bool mixes)
    {
        var count = mixes ? Virtuals : 16;
        var dist = new float[image.Length * Virtuals];
        Array.Fill(dist, float.MaxValue);
        Parallel.For(0, image.Length, i =>
        {
            for (var a = 0; a < 16; a++)
            {
                for (var b = a; b < 16; b++)
                {
                    var v = MixIndex[a, b];
                    if (v >= count)
                    {
                        continue;
                    }

                    var penalty = a == b ? 0 : MixPenalty * Distance(Palette[a], Palette[b]);
                    dist[(i * Virtuals) + v] = (float)(Distance(image[i], VirtualRgb[v]) + penalty);
                }
            }
        });
        return dist;
    }

    /// <summary>The error of a cell's pixels when it may use <paramref name="colours"/> and their mixes.</summary>
    private static double CellError(float[] dist, int[] pixels, ReadOnlySpan<int> colours, bool mixes)
    {
        Span<int> virtuals = stackalloc int[10];
        var n = 0;
        for (var i = 0; i < colours.Length; i++)
        {
            for (var j = i; j < (mixes ? colours.Length : i + 1); j++)
            {
                virtuals[n++] = MixIndex[colours[i], colours[j]];
            }
        }

        double error = 0;
        foreach (var p in pixels)
        {
            var best = float.MaxValue;
            var row = p * Virtuals;
            for (var k = 0; k < n; k++)
            {
                best = Math.Min(best, dist[row + virtuals[k]]);
            }

            error += best;
        }

        return error;
    }

    /// <summary>The colours worth trying in a cell: those that make up the best virtual colour of its pixels, most used first.</summary>
    private static int[] Candidates(float[] dist, int[] pixels, int max, int exclude = -1)
    {
        var score = new double[16];
        foreach (var p in pixels)
        {
            var row = p * Virtuals;
            var best = 0;
            for (var v = 1; v < Virtuals; v++)
            {
                if (dist[row + v] < dist[row + best])
                {
                    best = v;
                }
            }

            for (var a = 0; a < 16; a++)
            {
                for (var b = a; b < 16; b++)
                {
                    if (MixIndex[a, b] == best)
                    {
                        score[a] += 1;
                        score[b] += 1;
                    }
                }
            }
        }

        // Also keep the nearest pure colours to the cell's pixels, so a cell is never short of candidates.
        foreach (var p in pixels)
        {
            var row = p * Virtuals;
            for (var c = 0; c < 16; c++)
            {
                score[c] += 0.01 / (1 + dist[row + c]);
            }
        }

        return Enumerable.Range(0, 16).Where(c => c != exclude).OrderByDescending(c => score[c]).Take(max).ToArray();
    }

    /// <summary>Area-averaged scaling to the C64 resolution. <paramref name="pixelAspect"/> is 2 for multicolour's double-wide pixels.</summary>
    public static double[][] Resample(int[] rgb, int width, int height, int targetW, int targetH, FitMode fit, int pixelAspect)
    {
        // Work in 320x200 screen space: a multicolour pixel covers two screen pixels across.
        var screenW = (double)targetW * pixelAspect;
        var scaleX = screenW / width;
        var scaleY = (double)targetH / height;
        if (fit != FitMode.Stretch)
        {
            var s = fit == FitMode.Fit ? Math.Min(scaleX, scaleY) : Math.Max(scaleX, scaleY);
            scaleX = scaleY = s;
        }

        var offsetX = (screenW - (width * scaleX)) / 2;
        var offsetY = (targetH - (height * scaleY)) / 2;
        var result = new double[targetW * targetH][];
        const int Samples = 4;
        for (var y = 0; y < targetH; y++)
        {
            for (var x = 0; x < targetW; x++)
            {
                double r = 0, g = 0, b = 0;
                for (var sy = 0; sy < Samples; sy++)
                {
                    for (var sx = 0; sx < Samples; sx++)
                    {
                        var px = (((x * pixelAspect) + ((sx + 0.5) * pixelAspect / Samples)) - offsetX) / scaleX;
                        var py = ((y + ((sy + 0.5) / Samples)) - offsetY) / scaleY;
                        if (px < 0 || py < 0 || px >= width || py >= height)
                        {
                            continue; // outside the picture: black
                        }

                        var c = rgb[((int)py * width) + (int)px];
                        r += (c >> 16) & 255;
                        g += (c >> 8) & 255;
                        b += c & 255;
                    }
                }

                var total = Samples * Samples;
                result[(y * targetW) + x] = [r / total, g / total, b / total];
            }
        }

        return result;
    }

    /// <summary>"Redmean" weighted RGB distance, squared: cheap and much closer to how eyes see than plain RGB.</summary>
    public static double Distance(double[] a, double[] b)
    {
        var rm = (a[0] + b[0]) / 2;
        var dr = a[0] - b[0];
        var dg = a[1] - b[1];
        var db = a[2] - b[2];
        return ((2 + (rm / 256)) * dr * dr) + (4 * dg * dg) + ((2 + ((255 - rm) / 256)) * db * db);
    }

    /// <summary>The nearest C64 colour to an RGB value.</summary>
    public static byte Nearest(double[] rgb)
    {
        var best = 0;
        var bestDistance = double.MaxValue;
        for (var c = 0; c < 16; c++)
        {
            var d = Distance(rgb, Palette[c]);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = c;
            }
        }

        return (byte)best;
    }

    private static int[] CellPixels(int w, int cell, int cellWidth)
    {
        var result = new int[cellWidth * 8];
        var cx = cell % C64Bitmap.Columns * cellWidth;
        var cy = cell / C64Bitmap.Columns * 8;
        var i = 0;
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < cellWidth; x++)
            {
                result[i++] = ((cy + y) * w) + cx + x;
            }
        }

        return result;
    }

    private static (byte A, byte B, double Error) BestPair(int[] pixels, float[] dist, int[] candidates, bool mixes)
    {
        (byte, byte, double) best = (0, 0, double.MaxValue);
        Span<int> set = stackalloc int[2];
        foreach (var a in candidates)
        {
            foreach (var b in candidates)
            {
                if (b < a)
                {
                    continue;
                }

                set[0] = a;
                set[1] = b;
                var error = CellError(dist, pixels, set, mixes);
                if (error < best.Item3)
                {
                    best = ((byte)a, (byte)b, error);
                }
            }
        }

        return best;
    }

    private static (byte C1, byte C2, byte C3, double Error) BestTriple(float[] dist, int w, int cell, int background, bool mixes)
    {
        var pixels = CellPixels(w, cell, 4);
        var candidates = Candidates(dist, pixels, 7, background).Append(background).ToArray();
        Span<int> set = stackalloc int[4];
        set[0] = background;
        (byte, byte, byte, double) best = ((byte)background, (byte)background, (byte)background, double.MaxValue);
        for (var i = 0; i < candidates.Length; i++)
        {
            for (var j = i; j < candidates.Length; j++)
            {
                for (var k = j; k < candidates.Length; k++)
                {
                    set[1] = candidates[i];
                    set[2] = candidates[j];
                    set[3] = candidates[k];
                    var error = CellError(dist, pixels, set, mixes);
                    if (error < best.Item4)
                    {
                        best = ((byte)set[1], (byte)set[2], (byte)set[3], error);
                    }
                }
            }
        }

        return best;
    }

    /// <summary>Tries the most likely backgrounds on every cell and keeps the one with the least total error.</summary>
    private static byte BestBackground(float[] dist, int w, bool mixes, Func<float[], int, int, int, bool, (byte, byte, byte, double Error)> cellError)
    {
        var all = Enumerable.Range(0, dist.Length / Virtuals).ToArray();
        var candidates = Candidates(dist, all, 5);
        var errors = new double[candidates.Length];
        Parallel.For(0, candidates.Length, n =>
        {
            double error = 0;
            for (var cell = 0; cell < C64Bitmap.Cells; cell++)
            {
                error += cellError(dist, w, cell, candidates[n], mixes).Error;
            }

            errors[n] = error;
        });
        return (byte)candidates[Array.IndexOf(errors, errors.Min())];
    }

    /// <summary>Sets every pixel to one of its cell's colours, dithered as asked.</summary>
    private static void Dither(C64Bitmap target, double[][] image, ConvertOptions options)
    {
        var w = target.Width;
        var h = target.Height;
        var work = image.Select(p => (double[])p.Clone()).ToArray();
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var cell = target.CellOf(x, y);
                var pixel = work[(y * w) + x];
                int slot;
                if (options.Dither == DitherMode.Ordered)
                {
                    slot = OrderedSlot(target, cell, y, pixel, (Bayer[y & 3, x & 3] + 0.5) / 16.0);
                }
                else
                {
                    slot = NearestSlot(target, cell, y, pixel);
                }

                target.SetSlot(x, y, slot);
                if (options.Dither != DitherMode.FloydSteinberg)
                {
                    continue;
                }

                var chosen = Palette[target.SlotColor(cell, y, slot)];
                var err = new[] { (pixel[0] - chosen[0]) * 0.8, (pixel[1] - chosen[1]) * 0.8, (pixel[2] - chosen[2]) * 0.8 };
                Spread(work, w, h, x + 1, y, err, 7 / 16.0);
                Spread(work, w, h, x - 1, y + 1, err, 3 / 16.0);
                Spread(work, w, h, x, y + 1, err, 5 / 16.0);
                Spread(work, w, h, x + 1, y + 1, err, 1 / 16.0);
            }
        }
    }

    private static int NearestSlot(C64Bitmap target, int cell, int y, double[] pixel)
    {
        var slot = 0;
        var bestDistance = double.MaxValue;
        for (var s = 0; s < target.SlotCount; s++)
        {
            var d = Distance(pixel, Palette[target.SlotColor(cell, y, s)]);
            if (d < bestDistance)
            {
                bestDistance = d;
                slot = s;
            }
        }

        return slot;
    }

    /// <summary>
    /// Ordered dithering between two of the cell's colours: finds the pair and mix ratio that best match the pixel,
    /// then shows the second colour where the Bayer threshold is below the ratio.
    /// </summary>
    private static int OrderedSlot(C64Bitmap target, int cell, int y, double[] pixel, double threshold)
    {
        var bestA = 0;
        var bestB = 0;
        var bestT = 0.0;
        var bestError = double.MaxValue;
        for (var a = 0; a < target.SlotCount; a++)
        {
            var ca = Palette[target.SlotColor(cell, y, a)];
            for (var b = a; b < target.SlotCount; b++)
            {
                var cb = Palette[target.SlotColor(cell, y, b)];
                var pairCost = a == b ? 0 : MixPenalty * Distance(ca, cb);
                for (var step = 0; step <= 16; step++)
                {
                    if (a == b && step > 0)
                    {
                        break;
                    }

                    var t = step / 16.0;
                    double[] m = [ca[0] + ((cb[0] - ca[0]) * t), ca[1] + ((cb[1] - ca[1]) * t), ca[2] + ((cb[2] - ca[2]) * t)];
                    var error = Distance(pixel, m) + (pairCost * (1 - Math.Abs((2 * t) - 1)));
                    if (error < bestError)
                    {
                        bestError = error;
                        bestA = a;
                        bestB = b;
                        bestT = t;
                    }
                }
            }
        }

        return threshold < bestT ? bestB : bestA;
    }

    private static void Spread(double[][] work, int w, int h, int x, int y, double[] err, double factor)
    {
        if (x < 0 || y >= h || x >= w)
        {
            return;
        }

        var p = work[(y * w) + x];
        for (var i = 0; i < 3; i++)
        {
            p[i] = Math.Clamp(p[i] + (err[i] * factor), -32, 287);
        }
    }
}
