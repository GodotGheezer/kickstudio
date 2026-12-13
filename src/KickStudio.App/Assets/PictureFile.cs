using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Platform.Storage;

namespace KickStudio.App.Assets;

/// <summary>Opens a picture for the sprite and charset importers: 0xAARRGGBB pixels with straight (not premultiplied) colour.</summary>
internal static class PictureFile
{
    public static readonly string[] Patterns = ["*.png", "*.gif", "*.bmp", "*.jpg", "*.jpeg"];

    public static async Task<string?> PickAsync(Control owner, string title)
    {
        if (TopLevel.GetTopLevel(owner) is not { } top)
        {
            return null;
        }

        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            FileTypeFilter =
            [
                new FilePickerFileType("Pictures") { Patterns = Patterns },
                new FilePickerFileType("All files") { Patterns = ["*"] },
            ],
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    public static int[] Decode(string path, out int width, out int height)
    {
        using var source = new Avalonia.Media.Imaging.Bitmap(path);
        width = source.PixelSize.Width;
        height = source.PixelSize.Height;
        var pixels = new int[width * height];
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            source.CopyPixels(new PixelRect(0, 0, width, height), handle.AddrOfPinnedObject(), pixels.Length * 4, width * 4);
        }
        finally
        {
            handle.Free();
        }

        var rgba = source.Format == PixelFormat.Rgba8888;
        var premultiplied = source.AlphaFormat == AlphaFormat.Premul;
        for (var i = 0; i < pixels.Length; i++)
        {
            var p = pixels[i];
            int a = (p >> 24) & 255, c0 = (p >> 16) & 255, c1 = (p >> 8) & 255, c2 = p & 255;
            var (r, g, b) = rgba ? (c2, c1, c0) : (c0, c1, c2);
            if (premultiplied && a > 0 && a < 255)
            {
                r = Math.Min(255, r * 255 / a);
                g = Math.Min(255, g * 255 / a);
                b = Math.Min(255, b * 255 / a);
            }

            pixels[i] = (a << 24) | (r << 16) | (g << 8) | b;
        }

        return pixels;
    }
}
