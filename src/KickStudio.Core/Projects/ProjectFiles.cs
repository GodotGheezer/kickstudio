using System.Text.RegularExpressions;
using KickStudio.Core.Assets;
using KickStudio.Core.Sound;

namespace KickStudio.Core.Projects;

/// <summary>A file that refers to another one, and how many times.</summary>
public sealed record FileReference(string Path, int Count);

/// <summary>Everything in a project that points at one file, so a rename can follow it and a delete can warn about it.</summary>
public sealed class FileReferences
{
    /// <summary>Tile maps and PETSCII screens whose charset is this file.</summary>
    public List<string> CharsetUsers { get; } = [];

    /// <summary>Source files with #import, #include or .import lines that name this file.</summary>
    public List<FileReference> Imports { get; } = [];

    /// <summary>The label the file's name gives (hero for hero.sprites.json), or null for files that make no labels.</summary>
    public string? Label { get; init; }

    /// <summary>Source files that use the file's labels (hero, hero_walk, HERO_POINTER).</summary>
    public List<FileReference> LabelUses { get; } = [];

    /// <summary>The project's entry source file (kickstudio.json names it).</summary>
    public bool IsEntry { get; init; }

    public bool Any => CharsetUsers.Count > 0 || Imports.Count > 0 || LabelUses.Count > 0 || IsEntry;
}

/// <summary>Renames and finds references to source and asset files in a project.</summary>
public static partial class ProjectFiles
{
    public static readonly string[] SourceExtensions = [".asm", ".s", ".inc", ".a"];

    /// <summary>Asset kinds whose labels come from the file name (sound and songs take theirs from names inside the file).</summary>
    private static readonly string[] LabelledAssetExtensions =
        [SpriteSheet.Extension, CharSet.Extension, TileMap.Extension, PetsciiScreen.Extension, C64Bitmap.Extension];

    public static readonly string[] AssetExtensions =
        [.. LabelledAssetExtensions, SoundBank.Extension, Song.Extension];

    /// <summary>The asset extension a path ends with (".sprites.json"), or null for anything else.</summary>
    public static string? AssetExtension(string path) =>
        AssetExtensions.FirstOrDefault(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    public static bool IsSource(string path) =>
        SourceExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>The label a file's name gives in code, such as hero for assets/hero.sprites.json.</summary>
    public static string? LabelFor(string path)
    {
        var extension = LabelledAssetExtensions.FirstOrDefault(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));
        return extension is null ? null : AssetNames.Identifier(Path.GetFileName(path)[..^extension.Length]);
    }

    /// <summary>
    /// The full path a typed name gives, in the same folder as the file. Asset files keep their kind: "player",
    /// "player.json" and "player.sprites.json" all become player.sprites.json. A source file keeps its extension if
    /// the name has none. Returns null for an empty name or one with a folder or characters a file name can't hold.
    /// </summary>
    public static string? RenameTarget(string path, string newName)
    {
        newName = newName.Trim();
        if (newName.Length == 0 || newName is "." or ".." || newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || newName.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) >= 0)
        {
            return null;
        }

        var folder = Path.GetDirectoryName(path) ?? string.Empty;
        if (AssetExtension(path) is { } extension)
        {
            var kind = extension[..^".json".Length];
            foreach (var suffix in new[] { extension, ".json", kind })
            {
                while (newName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                {
                    newName = newName[..^suffix.Length];
                }
            }

            return newName.Trim().Length == 0 ? null : Path.Combine(folder, newName + extension);
        }

        if (Path.GetExtension(newName).Length == 0)
        {
            newName += Path.GetExtension(path);
        }

        return Path.Combine(folder, newName);
    }

    /// <summary>The project's source files, outside the build folder.</summary>
    public static IEnumerable<string> SourceFiles(KickProject project) => ProjectFilesWhere(project, IsSource);

