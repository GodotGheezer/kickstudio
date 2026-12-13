using KickStudio.Core.Assets;

namespace KickStudio.Core.Tests;

public sealed class PictureImporterTests
{
    private static int Argb(byte colour) => unchecked((int)(0xff000000 | C64Palette.Rgb[colour]));

    /// <summary>Draws sprites side by side as a PNG would hold them (transparent background, multicolour pixels doubled).</summary>
    private static int[] Render(SpriteSheet sheet, IReadOnlyList<Sprite> sprites, out int width)
    {
        width = sprites.Count * Sprite.Width;
        var pixels = new int[width * Sprite.Height];
        for (var i = 0; i < sprites.Count; i++)
        {
            var s = sprites[i];
            for (var y = 0; y < Sprite.Height; y++)
            {
                for (var x = 0; x < Sprite.Width; x++)
                {
                    var v = s.GetPixel(s.Multicolor ? x / 2 : x, y);
                    pixels[(y * width) + (i * Sprite.Width) + x] = v == 0 ? 0 : Argb(SpriteSheet.ColourOf(sheet, s, v));
                }
            }
        }

        return pixels;
    }

    [Fact]
    public void SpritesSurviveARoundTripThroughAPicture()
    {
        var source = new SpriteSheet { BackgroundColor = 0, MultiColor1 = 15, MultiColor2 = 2 };
        var hires = new Sprite { Name = "a", Color = 7 };
        var multi = new Sprite { Name = "b", Multicolor = true, Color = 14 };
        for (var i = 0; i < 21; i++)
        {
            hires.SetPixel(i, i, 1);
            hires.SetPixel(23 - i, i, 1);
            multi.SetPixel(i % 12, i, 1 + (i % 3));
            multi.SetPixel(5, i, 2);
        }

        source.Sprites.AddRange([hires, multi]);
        var pixels = Render(source, source.Sprites, out var width);

        var sheet = new SpriteSheet { BackgroundColor = 0 };
        Assert.Equal(2, PictureImporter.AddSprites(sheet, pixels, width, Sprite.Height, "ship", true));
        Assert.False(sheet.Sprites[0].Multicolor);
        Assert.Equal(7, sheet.Sprites[0].Color);
        Assert.Equal(hires.Data, sheet.Sprites[0].Data);
        Assert.True(sheet.Sprites[1].Multicolor);

        // Same colours on screen, whichever of its three colours each register got.
        var again = Render(sheet, sheet.Sprites, out _);
        Assert.Equal(pixels, again);
        Assert.Equal("ship0", sheet.Sprites[0].Name);
    }

    private static int[] WithWidth(int[] pixels, int width, int newWidth, int height)
    {
        var result = new int[newWidth * height];
        for (var y = 0; y < height; y++)
        {
            Array.Copy(pixels, y * width, result, y * newWidth, width);
        }

        return result;
    }

    [Fact]
    public void EmptyCellsAddNoSpritesAndOpaquePicturesUseTheirCornerColour()
    {
        // Blue background, one white dot in the second sprite.
        var width = 48;
        var pixels = Enumerable.Repeat(Argb(6), width * 21).ToArray();
        pixels[(10 * width) + 30] = Argb(1);
        var sheet = new SpriteSheet();
        Assert.Equal(1, PictureImporter.AddSprites(sheet, pixels, width, 21, "dot", false));
        var s = sheet.Sprites.Single();
        Assert.False(s.Multicolor);
        Assert.Equal(1, s.Color);
        Assert.Equal(1, s.GetPixel(6, 10));
        Assert.Equal(1, s.Data.Sum(b => System.Numerics.BitOperations.PopCount(b)));
    }

    [Fact]
    public void CharsGoInFromTheChosenCharAndPickTheirMode()
    {
        var set = new CharSet { Mode = CharSetMode.Multicolor, BackgroundColor = 0 };
        set.Resize(16);

        // Char 0: a hires white line. Char 1: multicolour stripes of grey, purple and light grey, 2 pixels wide.
        var pixels = new int[16 * 8];
        for (var x = 0; x < 8; x++)
        {
            pixels[(3 * 16) + x] = Argb(1);
        }

        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 8; x++)
            {
                pixels[(y * 16) + 8 + x] = Argb((x / 2) switch { 0 => 12, 1 => 4, 2 => 15, _ => 0 });
            }
        }

        Assert.Equal(2, PictureImporter.AddChars(set, pixels, 16, 8, 14, true));
        Assert.Equal(16, set.Count);
        Assert.Equal(1, set.Colors[14]);                  // hires white
        Assert.Equal(0xff, set.GetChar(14)[3]);
        Assert.True(set.IsMulticolorChar(15));
        Assert.Equal(8 | 4, set.Colors[15]);              // purple is the char's own colour (0-7)
        Assert.Equal(new byte[] { 12, 15 }.Order(), new[] { set.MultiColor1, set.MultiColor2 }.Order());

        // Past the end: the charset grows up to 256 chars.
        Assert.Equal(1, PictureImporter.AddChars(set, pixels.Take(8).Concat(pixels.Skip(16).Take(8)).ToArray(), 8, 2, 16, false));
        Assert.Equal(17, set.Count);
    }

    [Fact]
    public void LockedPaintOnlyUsesTheCellsColours()
    {
        var bitmap = C64Bitmap.CreateDefault(BitmapMode.Hires);
        bitmap.Paint(0, 0, 2, out _);
        Assert.False(bitmap.PaintLocked(2, 0, 7, out var changed));   // a third colour would recolour the cell
        Assert.False(changed);
        Assert.True(bitmap.PaintLocked(2, 0, 2, out changed));
        Assert.True(changed);
        Assert.Equal(2, bitmap.GetColor(0, 0));
        Assert.Equal(2, bitmap.GetColor(2, 0));

        // A locked fill paints only cells that already show the colour.
        var fill = C64Bitmap.CreateDefault(BitmapMode.Hires);
        var first = fill.GetColor(0, 0);
        fill.Paint(0, 0, 3, out _);
        fill.Paint(0, 0, first, out _);  // cell 0 now knows colour 3, cell 1 doesn't
        Assert.Equal(1, fill.Fill(0, 0, 3, locked: true) > 0 ? 1 : 0);
        Assert.Equal(3, fill.GetColor(7, 7));
        Assert.Equal(first, fill.GetColor(8, 0));
    }
}
