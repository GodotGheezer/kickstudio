using KickStudio.Core.Build;
using KickStudio.Core.Language;
using KickStudio.Core.Projects;

namespace KickStudio.Core.Assets;

/// <summary>
/// The label each sprite sheet, charset, map, screen and bitmap gets in code. That is the file's name (hero for
/// hero.sprites.json), unless two files would then define the same name. Those files get their type added
/// (medusa_sprites and medusa_charset), or their folder if they are of the same type (enemies_bat).
/// </summary>
public sealed class AssetLabels
{
    /// <summary>Asset kinds whose labels come from the file name (sound effects take theirs from names inside the file, and <see cref="AssetPipeline.SongNames"/> has the songs').</summary>
    internal static readonly string[] Extensions =
        [SpriteSheet.Extension, CharSet.Extension, TileMap.Extension, PetsciiScreen.Extension, C64Bitmap.Extension];

    private readonly Dictionary<string, string> _labels = new(StringComparer.OrdinalIgnoreCase);

    private AssetLabels()
    {
    }

    /// <summary>What a build should say about the clashes: a note where labels got a longer name, an error where none helps.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; private set; } = [];

    /// <summary>The label of every asset file, by full path.</summary>
    public IReadOnlyDictionary<string, string> All => _labels;

    /// <summary>The label an asset's file name gives when nothing clashes, or null for files that make no labels.</summary>
    public static string? DefaultFor(string path) =>
        ExtensionOf(path) is { } extension ? AssetNames.Identifier(Path.GetFileName(path)[..^extension.Length]) : null;

    /// <summary>The label of an asset file, or null for files that make no labels.</summary>
    public string? For(string path) => _labels.TryGetValue(Path.GetFullPath(path), out var label) ? label : DefaultFor(path);

