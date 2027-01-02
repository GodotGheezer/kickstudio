using KickStudio.Core.Assets;
using KickStudio.Core.Projects;
using KickStudio.Core.Sound;

namespace KickStudio.Core.Basic;

/// <summary>A generated include that a program can use.</summary>
/// <param name="Label">What its names in the generated code begin with.</param>
/// <param name="File">The include in build/gen.</param>
/// <param name="VideoSize">For sprites and charsets, which the VIC-II reads: their size in bytes. Otherwise 0.</param>
/// <param name="Reserved">For a bitmap, which has a fixed address: the memory it uses.</param>
public sealed record KsbInclude(string Label, string File, int VideoSize, IReadOnlyList<(int Start, int End)> Reserved)
{
    /// <summary>How much memory all of it takes.</summary>
    public int Size { get; init; }

    public bool IsCharset { get; init; }

    /// <summary>True for a charset in multicolor or ECM, whose characters share the colors in $d022 to $d024.</summary>
    public bool HasSharedColors { get; init; }

    public bool IsSong { get; init; }

    /// <summary>Its source, for one that isn't written as the include in build/gen is.</summary>
    public string? Source { get; init; }

    /// <summary>True for a bitmap below the KERNAL's ROM.</summary>
    public bool IsHigh => Reserved is [{ Start: >= KsbConverter.EndOfMemory }, ..];

    /// <summary>The lines that put it into memory.</summary>
    public string Import => Source ?? $"#import \"{File}\"";

    /// <summary>The address of its own, for one that has one and isn't a bitmap.</summary>
    public int? Address { get; init; }

    public bool IsFixed => Address is not null;
}

/// <param name="Box">Left, top, width and height of what is drawn in it.</param>
public sealed record KsbSpriteImage(string Name, int Color, bool Multicolor, (int Left, int Top, int Width, int Height) Box);

/// <param name="Frames">The sprites of the animation, as indexes into the sheet.</param>
/// <param name="OfObjects">True when the frames are indexes of objects instead.</param>
public sealed record KsbAnimation(string Name, IReadOnlyList<int> Frames, bool OfObjects);

/// <summary>An object of several sprites.</summary>
/// <param name="Parts">The index of each sprite, and where it is from the object's corner. Those in front come first.</param>
public sealed record KsbSpriteObject(string Name, IReadOnlyList<(int Sprite, int X, int Y)> Parts);

public sealed record KsbSpriteSheet(KsbInclude Include, IReadOnlyList<KsbSpriteImage> Sprites, IReadOnlyList<KsbAnimation> Animations)
{
    public IReadOnlyList<KsbSpriteObject> Objects { get; init; } = [];

    /// <summary>The two colors that its multicolor sprites share.</summary>
    public (int First, int Second) SharedColors { get; init; }
}

/// <summary>A PETSCII screen or a bitmap.</summary>
/// <param name="Include">Its include.</param>
/// <param name="IsBitmap">True for a bitmap.</param>
/// <param name="Charset">The include of the charset a screen uses, if any.</param>
/// <param name="CodeSize">The size of its show macro.</param>
/// <param name="Problem">Why SHOW can't show it, or null.</param>
public sealed record KsbPicture(KsbInclude Include, bool IsBitmap, KsbInclude? Charset, int CodeSize, string? Problem)
{
    /// <summary>For a bitmap below the KERNAL's ROM: where its colors are, which don't fit there.</summary>
    public KsbInclude? Colors { get; init; }

    /// <summary>The picture itself and its address, for a bitmap that SHOW can show.</summary>
    public C64Bitmap? Bitmap { get; init; }

    public int Address { get; init; }

    public IEnumerable<KsbInclude> Includes => Colors is null ? [Include] : [Include, Colors];
}

