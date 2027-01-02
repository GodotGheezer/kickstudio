using System.Text;
using KickStudio.Core.Build;
using KickStudio.Core.Projects;
using KickStudio.Core.Sound;

namespace KickStudio.Core.Assets;

/// <summary>
/// Exports every asset in the project into build/gen before a build: a .bin and an .asm include per asset,
/// plus gen/assets.asm that imports them all. Files are only rewritten when their content changes.
/// </summary>
public static class AssetPipeline
{
    public const string AssetsInclude = "assets.asm";

    /// <summary>Every asset file extension the pipeline exports.</summary>
    public static readonly string[] Extensions =
    [
        SpriteSheet.Extension, CharSet.Extension, TileMap.Extension, PetsciiScreen.Extension, C64Bitmap.Extension, Song.Extension, SoundBank.Extension,
    ];

    /// <param name="project">The project to export.</param>
    /// <param name="replacements">Unsaved editor buffers: original path to temporary file path.</param>
    public static IReadOnlyList<Diagnostic> Run(KickProject project, IReadOnlyDictionary<string, string>? replacements = null)
    {
        Directory.CreateDirectory(project.GeneratedDirectory);
        return Run(project, replacements, (name, content) => WriteIfChanged(Path.Combine(project.GeneratedDirectory, name), content));
    }

