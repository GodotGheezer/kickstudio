using KickStudio.Core.Assets;
using KickStudio.Core.Projects;
using KickStudio.Core.Sound;

namespace KickStudio.Core.Basic;

/// <summary>A generated include that a program can use.</summary>
/// <param name="Label">What its names in the generated code begin with.</param>
/// <param name="File">The include in build/gen.</param>
/// <param name="VideoSize">For sprites and charsets, which the VIC-II reads: their size in bytes. Otherwise 0.</param>
/// <param name="Reserved">For a bitmap, which has a fixed address: the memory it uses.</param>
public sealed record KsbInclude(string Label, string File, int VideoSize, IReadOnlyList<(int Start, int End)> Reserved);

public sealed record KsbSpriteImage(string Name, int Color, bool Multicolor);

/// <param name="Frames">The sprites of the animation, as indexes into the sheet.</param>
public sealed record KsbAnimation(string Name, IReadOnlyList<int> Frames);

public sealed record KsbSpriteSheet(KsbInclude Include, IReadOnlyList<KsbSpriteImage> Sprites, IReadOnlyList<KsbAnimation> Animations);

/// <summary>A PETSCII screen or a bitmap.</summary>
/// <param name="Include">Its include.</param>
/// <param name="IsBitmap">True for a bitmap.</param>
/// <param name="Charset">The include of the charset a screen uses, if any.</param>
/// <param name="CodeSize">The size of its show macro.</param>
/// <param name="Problem">Why SHOW can't show it, or null.</param>
public sealed record KsbPicture(KsbInclude Include, bool IsBitmap, KsbInclude? Charset, int CodeSize, string? Problem);

/// <param name="Include">Its include.</param>
/// <param name="Charset">The include of the map's charset, or null for the C64's own.</param>
/// <param name="Rows">How many screen rows the map takes when drawn.</param>
/// <param name="HasFlags">Whether some tile has flags.</param>
/// <param name="CodeSize">The size of its draw macro.</param>
/// <param name="Problem">Why DRAW can't draw it, or null.</param>
public sealed record KsbMap(KsbInclude Include, KsbInclude? Charset, int Rows, bool HasFlags, int CodeSize, string? Problem);

/// <param name="Label">The constant with the tune's number.</param>
/// <param name="Song">The song it is in, when the project has several.</param>
public sealed record KsbTune(string Label, KsbInclude? Song);

/// <summary>
/// The project's assets by the names they have in KickStudio BASIC: the label they have in assembly code, in capitals. The
/// parts of a sprite sheet follow a dot, as in SPRITES.SHIP.
/// </summary>
public sealed class KsbAssets
{
    public static readonly KsbAssets None = new();

    private readonly Dictionary<string, KsbSpriteSheet> _sheets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, KsbPicture> _pictures = new(StringComparer.Ordinal);
    private readonly Dictionary<string, KsbMap> _maps = new(StringComparer.Ordinal);
    private readonly Dictionary<string, KsbTune> _tunes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _effects = new(StringComparer.Ordinal);
    private readonly List<KsbInclude> _includes = [];

    private KsbAssets()
    {
    }

    public IReadOnlyDictionary<string, KsbSpriteSheet> Sheets => _sheets;

    public IReadOnlyDictionary<string, KsbPicture> Pictures => _pictures;

    public IReadOnlyDictionary<string, KsbMap> Maps => _maps;

    public IReadOnlyDictionary<string, KsbTune> Tunes => _tunes;

    /// <summary>The constant with the number of each sound effect, by name.</summary>
    public IReadOnlyDictionary<string, string> Effects => _effects;

    /// <summary>Every include, in the order they go into memory: what the VIC-II reads first, bitmaps last.</summary>
    public IReadOnlyList<KsbInclude> Includes => _includes;

    /// <summary>Reads the assets of a project. One that can't be read is left out, because the build reports it.</summary>
    public static KsbAssets Read(KickProject project)
    {
        var result = new KsbAssets();
        var labels = AssetLabels.Resolve(project);
        result.ReadGraphics(project, labels);
        result.ReadSound(project);
        return result;
    }