/// <param name="Include">Its include.</param>
/// <param name="Charset">The include of the map's charset, or null for the C64's own.</param>
/// <param name="Rows">How many screen rows the map takes when drawn.</param>
/// <param name="HasFlags">Whether some tile has flags.</param>
/// <param name="CodeSize">The size of its draw macro.</param>
/// <param name="Problem">Why DRAW can't draw it, or null.</param>
/// <param name="Tiles">The map itself.</param>
/// <param name="Color">The color of every character in the map, or null when there are several.</param>
public sealed record KsbMap(KsbInclude Include, KsbInclude? Charset, int Rows, bool HasFlags, int CodeSize, string? Problem, TileMap Tiles, int? Color)
{
    /// <summary>The color of every character in all its tiles, also the ones that only TILE puts into the map, or null.</summary>
    public int? TileColor { get; init; }

    /// <summary>The width of the whole map in characters.</summary>
    public int Columns => Tiles.MapWidth * Tiles.TileWidth;

    /// <summary>The height of the whole map in characters.</summary>
    public int FullRows => Tiles.MapHeight * Tiles.TileHeight;
}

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
    private readonly Dictionary<string, KsbInclude> _charsets = new(StringComparer.Ordinal);
    private readonly Dictionary<string, KsbInclude> _songs = new(StringComparer.Ordinal);
    private readonly List<KsbInclude> _includes = [];

    private KsbAssets()
    {
    }

    public IReadOnlyDictionary<string, KsbSpriteSheet> Sheets => _sheets;

    public IReadOnlyDictionary<string, KsbPicture> Pictures => _pictures;

    public IReadOnlyDictionary<string, KsbMap> Maps => _maps;

    public IReadOnlyDictionary<string, KsbTune> Tunes => _tunes;

    public IReadOnlyDictionary<string, KsbInclude> Charsets => _charsets;

    /// <summary>The songs of a project with several. The data of a lone song is in the sound player.</summary>
    public IReadOnlyDictionary<string, KsbInclude> Songs => _songs;

    /// <summary>The name of a project's only song, which can't be in a part.</summary>
    public string? OnlySong { get; private set; }

    /// <summary>Where the program can load parts from.</summary>
    public KsbPartStorage PartStorage { get; private init; }

    /// <summary>What the program is called on a disk, which no part can be called too.</summary>
    public string ProgramName { get; private init; } = string.Empty;

    /// <summary>The constant with the number of each sound effect, by name.</summary>
    public IReadOnlyDictionary<string, string> Effects => _effects;

    /// <summary>Every include, in the order they go into memory: what the VIC-II reads first, bitmaps last.</summary>
    public IReadOnlyList<KsbInclude> Includes => _includes;

    /// <summary>Reads the assets of a project. One that can't be read is left out, because the build reports it.</summary>
    public static KsbAssets Read(KickProject project)
    {
        var result = new KsbAssets
        {
            PartStorage = project.Manifest.GetOutputFormat() switch
            {
                OutputFormat.D64 => KsbPartStorage.Disk,
                OutputFormat.Crt when project.Manifest.GetCartridgeType() == CartridgeType.MagicDesk => KsbPartStorage.MagicDesk,
                OutputFormat.Crt when project.Manifest.GetCartridgeType() == CartridgeType.EasyFlash => KsbPartStorage.EasyFlash,
                _ => KsbPartStorage.None,
            },
            ProgramName = project.Manifest.OutputName.ToUpperInvariant(),
        };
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
        KsbInclude Include(string path, string extension, int size, int videoSize = 0, IReadOnlyList<(int, int)>? reserved = null, string? address = null, bool sharedColors = false)
        {
            var include = new KsbInclude(labels.For(path)!, AssetPipeline.IncludeName(project, path, extension), videoSize, reserved ?? [])
            {
                Size = size,
                IsCharset = extension == CharSet.Extension,
                HasSharedColors = sharedColors,
                Address = AssetNames.TryParseAddress(address, out var fixedAddress) ? fixedAddress : null,
            };
            _includes.Add(include);
            return include;
        }

        KsbInclude? CharsetOf(string? path) => path is null ? null : charsets.GetValueOrDefault(Path.GetFullPath(path));

        Each(project, SpriteSheet.Extension, path =>
        {
            var sheet = SpriteSheet.Load(path);
            var names = AssetNames.UniqueIdentifiers(sheet.Sprites.Select(s => s.Name));
            var animationNames = AssetNames.UniqueIdentifiers(sheet.Animations.Select(a => a.Name));
            var include = Include(path, SpriteSheet.Extension, (sheet.Sprites.Count * 64) + DataOf(SpriteExporter.ToAssembly(sheet, "x", "x", "x")), sheet.Sprites.Count * 64, address: sheet.Address);
            _sheets[Name(include)] = new KsbSpriteSheet(
                include,
                [.. sheet.Sprites.Select((s, i) => new KsbSpriteImage(names[i], s.Color, s.Multicolor, BoxOf(s)))],
                [.. sheet.Animations.Select((a, i) => new KsbAnimation(animationNames[i], [.. a.Frames.Where(f => f >= 0 && f < (a.OfObjects ? sheet.Objects.Count : sheet.Sprites.Count))], a.OfObjects))])
            {
                Objects = [.. sheet.Objects.Zip(AssetNames.UniqueIdentifiers(sheet.Objects.Select(o => o.Name)), (o, name) => new KsbSpriteObject(name, SpriteExporter.ObjectParts(sheet, o)))],
                SharedColors = (sheet.MultiColor1, sheet.MultiColor2),
            };
        });
        Each(project, CharSet.Extension, path =>
        {
            var set = CharSet.Load(path);
            var include = Include(path, CharSet.Extension, set.Data.Length + set.Colors.Length, set.Data.Length, address: set.Address, sharedColors: set.Mode != CharSetMode.Hires);
            charsets[Path.GetFullPath(path)] = include;
            _charsets[Name(include)] = include;
        });
        Each(project, TileMap.Extension, path =>
        {
            var map = TileMap.Load(path);
            var assembly = TileMapExporter.ToAssembly(map, "x", new TileMapExporter.Files("x", "x", "x", "x"), "x", "x");
            var size = map.TileCharBytes().Length + map.TileColorBytes(null).Length + map.TileFlagBytes().Length + map.MapBytes().Length + DataOf(assembly);
            var include = Include(path, TileMap.Extension, size, address: map.Address);
            _maps[Name(include)] = new KsbMap(
                include,
                CharsetOf(map.CharsetPath(path)),
                Math.Min(TileMapExporter.DrawSize(map).Rows * map.TileHeight, TileMapExporter.ScreenRows),
                assembly.Contains("x_char_flags:", StringComparison.Ordinal),
                KsbCode.SizeOf(assembly),
                TileMapExporter.CanDraw(map) ? null : "is too big to draw at once. Store it by rows, or use fewer tiles",
                map,
                OnlyColor(map, map.CharsetPath(path), map.Map.Distinct()))
            {
                TileColor = OnlyColor(map, map.CharsetPath(path), Enumerable.Range(0, map.Tiles.Count).Select(t => (byte)t)),
            };
        });
        Each(project, PetsciiScreen.Extension, path =>
        {
            var screen = PetsciiScreen.Load(path);
            var include = Include(path, PetsciiScreen.Extension, screen.Chars.Length + screen.Colors.Length, address: screen.Address);
            var assembly = PetsciiScreenExporter.ToAssembly(screen, "x", "x", "x", "x", "x");
            _pictures[Name(include)] = new KsbPicture(include, false, CharsetOf(screen.CharsetPath(path)), KsbCode.SizeOf(assembly),
                screen.Width == PetsciiScreen.DefaultWidth && screen.Height == PetsciiScreen.DefaultHeight ? null
                    : $"is {screen.Width} x {screen.Height}. SHOW needs a full screen of {PetsciiScreen.DefaultWidth} x {PetsciiScreen.DefaultHeight}");
        });
        Each(project, C64Bitmap.Extension, path =>
        {
            var bitmap = C64Bitmap.Load(path);
            if (!bitmap.IsFli && C64Bitmap.TryParseBitmapAddress(bitmap.Address, out var place) && place >= KsbConverter.EndOfMemory)
            {
                ReadHighBitmap(path, bitmap, place);
                return;
            }

            var reserved = BitmapExporter.ReservedRanges(bitmap).ToList();
            var include = Include(path, C64Bitmap.Extension, bitmap.Bitmap.Length + bitmap.Screen.Length + bitmap.ColorRam.Length, reserved: reserved);
            _pictures[Name(include)] = new KsbPicture(include, true, null, 0, bitmap.IsFli ? "is an FLI or AFLI picture, which SHOW can't show yet" : null)
            {
                Bitmap = bitmap.IsFli ? null : bitmap,
                Address = reserved.Count > 0 ? reserved[0].Start : 0,
            };
        });

        void ReadHighBitmap(string path, C64Bitmap bitmap, int address)
        {
            var file = AssetPipeline.IncludeName(project, path, C64Bitmap.Extension);
            var stem = file[..^".asm".Length];
            var label = labels.For(path)!;
            var pixels = new KsbInclude(label, file, 0, [(address, address + C64Bitmap.BitmapSize - 1)])
            {
                Size = C64Bitmap.BitmapSize,
                Source = $"{label}_bitmap: .import binary \"{stem}.bin\"",
            };
            var colors = new KsbInclude(label, file + " colors", 0, [])
            {
                Size = 2 * C64Bitmap.Cells,
                Source = $"{label}_screen: .import binary \"{stem}.screen.bin\"\n{label}_colors: .import binary \"{stem}.colors.bin\"",
            };
            _includes.AddRange([colors, pixels]);
            _pictures[Name(pixels)] = new KsbPicture(pixels, true, null, 0, null) { Colors = colors, Bitmap = bitmap, Address = address };
        }
    }

    /// <summary>The box around the pixels of a sprite. One without any has a box of no size, which nothing touches.</summary>
    private static (int Left, int Top, int Width, int Height) BoxOf(Sprite sprite)
    {
        var rows = Enumerable.Range(0, Sprite.Height).Select(r => (sprite.Data[r * 3] << 16) | (sprite.Data[(r * 3) + 1] << 8) | sprite.Data[(r * 3) + 2]).ToList();
        var all = rows.Aggregate(0, (a, b) => a | b);
        if (all == 0)
        {
            return default;
        }

        var left = System.Numerics.BitOperations.LeadingZeroCount((uint)all) - 8;
        var right = 24 - System.Numerics.BitOperations.TrailingZeroCount(all);
        if (sprite.Multicolor)
        {
            // Pixels are two wide.
            left &= ~1;
            right = (right + 1) & ~1;
        }

        var top = rows.FindIndex(r => r != 0);
        return (left, top, right - left, rows.FindLastIndex(r => r != 0) - top + 1);
    }

    /// <summary>The color that everything in a map has, or null.</summary>
    private static int? OnlyColor(TileMap map, string? charsetPath, IEnumerable<byte> tiles)
    {
        var set = map.ColorMode == TileColorMode.Charset && File.Exists(charsetPath) ? CharSet.Load(charsetPath) : null;
        var colors = tiles.SelectMany(t => Enumerable.Range(0, map.TileSize).Select(k => map.CellColor(t, k, set))).Distinct().Take(2).ToList();
        return colors.Count == 1 ? colors[0] : null;
    }

    private void ReadSound(KickProject project)
    {
        var songs = AssetPipeline.SongNames(project);
        var paths = AssetPipeline.FindAssets(project, Song.Extension).ToList();
        var hasSound = paths.Count > 0;
        Song? onlySong = null;
        if (paths.Count == 1)
        {
            OnlySong = AssetNames.Identifier(Path.GetFileName(paths[0])[..^Song.Extension.Length]).ToUpperInvariant();
            Each(project, Song.Extension, path =>
            {
                onlySong = Song.Load(path);
                foreach (var name in AssetNames.UniqueIdentifiers(SoundTables.Compile(onlySong, []).SubtuneNames))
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
            var include = new KsbInclude("song_" + song.Id, Path.ChangeExtension(AssetPipeline.IncludeName(project, path, Song.Extension), null) + ".asm", 0, [])
            {
                Size = song.Bytes.Length,
                IsSong = true,
                Address = song.Address,
            };
            _includes.Add(include);
            _songs[song.Id.ToUpperInvariant()] = include;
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
            Sound = new KsbInclude("sound", SoundExporter.FileName, 0, [])
            {
                Size = KsbCode.SizeOf(songs.Count > 1 ? SoundExporter.ToSharedAssembly([.. songs.Values], banks, "x") : SoundExporter.ToAssembly(SoundTables.Compile(onlySong, banks), "x")),
                Address = AssetNames.TryParseAddress(onlySong?.Address, out var fixedAddress) ? fixedAddress : null,
            };
            _includes.Add(Sound);
        }
    }

    /// <summary>The sound player with the effects, if the project has sound.</summary>
    public KsbInclude? Sound { get; private set; }

    /// <summary>The bytes that are written out in an include. The rest comes from its binary files.</summary>
    private static int DataOf(string assembly) => KsbCode.SizeOf(string.Join('\n', assembly.Split('\n').Where(l => l.Contains(".byte", StringComparison.Ordinal) || l.Contains(".word", StringComparison.Ordinal))));

    /// <summary>What a name in PART stands for. An asset can share its name with one of another kind, and then it is both.</summary>
    /// <param name="name">A name, or the beginning of names with an asterisk behind it.</param>
    public IReadOnlyList<KsbInclude> Named(string name) =>
    [
        .. PartNames().Where(p => name.EndsWith('*') ? p.Name.StartsWith(name[..^1], StringComparison.Ordinal) : p.Name == name).Select(p => p.Include),
    ];

    /// <summary>Everything that can be in a part.</summary>
    public IEnumerable<(string Name, KsbInclude Include)> PartNames() =>
    [
        .. _sheets.Select(s => (s.Key, s.Value.Include)),
        .. _charsets.Select(c => (c.Key, c.Value)),
        .. _maps.Select(m => (m.Key, m.Value.Include)),
        .. _pictures.SelectMany(p => p.Value.Includes.Select(i => (p.Key, i))),
        .. _songs.Select(s => (s.Key, s.Value)),
    ];

    private static string Name(KsbInclude include) => include.Label.ToUpperInvariant();

    /// <summary>Every name that can follow a command, with what it is, for the editor. Some only have a meaning in PART.</summary>
    public IEnumerable<(string Name, string Description, bool IsPartOnly)> Names() =>
    [
        .. _sheets.SelectMany(s => s.Value.Sprites.Select(p => ($"{s.Key}.{p.Name.ToUpperInvariant()}", "Sprite", false))),
        .. _sheets.SelectMany(s => s.Value.Objects.Select(o => ($"{s.Key}.{o.Name.ToUpperInvariant()}", $"Object of {o.Parts.Count} sprites", false))),
        .. _sheets.SelectMany(s => s.Value.Animations.Select(a => ($"{s.Key}.{a.Name.ToUpperInvariant()}", $"Animation with {a.Frames.Count} frames: {s.Key}.{a.Name.ToUpperInvariant()}(F)", false))),
        .. _pictures.Select(p => (p.Key, p.Value.IsBitmap ? "Bitmap, for SHOW and PATCH" : "PETSCII screen, for SHOW", false)),
        .. _maps.Select(m => (m.Key, $"Map of {m.Value.Columns} x {m.Value.FullRows} characters, for DRAW", false)),
        .. _tunes.Keys.Select(t => (t, "Tune, for MUSIC", false)),
        .. _effects.Keys.Select(e => (e, "Sound effect, for SOUND", false)),
        .. _sheets.Keys.Select(s => (s, "Sprite sheet, for PART and STREAM", true)),
        .. _charsets.Keys.Select(c => (c, "Charset, for CHARSET", false)),
        .. _songs.Keys.Select(s => (s, "Song, for PART", true)),
    ];
}