    /// <summary>
    /// The files a build would write to build/gen, made in memory without touching the disk (for editor completion).
    /// Keyed by file name; only the .asm includes are kept.
    /// </summary>
    public static IReadOnlyDictionary<string, string> GenerateIncludes(KickProject project)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Run(project, null, (name, content) =>
        {
            if (name.EndsWith(".asm", StringComparison.OrdinalIgnoreCase))
            {
                files[name] = Encoding.UTF8.GetString(content);
            }
        });
        return files;
    }

    private static IReadOnlyList<Diagnostic> Run(KickProject project, IReadOnlyDictionary<string, string>? replacements, Action<string, byte[]> write)
    {
        // Bitmaps sit at fixed addresses, so everything placed automatically in the same segment must skip them.
        var reserved = new List<(string Include, int Start, int End)>();
        foreach (var path in FindAssets(project, C64Bitmap.Extension))
        {
            try
            {
                var include = IncludeName(project, path, C64Bitmap.Extension);
                reserved.AddRange(BitmapExporter.ReservedRanges(C64Bitmap.Load(path)).Select(r => (include, r.Start, r.End)));
            }
            catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidDataException or UnauthorizedAccessException)
            {
                // Reported when the bitmap itself is exported below.
            }
        }

        var segments = reserved.Count > 0 ? AssetSegments.Read(project, AssetsIncludes(project), replacements) : null;
        if (project.IsConverted)
        {
            // KickStudio wrote this source, so a bitmap that it doesn't import isn't in the program. Its own layout doesn't count on
            // assets that make room for one.
            reserved.RemoveAll(r => !segments!.Imports(r.Include));
        }

        try
        {
            return Export(project, write, include => AssetNames.SetReserved(reserved
                .Where(r => segments!.MayShareMemory(include, r.Include))
                .Select(r => (r.Start, r.End))));
        }
        finally
        {
            AssetNames.SetReserved(null);
        }
    }

    /// <summary>The include a build writes for a graphics asset or for one of several songs.</summary>
    internal static string IncludeName(KickProject project, string path, string extension) =>
        GeneratedStem(project, path, extension) + Path.ChangeExtension(extension, ".asm");

    /// <summary>What assets.asm imports. With several songs, their own includes are left out.</summary>
    private static List<string> AssetsIncludes(KickProject project) =>
    [
        .. Extensions.Where(e => e is not (Song.Extension or SoundBank.Extension))
            .SelectMany(e => FindAssets(project, e).Select(path => IncludeName(project, path, e))),
        SoundExporter.FileName,
    ];

    /// <param name="project">The project to export.</param>
    /// <param name="write">Takes each generated file.</param>
    /// <param name="reserveFor">Called with an include's name before it is made, to set the memory it must skip.</param>
    private static IReadOnlyList<Diagnostic> Export(KickProject project, Action<string, byte[]> write, Action<string> reserveFor)
    {
        var labels = AssetLabels.Resolve(project);
        var diagnostics = new List<Diagnostic>(labels.Diagnostics);
        var imports = new List<string>();

        // Always written, and not imported by assets.asm: code imports it at the top, before it uses the names.
        write(HardwareSource.FileName, Encoding.UTF8.GetBytes(HardwareSource.ToAssembly()));

        foreach (var path in FindAssets(project, SpriteSheet.Extension))
        {
            var relative = Path.GetRelativePath(project.RootDirectory, path).Replace('\\', '/');
            try
            {
                var sheet = SpriteSheet.Load(path);
                var baseName = Path.GetFileName(path)[..^SpriteSheet.Extension.Length];
                var stem = GeneratedStem(project, path, SpriteSheet.Extension);
                var binName = stem + ".sprites.bin";
                var asmName = stem + ".sprites.asm";
                reserveFor(asmName);
                write(binName, SpriteExporter.ToBinary(sheet));
                write(asmName,
                    Encoding.UTF8.GetBytes(SpriteExporter.ToAssembly(sheet, baseName, binName, relative, labels.For(path))));
                imports.Add(asmName);
            }
            catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidDataException or UnauthorizedAccessException)
            {
                diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, $"Could not export {relative}: {ex.Message}", path, 1, 1, 1, 1));
            }
        }

        if (FindAssets(project, SpriteSheet.Extension).Any())
        {
            // Not imported by assets.asm: game code imports it where the code should go.
            write(MultiplexerSource.FileName, Encoding.UTF8.GetBytes(MultiplexerSource.ToAssembly()));
        }

        foreach (var path in FindAssets(project, CharSet.Extension))
        {
            var relative = Path.GetRelativePath(project.RootDirectory, path).Replace('\\', '/');
            try
            {
                var set = CharSet.Load(path);
                var baseName = Path.GetFileName(path)[..^CharSet.Extension.Length];
                var stem = GeneratedStem(project, path, CharSet.Extension);
                var binName = stem + ".charset.bin";
                var colorsName = stem + ".charset.colors.bin";
                var asmName = stem + ".charset.asm";
                reserveFor(asmName);
                write(binName, set.Data);
                write(colorsName, set.Colors);
                write(asmName,
                    Encoding.UTF8.GetBytes(CharSetExporter.ToAssembly(set, baseName, binName, colorsName, relative, labels.For(path))));
                imports.Add(asmName);
            }
            catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidDataException or UnauthorizedAccessException)
            {
                diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, $"Could not export {relative}: {ex.Message}", path, 1, 1, 1, 1));
            }
        }

        foreach (var path in FindAssets(project, TileMap.Extension))
        {
            var relative = Path.GetRelativePath(project.RootDirectory, path).Replace('\\', '/');
            try
            {
                var map = TileMap.Load(path);
                var charsetPath = map.CharsetPath(path);
                var set = charsetPath is not null && File.Exists(charsetPath) ? CharSet.Load(charsetPath) : null;
                var baseName = Path.GetFileName(path)[..^TileMap.Extension.Length];
                var stem = GeneratedStem(project, path, TileMap.Extension);
                var files = new TileMapExporter.Files(stem + ".map.tiles.bin", stem + ".map.colors.bin", stem + ".map.flags.bin", stem + ".map.bin");
                var asmName = stem + ".map.asm";
                reserveFor(asmName);
                write(files.Tiles, map.TileCharBytes());
                write(files.Colors, map.TileColorBytes(set));
                write(files.Flags, map.TileFlagBytes());
                write(files.Map, map.MapBytes());
                write(asmName,
                    Encoding.UTF8.GetBytes(TileMapExporter.ToAssembly(map, baseName, files, relative, labels.For(path))));
                imports.Add(asmName);
                if (charsetPath is not null && set is null)
                {
                    diagnostics.Add(new Diagnostic(DiagnosticSeverity.Warning, $"{relative} uses charset {map.Charset}, which was not found; tile colors default to light blue.", path, 1, 1, 1, 1));
                }
            }
            catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidDataException or UnauthorizedAccessException)
            {
                diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, $"Could not export {relative}: {ex.Message}", path, 1, 1, 1, 1));
            }
        }

        foreach (var path in FindAssets(project, PetsciiScreen.Extension))
        {
            var relative = Path.GetRelativePath(project.RootDirectory, path).Replace('\\', '/');
            try
            {
                var screen = PetsciiScreen.Load(path);
                var baseName = Path.GetFileName(path)[..^PetsciiScreen.Extension.Length];
                var stem = GeneratedStem(project, path, PetsciiScreen.Extension);
                var charsName = stem + ".screen.bin";
                var colorsName = stem + ".screen.colors.bin";
                var asmName = stem + ".screen.asm";
                reserveFor(asmName);
                write(charsName, screen.Chars);
                write(colorsName, screen.Colors);
                write(asmName,
                    Encoding.UTF8.GetBytes(PetsciiScreenExporter.ToAssembly(screen, baseName, charsName, colorsName, relative, labels.For(path), screen.CharsetPath(path) is { } used ? labels.For(used) : null)));
                imports.Add(asmName);
                if (screen.CharsetPath(path) is { } charsetPath && !File.Exists(charsetPath))
                {
                    diagnostics.Add(new Diagnostic(DiagnosticSeverity.Warning, $"{relative} uses charset {screen.Charset}, which was not found.", path, 1, 1, 1, 1));
                }
            }
            catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidDataException or UnauthorizedAccessException)
            {
                diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, $"Could not export {relative}: {ex.Message}", path, 1, 1, 1, 1));
            }
        }

        foreach (var path in FindAssets(project, C64Bitmap.Extension))
        {
            var relative = Path.GetRelativePath(project.RootDirectory, path).Replace('\\', '/');
            try
            {
                var bitmap = C64Bitmap.Load(path);
                var baseName = Path.GetFileName(path)[..^C64Bitmap.Extension.Length];
                var stem = GeneratedStem(project, path, C64Bitmap.Extension);
                var files = new BitmapExporter.Files(stem + ".bitmap.bin", stem + ".bitmap.screen.bin", stem + ".bitmap.colors.bin");
                var asmName = stem + ".bitmap.asm";
                var asm = BitmapExporter.ToAssembly(bitmap, baseName, files, relative, labels.For(path));
                write(files.Bitmap, bitmap.Bitmap);
                write(files.Screen, bitmap.IsFli ? FliScreenFile(bitmap) : bitmap.Screen);
                write(files.Colors, bitmap.ColorRam);
                write(asmName, Encoding.UTF8.GetBytes(asm));
                imports.Add(asmName);
            }
            catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidDataException or UnauthorizedAccessException)
            {
                diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, $"Could not export {relative}: {ex.Message}", path, 1, 1, 1, 1));
            }
        }

        ExportSound(project, imports, diagnostics, write, reserveFor);

        var include = new StringBuilder();
        include.AppendLine("// Generated by KickStudio: imports every asset in the project. Rewritten on every build.");
        include.AppendLine("#importonce");
        foreach (var name in imports)
        {
            include.AppendLine($"#import \"{name}\"");
        }

        write(AssetsInclude, Encoding.UTF8.GetBytes(include.ToString()));
        return diagnostics;
    }

    /// <summary>
    /// One song and every sound bank become one sound.asm with the player. With several songs, sound.asm has the player and
    /// the banks, and each song becomes a .song.asm include and a .prg that code imports or loads from disk as it needs them.
    /// </summary>
    private static void ExportSound(KickProject project, List<string> imports, List<Diagnostic> diagnostics, Action<string, byte[]> write, Action<string> reserveFor)
    {
        var songPaths = FindAssets(project, Song.Extension).ToList();
        var banks = FindAssets(project, SoundBank.Extension).ToList();
        if (songPaths.Count == 0 && banks.Count == 0)
        {
            return;
        }

        string Relative(string path) => Path.GetRelativePath(project.RootDirectory, path).Replace('\\', '/');
        var all = songPaths.Concat(banks).ToList();
        var sources = string.Join(", ", all.Select(Relative));
        var current = all[0];
        try
        {
            var songs = new List<Song>();
            foreach (var path in songPaths)
            {
                current = path;
                songs.Add(Song.Load(path));
            }

            var soundBanks = new List<SoundBank>();
            foreach (var path in banks)
            {
                current = path;
                soundBanks.Add(SoundBank.Load(path));
            }

            current = all[0];
            string asm;
            reserveFor(SoundExporter.FileName);
            if (songs.Count > 1)
            {
                var ids = SongIds(songPaths);
                var data = new List<SongData>();
                for (var i = 0; i < songs.Count; i++)
                {
                    current = songPaths[i];
                    data.Add(new SongData(songs[i], ids[i]));
                }

                current = songPaths[0];
                SongData.NameTunes(data);
                asm = SoundExporter.ToSharedAssembly(data, soundBanks, sources);
                for (var i = 0; i < songs.Count; i++)
                {
                    var stem = GeneratedStem(project, songPaths[i], Song.Extension);
                    reserveFor(stem + ".song.asm");
                    write(stem + ".prg", data[i].ToPrg());
                    write(stem + ".song.asm", Encoding.UTF8.GetBytes(data[i].ToAssembly(stem + ".prg", Relative(songPaths[i]))));
                    if (songs[i].Timing != songs[0].Timing)
                    {
                        diagnostics.Add(new Diagnostic(DiagnosticSeverity.Warning, $"{Relative(songPaths[i])} and {Relative(songPaths[0])} have different Timing settings. The songs share one player, so it uses Auto.", songPaths[i], 1, 1, 1, 1));
                    }

                    if (songs[i].KeepPalTempo != songs[0].KeepPalTempo)
                    {
                        diagnostics.Add(new Diagnostic(DiagnosticSeverity.Warning, $"{Relative(songPaths[i])} and {Relative(songPaths[0])} have different PAL tempo on NTSC settings. The songs share one player, so it uses the setting of {Relative(songPaths[0])}.", songPaths[i], 1, 1, 1, 1));
                    }
                }
            }
            else
            {
                var song = songs.FirstOrDefault();
                asm = SoundExporter.ToAssembly(SoundTables.Compile(song, soundBanks), sources, song?.Address);
            }

            write(SoundExporter.FileName, Encoding.UTF8.GetBytes(asm));
            imports.Add(SoundExporter.FileName);
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidDataException or UnauthorizedAccessException)
        {
            diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, $"Could not export {Relative(current)}: {ex.Message}", current, 1, 1, 1, 1));
        }
    }

    /// <summary>The name each song has in labels, from its file name: assets/boss.song.json gives boss.</summary>
    private static List<string> SongIds(IEnumerable<string> paths) =>
        AssetNames.UniqueIdentifiers(paths.Select(p => Path.GetFileName(p)[..^Song.Extension.Length]));

    /// <summary>The song's name in labels when the project has several songs, or null when it is the only one.</summary>
    public static string? SongId(KickProject project, string path)
    {
        var songs = FindAssets(project, Song.Extension).ToList();
        var index = songs.FindIndex(p => string.Equals(Path.GetFullPath(p), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase));
        return songs.Count > 1 && index >= 0 ? SongIds(songs)[index] : null;
    }

    /// <summary>
    /// Every song's names in code by full path, or none when the project has fewer than two songs. With
    /// <paramref name="renamedFrom"/>, as they would be if that file were called <paramref name="renamedTo"/>
    /// (it is still listed under its present path).
    /// </summary>
    internal static IReadOnlyDictionary<string, SongData> SongNames(KickProject project, string? renamedFrom = null, string? renamedTo = null)
    {
        string NameOf(string path) => renamedTo is not null && string.Equals(path, renamedFrom, StringComparison.OrdinalIgnoreCase) ? renamedTo : path;
        var result = new Dictionary<string, SongData>(StringComparer.OrdinalIgnoreCase);
        var paths = FindAssets(project, Song.Extension).Select(Path.GetFullPath).OrderBy(NameOf, StringComparer.OrdinalIgnoreCase).ToList();
        if (paths.Count < 2)
        {
            return result;
        }

        var ids = SongIds(paths.Select(NameOf));
        var songs = paths.Select((path, i) => new SongData(Song.Load(path), ids[i])).ToList();
        SongData.NameTunes(songs);
        for (var i = 0; i < songs.Count; i++)
        {
            result[paths[i]] = songs[i];
        }

        return result;
    }

    /// <summary>The 8 FLI screens, each padded to the 1 KB the VIC-II steps through.</summary>
    private static byte[] FliScreenFile(C64Bitmap bitmap)
    {
        var bytes = new byte[8 * 1024];
        for (var n = 0; n < 8; n++)
        {
            Array.Copy(bitmap.FliScreens!, n * C64Bitmap.Cells, bytes, n * 1024, C64Bitmap.Cells);
        }

        return bytes;
    }

    public static IEnumerable<string> FindAssets(KickProject project, string extension)
    {
        var output = project.OutputDirectory + Path.DirectorySeparatorChar;
        return Directory.EnumerateFiles(project.RootDirectory, "*" + extension, SearchOption.AllDirectories)
            .Where(p => !p.StartsWith(output, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>assets/enemies/bat.sprites.json becomes "enemies_bat", so files in different folders don't collide.</summary>
    internal static string GeneratedStem(KickProject project, string path, string extension)
    {
        var relative = Path.GetRelativePath(project.RootDirectory, path)[..^extension.Length];
        var parts = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToList();
        if (parts.Count > 1 && parts[0].Equals("assets", StringComparison.OrdinalIgnoreCase))
        {
            parts.RemoveAt(0);
        }

        return string.Join('_', parts);
    }

    private static void WriteIfChanged(string path, byte[] content)
    {
        if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(content))
        {
            return;
        }

        File.WriteAllBytes(path, content);
    }
}