    private static IEnumerable<string> ProjectFilesWhere(KickProject project, Func<string, bool> predicate)
    {
        var output = project.OutputDirectory + Path.DirectorySeparatorChar;
        return Directory.EnumerateFiles(project.RootDirectory, "*", SearchOption.AllDirectories)
            .Where(f => !f.StartsWith(output, StringComparison.OrdinalIgnoreCase) && predicate(f))
            .Order(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Finds what in the project points at a file.</summary>
    public static FileReferences FindReferences(KickProject project, string path)
    {
        path = Path.GetFullPath(path);
        var label = LabelFor(path);
        var references = new FileReferences { Label = label, IsEntry = SamePath(project.EntryPath, path) };

        if (path.EndsWith(CharSet.Extension, StringComparison.OrdinalIgnoreCase))
        {
            references.CharsetUsers.AddRange(CharsetUsers(project, path));
        }

        foreach (var source in SourceFiles(project))
        {
            string text;
            try
            {
                text = File.ReadAllText(source);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            var imports = ImportMatches(project, source, text, path).Count;
            if (imports > 0)
            {
                references.Imports.Add(new FileReference(source, imports));
            }

            if (label is not null)
            {
                var uses = LabelRegex(label).Count(text);
                if (uses > 0)
                {
                    references.LabelUses.Add(new FileReference(source, uses));
                }
            }
        }

        return references;
    }

    /// <summary>
    /// Renames a file in its folder. With <paramref name="updateReferences"/>, also points maps and screens at a
    /// renamed charset, fixes import lines, renames the file's labels in code (hero_walk becomes player_walk).
    /// The project's entry always follows. Returns every other file it changed.
    /// </summary>
    public static IReadOnlyList<string> Rename(KickProject project, string path, string newPath, bool updateReferences)
    {
        path = Path.GetFullPath(path);
        newPath = Path.GetFullPath(newPath);
        if (!string.Equals(Path.GetDirectoryName(path), Path.GetDirectoryName(newPath), StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException("A rename keeps the file in its folder.");
        }

        if (string.Equals(path, newPath, StringComparison.Ordinal))
        {
            return [];
        }

        var caseOnly = string.Equals(path, newPath, StringComparison.OrdinalIgnoreCase);
        if (!caseOnly && (File.Exists(newPath) || Directory.Exists(newPath)))
        {
            throw new IOException($"{Path.GetFileName(newPath)} already exists.");
        }

        var isEntry = SamePath(project.EntryPath, path);
        var references = updateReferences ? FindReferences(project, path) : new FileReferences();
        var charsetUsers = references.CharsetUsers;

        if (caseOnly)
        {
            // Windows and macOS see "Hero" and "hero" as one file, so go through a temporary name.
            var temp = path + ".renaming";
            File.Move(path, temp);
            File.Move(temp, newPath);
        }
        else
        {
            File.Move(path, newPath);
        }

        var changed = new List<string>();
        if (isEntry)
        {
            // Always: a build can't start from a file that is gone.
            project.Manifest.Entry = Path.GetRelativePath(project.RootDirectory, newPath).Replace('\\', '/');
            project.Save();
            changed.Add(project.ManifestPath);
        }

        if (!updateReferences)
        {
            return changed;
        }

        foreach (var user in charsetUsers)
        {
            if (RetargetCharset(user, path, newPath))
            {
                changed.Add(user);
            }
        }

        var oldLabel = LabelFor(path);
        var newLabel = LabelFor(newPath);
        var renameLabels = oldLabel is not null && newLabel is not null && oldLabel != newLabel;
        var newFileName = Path.GetFileName(newPath);
        foreach (var source in SourceFiles(project))
        {
            var text = File.ReadAllText(source);
            var updated = text;

            var matches = ImportMatches(project, source, updated, path);
            for (var i = matches.Count - 1; i >= 0; i--)
            {
                var group = matches[i].Groups["path"];
                var written = group.Value;
                var slash = written.LastIndexOfAny(['/', '\\']);
                updated = updated[..group.Index] + written[..(slash + 1)] + newFileName + updated[(group.Index + group.Length)..];
            }

            if (renameLabels)
            {
                updated = LabelRegex(oldLabel!).Replace(updated, m =>
                    m.Value == oldLabel!.ToUpperInvariant() && oldLabel != oldLabel.ToUpperInvariant()
                        ? newLabel!.ToUpperInvariant()
                        : newLabel!);
            }

            if (!string.Equals(updated, text, StringComparison.Ordinal))
            {
                File.WriteAllText(source, updated);
                changed.Add(source);
            }
        }

        return changed;
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>Maps and screens in the project whose charset is the given file.</summary>
    private static IEnumerable<string> CharsetUsers(KickProject project, string charsetPath)
    {
        foreach (var file in ProjectFilesWhere(project, f =>
                     f.EndsWith(TileMap.Extension, StringComparison.OrdinalIgnoreCase)
                     || f.EndsWith(PetsciiScreen.Extension, StringComparison.OrdinalIgnoreCase)))
        {
            string? used;
            try
            {
                used = file.EndsWith(TileMap.Extension, StringComparison.OrdinalIgnoreCase)
                    ? TileMap.Load(file).CharsetPath(file)
                    : PetsciiScreen.Load(file).CharsetPath(file);
            }
            catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidDataException or UnauthorizedAccessException)
            {
                continue;
            }

            if (used is not null && SamePath(used, charsetPath))
            {
                yield return file;
            }
        }
    }

    private static bool RetargetCharset(string file, string oldCharset, string newCharset)
    {
        var relative = Path.GetRelativePath(Path.GetDirectoryName(file) ?? string.Empty, newCharset).Replace('\\', '/');
        if (file.EndsWith(TileMap.Extension, StringComparison.OrdinalIgnoreCase))
        {
            var map = TileMap.Load(file);
            if (map.CharsetPath(file) is not { } used || !SamePath(used, oldCharset))
            {
                return false;
            }

            map.Charset = relative;
            map.Save(file);
            return true;
        }

        var screen = PetsciiScreen.Load(file);
        if (screen.CharsetPath(file) is not { } usedByScreen || !SamePath(usedByScreen, oldCharset))
        {
            return false;
        }

        screen.Charset = relative;
        screen.Save(file);
        return true;
    }

    /// <summary>
    /// Import lines in a source file that name the target. Kick Assembler looks next to the importing file first,
    /// then in the project folder and the library folders, so each of those counts.
    /// </summary>
    private static List<Match> ImportMatches(KickProject project, string source, string text, string target)
    {
        var folders = new List<string> { Path.GetDirectoryName(source) ?? project.RootDirectory, project.RootDirectory };
        folders.AddRange(project.Manifest.LibraryDirectories.Select(project.Resolve));
        var result = new List<Match>();
        foreach (Match match in ImportRegex().Matches(text))
        {
            var written = match.Groups["path"].Value;
            foreach (var folder in folders)
            {
                string candidate;
                try
                {
                    candidate = Path.GetFullPath(Path.Combine(folder, written));
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    break;
                }

                if (SamePath(candidate, target))
                {
                    result.Add(match);
                    break;
                }

                if (File.Exists(candidate))
                {
                    // Kick Assembler takes the first file it finds, so a nearer one with the same name wins.
                    break;
                }
            }
        }

        return result;
    }

    /// <summary>#import "x", #importif COND "x", #include "x", .import source "x" (and binary, c64, text).</summary>
    [GeneratedRegex(@"(?:#import(?:if\b[^""\r\n]*)?|#include|\.import\s+\w+)\s*""(?<path>[^""\r\n]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex ImportRegex();

    /// <summary>
    /// A file's labels in code: the label itself (hero), labels that start with it (hero_walk) and the upper case
    /// constants (HERO_POINTER). Not part of a longer name (superhero, my_hero).
    /// </summary>
    internal static Regex LabelRegex(string label)
    {
        var lower = Regex.Escape(label);
        var upper = Regex.Escape(label.ToUpperInvariant());
        return new Regex($@"(?<!\w)(?:{lower}|{upper})(?=_|\b)", RegexOptions.CultureInvariant);
    }
}