    private static void Each(KickProject project, string extension, Action<string> read)
    {
        foreach (var path in AssetPipeline.FindAssets(project, extension))
        {
            try
            {
                read(path);
            }
            catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidDataException or UnauthorizedAccessException)
            {
                // The export says what is wrong with the file.
            }
        }
    }

    private void ReadGraphics(KickProject project, AssetLabels labels)
    {
        var charsets = new Dictionary<string, KsbInclude>(StringComparer.OrdinalIgnoreCase);
        KsbInclude Include(string path, string extension, int videoSize = 0, IReadOnlyList<(int, int)>? reserved = null)
        {
            var include = new KsbInclude(labels.For(path)!, AssetPipeline.IncludeName(project, path, extension), videoSize, reserved ?? []);
            _includes.Add(include);
            return include;
        }

        KsbInclude? CharsetOf(string? path) => path is null ? null : charsets.GetValueOrDefault(Path.GetFullPath(path));

        Each(project, SpriteSheet.Extension, path =>
        {
            var sheet = SpriteSheet.Load(path);
            var names = AssetNames.UniqueIdentifiers(sheet.Sprites.Select(s => s.Name));
            var animationNames = AssetNames.UniqueIdentifiers(sheet.Animations.Select(a => a.Name));
            var include = Include(path, SpriteSheet.Extension, sheet.Sprites.Count * 64);
            _sheets[Name(include)] = new KsbSpriteSheet(
                include,
                [.. sheet.Sprites.Select((s, i) => new KsbSpriteImage(names[i], s.Color, s.Multicolor))],
                [.. sheet.Animations.Select((a, i) => new KsbAnimation(animationNames[i], [.. a.Frames.Where(f => f >= 0 && f < sheet.Sprites.Count)]))]);
        });
        Each(project, CharSet.Extension, path => charsets[Path.GetFullPath(path)] = Include(path, CharSet.Extension, CharSet.Load(path).Data.Length));
        Each(project, TileMap.Extension, path =>
        {
            var map = TileMap.Load(path);
            var include = Include(path, TileMap.Extension);
            var assembly = TileMapExporter.ToAssembly(map, "x", new TileMapExporter.Files("x", "x", "x", "x"), "x", "x");
            _maps[Name(include)] = new KsbMap(
                include,
                CharsetOf(map.CharsetPath(path)),
                Math.Min(TileMapExporter.DrawSize(map).Rows * map.TileHeight, TileMapExporter.ScreenRows),
                assembly.Contains("x_char_flags:", StringComparison.Ordinal),
                KsbCode.SizeOf(assembly),
                TileMapExporter.CanDraw(map) ? null : "is too big to draw at once. Store it by rows, or use fewer tiles");
        });
        Each(project, PetsciiScreen.Extension, path =>
        {
            var screen = PetsciiScreen.Load(path);
            var include = Include(path, PetsciiScreen.Extension);
            var assembly = PetsciiScreenExporter.ToAssembly(screen, "x", "x", "x", "x", "x");
            _pictures[Name(include)] = new KsbPicture(include, false, CharsetOf(screen.CharsetPath(path)), KsbCode.SizeOf(assembly),
                screen.Width == PetsciiScreen.DefaultWidth && screen.Height == PetsciiScreen.DefaultHeight ? null
                    : $"is {screen.Width} x {screen.Height}. SHOW needs a full screen of {PetsciiScreen.DefaultWidth} x {PetsciiScreen.DefaultHeight}");
        });
        Each(project, C64Bitmap.Extension, path =>
        {
            var bitmap = C64Bitmap.Load(path);
            var reserved = BitmapExporter.ReservedRanges(bitmap).ToList();
            var include = Include(path, C64Bitmap.Extension, reserved: reserved);
            _pictures[Name(include)] = new KsbPicture(include, true, null, bitmap.IsFli ? 0 : KsbCode.SizeOf(BitmapExporter.ToAssembly(bitmap, "x", new BitmapExporter.Files("x", "x", "x"), "x", "x")),
                bitmap.IsFli ? "is an FLI or AFLI picture, which SHOW can't show yet"
                    : reserved.Any(r => r.End >= KsbConverter.EndOfMemory) ? "is above $cfff, where a BASIC program can't read its colours. Give it the address $6000"
                    : null);
        });
    }

    private void ReadSound(KickProject project)
    {
        var songs = AssetPipeline.SongNames(project);
        var paths = AssetPipeline.FindAssets(project, Song.Extension).ToList();
        var hasSound = paths.Count > 0;
        if (paths.Count == 1)
        {
            Each(project, Song.Extension, path =>
            {
                foreach (var name in AssetNames.UniqueIdentifiers(SoundTables.Compile(Song.Load(path), []).SubtuneNames))
                {
                    _tunes[name.ToUpperInvariant()] = new KsbTune("SUBTUNE_" + name.ToUpperInvariant(), null);
                }
            });
        }

        // With several songs a tune is SONG.TUNE, or just TUNE when only one song has it.
        var plain = new List<(string Name, KsbTune Tune)>();
        foreach (var path in paths.Where(p => songs.ContainsKey(Path.GetFullPath(p))))
        {
            var song = songs[Path.GetFullPath(path)];
            var include = new KsbInclude("song_" + song.Id, Path.ChangeExtension(AssetPipeline.IncludeName(project, path, Song.Extension), null) + ".asm", 0, []);
            _includes.Add(include);
            var names = AssetNames.UniqueIdentifiers(song.Tables.SubtuneNames);
            for (var i = 0; i < names.Count; i++)
            {
                var tune = new KsbTune(song.TuneLabels[i], include);
                _tunes[$"{song.Id}.{names[i]}".ToUpperInvariant()] = tune;
                plain.Add((names[i].ToUpperInvariant(), tune));
            }
        }

        foreach (var group in plain.GroupBy(p => p.Name).Where(g => g.Count() == 1))
        {
            _tunes.TryAdd(group.Key, group.First().Tune);
        }

        var banks = new List<SoundBank>();
        Each(project, SoundBank.Extension, path =>
        {
            banks.Add(SoundBank.Load(path));
            hasSound = true;
        });
        if (banks.Count > 0)
        {
            foreach (var name in AssetNames.UniqueIdentifiers(SoundTables.Compile(null, banks).SfxNames))
            {
                _effects[name.ToUpperInvariant()] = "SFX_" + name.ToUpperInvariant();
            }
        }

        if (hasSound)
        {
            Sound = new KsbInclude("sound", SoundExporter.FileName, 0, []);
            _includes.Add(Sound);
        }
    }

    /// <summary>The sound player with the effects, if the project has sound.</summary>
    public KsbInclude? Sound { get; private set; }

    private static string Name(KsbInclude include) => include.Label.ToUpperInvariant();

    /// <summary>Every name that can follow a command, with what it is, for the editor.</summary>
    public IEnumerable<(string Name, string Description)> Names() =>
    [
        .. _sheets.SelectMany(s => s.Value.Sprites.Select(p => ($"{s.Key}.{p.Name.ToUpperInvariant()}", "Sprite"))),
        .. _sheets.SelectMany(s => s.Value.Animations.Select(a => ($"{s.Key}.{a.Name.ToUpperInvariant()}", $"Animation with {a.Frames.Count} frames: {s.Key}.{a.Name.ToUpperInvariant()}(F)"))),
        .. _pictures.Select(p => (p.Key, p.Value.IsBitmap ? "Bitmap, for SHOW" : "PETSCII screen, for SHOW")),
        .. _maps.Select(m => (m.Key, $"Map of {m.Value.Rows} rows, for DRAW")),
        .. _tunes.Keys.Select(t => (t, "Tune, for MUSIC")),
        .. _effects.Keys.Select(e => (e, "Sound effect, for SOUND")),
    ];
}
