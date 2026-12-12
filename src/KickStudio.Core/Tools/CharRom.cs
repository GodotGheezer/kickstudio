namespace KickStudio.Core.Tools;

/// <summary>
/// Finds the C64 character ROM that ships with VICE, so the charset editor can start from the
/// built-in font without KickStudio redistributing it. The ROM is 4 KB: an uppercase/graphics set, then a lowercase set.
/// </summary>
public static class CharRom
{
    public const int Size = 4096;

    private static readonly string[] FileNames = ["chargen-901225-01.bin", "chargen"];

    public static string? Find(string? vicePath)
    {
        var dirs = new List<string>();
        if (!string.IsNullOrEmpty(vicePath))
        {
            var exeDir = Path.GetDirectoryName(Path.GetFullPath(vicePath));
            if (exeDir is not null)
            {
                dirs.Add(Path.Combine(exeDir, "C64"));
                if (Path.GetDirectoryName(exeDir) is { } root)
                {
                    dirs.Add(Path.Combine(root, "C64"));
                    dirs.Add(Path.Combine(root, "share", "vice", "C64"));
                }
            }
        }

        dirs.Add("/usr/share/vice/C64");
        dirs.Add("/usr/lib/vice/C64");
        dirs.Add("/usr/local/share/vice/C64");
        dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "vice", "C64"));

        return dirs.SelectMany(d => FileNames.Select(f => Path.Combine(d, f)))
            .FirstOrDefault(p => File.Exists(p) && new FileInfo(p).Length == Size);
    }
}