    /// <summary>
    /// Works out the labels of a project's assets. With <paramref name="renamedFrom"/>, as they would be if that file were
    /// called <paramref name="renamedTo"/> (it is still listed under its present path), or without that file if the new name is null.
    /// </summary>
    public static AssetLabels Resolve(KickProject project, string? renamedFrom = null, string? renamedTo = null)
    {
        renamedFrom = renamedFrom is null ? null : Path.GetFullPath(renamedFrom);
        var assets = new List<Asset>();
        foreach (var extension in Extensions)
        {
            foreach (var found in AssetPipeline.FindAssets(project, extension))
            {
                var path = Path.GetFullPath(found);
                var renamed = string.Equals(path, renamedFrom, StringComparison.OrdinalIgnoreCase);
                if (renamed && renamedTo is null)
                {
                    continue;
                }

                var named = renamed ? renamedTo! : path;
                assets.Add(new Asset(path, DefaultFor(named)!, AssetNames.Identifier(AssetPipeline.GeneratedStem(project, named, extension)),
                    extension[1..extension.IndexOf('.', 1)]));
            }
        }

        // Longer names can clash in turn, so repeat until nothing changes. Each round uses up at least one of the two additions.
        var notes = new Dictionary<Asset, (Asset Other, string Name)>();
        List<(Asset A, Asset B, string Name)> clashes;
        bool changed;
        do
        {
            changed = false;
            clashes = FindClashes(assets);
            var toExtend = new Dictionary<Asset, bool>();
            foreach (var (a, b, name) in clashes)
            {
                toExtend.TryAdd(a, a.Kind != b.Kind);
                toExtend.TryAdd(b, a.Kind != b.Kind);
                notes.TryAdd(a, (b, name));
                notes.TryAdd(b, (a, name));
            }

            foreach (var (asset, typeFirst) in toExtend)
            {
                changed |= asset.Extend(typeFirst);
            }
        }
        while (changed);

        var result = new AssetLabels();
        foreach (var asset in assets)
        {
            result._labels[asset.Path] = asset.Label;
        }

        string Relative(Asset asset) => Path.GetRelativePath(project.RootDirectory, asset.Path).Replace('\\', '/');
        var diagnostics = new List<Diagnostic>();
        foreach (var (a, b, name) in clashes)
        {
            diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error,
                $"{Relative(a)} and {Relative(b)} both define {name}. Rename one of the files.", b.Path, 1, 1, 1, 1));
        }

        foreach (var asset in assets.Where(a => a.Label != a.Name && !clashes.Any(c => c.A == a || c.B == a)))
        {
            var (other, name) = notes[asset];
            diagnostics.Add(new Diagnostic(DiagnosticSeverity.Info,
                $"{Relative(asset)} and {Relative(other)} would both define {name}, so the labels of {Relative(asset)} start with {asset.Label} and {asset.Label.ToUpperInvariant()} instead of {asset.Name} and {asset.Name.ToUpperInvariant()}.",
                asset.Path, 1, 1, 1, 1));
        }

        result.Diagnostics = diagnostics;
        return result;
    }

    private static string? ExtensionOf(string path) =>
        Extensions.FirstOrDefault(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    private static List<(Asset A, Asset B, string Name)> FindClashes(List<Asset> assets)
    {
        var clashes = new List<(Asset, Asset, string)>();
        for (var i = 0; i < assets.Count; i++)
        {
            for (var j = i + 1; j < assets.Count; j++)
            {
                var (a, b) = (assets[i], assets[j]);

                // Every name starts with the label, so most pairs need no look inside the files.
                if ((a.Label == b.Label || a.Label.StartsWith(b.Label + "_", StringComparison.Ordinal) || b.Label.StartsWith(a.Label + "_", StringComparison.Ordinal))
                    && a.Symbols.FirstOrDefault(b.Symbols.Contains) is { } name)
                {
                    clashes.Add((a, b, name));
                }
            }
        }

        return clashes;
    }

    /// <summary>The include of one asset with a given label; only the names in it count here.</summary>
    private static string Assembly(string path, string label)
    {
        switch (ExtensionOf(path))
        {
            case SpriteSheet.Extension:
                return SpriteExporter.ToAssembly(SpriteSheet.Load(path), label, "x", "x");
            case CharSet.Extension:
                return CharSetExporter.ToAssembly(CharSet.Load(path), label, "x", "x", "x");
            case TileMap.Extension:
                return TileMapExporter.ToAssembly(TileMap.Load(path), label, new TileMapExporter.Files("x", "x", "x", "x"), "x");
            case PetsciiScreen.Extension:
                return PetsciiScreenExporter.ToAssembly(PetsciiScreen.Load(path), label, "x", "x", "x");
            default:
                return BitmapExporter.ToAssembly(C64Bitmap.Load(path), label, new BitmapExporter.Files("x", "x", "x"), "x");
        }
    }

    private sealed class Asset(string path, string name, string nameWithFolder, string kind)
    {
        private bool _withKind;
        private bool _withFolder;
        private HashSet<string>? _symbols;

        public string Path => path;

        public string Name => name;

        public string Kind => kind;

        public string Label => (_withFolder ? nameWithFolder : name) + (_withKind ? "_" + kind : string.Empty);

        /// <summary>The names the asset defines with its present label. Macros have a namespace of their own in Kick Assembler.</summary>
        public HashSet<string> Symbols
        {
            get
            {
                if (_symbols is null)
                {
                    try
                    {
                        _symbols = AssetSymbols.Parse(string.Empty, Assembly(path, Label))
                            .Select(s => s.Kind == AssetSymbolKind.Macro ? s.Name + "()" : s.Name)
                            .ToHashSet(StringComparer.Ordinal);
                    }
                    catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidDataException or UnauthorizedAccessException)
                    {
                        // The export reports files it can't read.
                        _symbols = [];
                    }
                }

                return _symbols;
            }
        }

        /// <summary>Adds the type or the folder to the label, whichever is asked for if it is still free. False if both are used.</summary>
        public bool Extend(bool typeFirst)
        {
            if (_withKind && _withFolder)
            {
                return false;
            }

            if ((typeFirst && !_withKind) || _withFolder)
            {
                _withKind = true;
            }
            else
            {
                _withFolder = true;
            }

            _symbols = null;
            return true;
        }
    }
}
