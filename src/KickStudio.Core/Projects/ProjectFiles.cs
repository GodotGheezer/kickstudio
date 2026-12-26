using System.Text.RegularExpressions;
using KickStudio.Core.Assets;
using KickStudio.Core.Sound;

namespace KickStudio.Core.Projects;

/// <summary>A file that refers to another one, and how many times.</summary>
public sealed record FileReference(string Path, int Count);

/// <summary>An asset whose label a rename changes, and the source files that use the old label.</summary>
public sealed record LabelChange(string AssetPath, string OldLabel, string NewLabel, IReadOnlyList<FileReference> Uses)
{
    /// <summary>
    /// For a song, the names that change, old to new (SUBTUNE_BOSS_MAIN), because they don't start with the label. Only
    /// these change in code. Null for other assets, where everything that starts with the label changes.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Names { get; init; }
}

/// <summary>Everything in a project that points at one file, so a rename can follow it and a delete can warn about it.</summary>
public sealed class FileReferences
{
    /// <summary>Tile maps and PETSCII screens whose charset is this file.</summary>
    public List<string> CharsetUsers { get; } = [];

    /// <summary>Source files with #import, #include or .import lines that name this file.</summary>
    public List<FileReference> Imports { get; } = [];

    /// <summary>For a song, its entries in the project's list of extra disk files (build/gen/boss.prg).</summary>
    public List<string> DiskFiles { get; } = [];

    /// <summary>The file's label in code (hero for hero.sprites.json, see <see cref="AssetLabels"/>), or null for files that make no labels.</summary>
    public string? Label { get; init; }

    /// <summary>Source files that use the file's labels (hero, hero_walk, HERO_POINTER).</summary>
    public List<FileReference> LabelUses { get; } = [];

    /// <summary>The project's entry source file (kickstudio.json names it).</summary>
    public bool IsEntry { get; init; }

    public bool Any => CharsetUsers.Count > 0 || DiskFiles.Count > 0 || Imports.Count > 0 || LabelUses.Count > 0 || IsEntry;
}

/// <summary>Renames and finds references to source and asset files in a project.</summary>
public static partial class ProjectFiles
{
    public static readonly string[] SourceExtensions = [".asm", ".s", ".inc", ".a"];

    /// <summary>Everything the code editor opens: Kick Assembler source and the other languages' files.</summary>
    public static bool IsCode(string path) => IsSource(path) || Languages.ProjectLanguage.ForFile(path) != Languages.ProjectLanguage.KickAssembler;

    public static readonly string[] AssetExtensions =
        [.. AssetLabels.Extensions, SoundBank.Extension, Song.Extension];

    /// <summary>The asset extension a path ends with (".sprites.json"), or null for anything else.</summary>
    public static string? AssetExtension(string path) =>
        AssetExtensions.FirstOrDefault(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    public static bool IsSource(string path) =>
        SourceExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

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

    /// <summary>The files that can import or include others: the source files, and programs in KickStudio BASIC.</summary>
    private static IEnumerable<string> ImportingFiles(KickProject project) => ProjectFilesWhere(project, f => IsSource(f) || IsKsb(f));

    /// <summary>The project's files in KickStudio BASIC, outside the build folder.</summary>
    public static IEnumerable<string> KsbFiles(KickProject project) => ProjectFilesWhere(project, IsKsb);

    private static bool IsKsb(string path) => Languages.ProjectLanguage.ForFile(path) == Languages.ProjectLanguage.KickStudioBasic;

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
        var label = AssetLabels.Resolve(project).For(path);
        var references = new FileReferences { Label = label, IsEntry = SamePath(project.EntryPath, path) };

        if (path.EndsWith(CharSet.Extension, StringComparison.OrdinalIgnoreCase))
        {
            references.CharsetUsers.AddRange(CharsetUsers(project, path));
        }

        if (path.EndsWith(Song.Extension, StringComparison.OrdinalIgnoreCase))
        {
            references.DiskFiles.AddRange(project.Manifest.Target.DiskFiles.Where(f => IsSongProgram(project, f, path)));
        }

        foreach (var source in ImportingFiles(project))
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

            var imports = ImportMatches(project, source, text, path).Count + (SongIncludeRegex(project, path)?.Count(text) ?? 0);
            if (imports > 0)
            {
                references.Imports.Add(new FileReference(source, imports));
            }

            if (label is not null && IsSource(source))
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
    /// The labels that change when an asset file is renamed: its own, and those of other assets when the rename makes or
    /// ends a clash of names. With no new path, the labels of other assets that change when the file is deleted.
    /// </summary>
    public static IReadOnlyList<LabelChange> LabelChanges(KickProject project, string path, string? newPath)
    {
        path = Path.GetFullPath(path);
        var isSong = path.EndsWith(Song.Extension, StringComparison.OrdinalIgnoreCase);
        if (AssetLabels.DefaultFor(path) is null && !(isSong && newPath is not null))
        {
            return [];
        }

        var texts = new List<(string Path, string Text)>();
        foreach (var source in SourceFiles(project))
        {
            try
            {
                texts.Add((source, File.ReadAllText(source)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Left out, as in FindReferences.
            }
        }

        if (isSong)
        {
            return SongChanges(project, path, Path.GetFullPath(newPath!), texts);
        }

        var before = AssetLabels.Resolve(project);
        var after = AssetLabels.Resolve(project, path, newPath is null ? null : Path.GetFullPath(newPath));

        // The renamed file first: if two assets share a label without a clash, code follows the one being renamed.
        return before.All
            .Where(asset => after.All.TryGetValue(asset.Key, out var label) && label != asset.Value)
            .OrderByDescending(asset => SamePath(asset.Key, path))
            .Select(asset => new LabelChange(asset.Key, asset.Value, after.All[asset.Key], texts
                .Select(t => new FileReference(t.Path, LabelRegex(asset.Value).Count(t.Text)))
                .Where(use => use.Count > 0)
                .ToList()))
            .ToList();
    }

    /// <summary>
    /// The names that change when a song is renamed: its own, and those of another song when two have the same name
    /// (boss_2). None when it is the project's only song, whose names don't come from the file.
    /// </summary>
    private static List<LabelChange> SongChanges(KickProject project, string path, string newPath, List<(string Path, string Text)> texts)
    {
        IReadOnlyDictionary<string, SongData> before, after;
        try
        {
            before = AssetPipeline.SongNames(project);
            after = AssetPipeline.SongNames(project, path, newPath);
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidDataException or UnauthorizedAccessException)
        {
            // The build reports songs it can't read, and has no names for any of them until then.
            return [];
        }

        var changes = new List<LabelChange>();
        foreach (var (song, old) in before.OrderByDescending(s => SamePath(s.Key, path)))
        {
            var names = old.Symbols.Zip(after[song].Symbols).Where(n => n.First != n.Second).ToDictionary(n => n.First, n => n.Second, StringComparer.Ordinal);
            if (names.Count > 0)
            {
                var regex = CodeRegex([.. names.Keys], []);
                changes.Add(new LabelChange(song, old.Id, after[song].Id,
                    texts.Select(t => new FileReference(t.Path, regex.Count(t.Text))).Where(use => use.Count > 0).ToList()) { Names = names });
            }
        }

        return changes;
    }

    /// <summary>Whether a file in the disk list is the .prg a build writes for a song.</summary>
    private static bool IsSongProgram(KickProject project, string diskFile, string songPath) =>
        !string.IsNullOrWhiteSpace(diskFile)
        && SamePath(project.Resolve(diskFile.Trim()), Path.Combine(project.GeneratedDirectory, AssetPipeline.GeneratedStem(project, songPath, Song.Extension) + ".prg"));

    /// <summary>Matches the file name in lines that import a song's generated include (boss.song.asm), or null for other files.</summary>
    private static Regex? SongIncludeRegex(KickProject project, string path) =>
        path.EndsWith(Song.Extension, StringComparison.OrdinalIgnoreCase)
            ? new Regex($@"(?<=#import(?:if\b[^""\r\n]*)?\s*""(?:[^""\r\n]*[/\\])?){Regex.Escape(AssetPipeline.GeneratedStem(project, path, Song.Extension))}\.song\.asm(?="")",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            : null;

    /// <summary>
    /// Renames a file in its folder. With <paramref name="updateReferences"/>, also points maps and screens at a
    /// renamed charset, fixes import lines, renames the labels that change in code (hero_walk becomes player_walk), and
    /// follows a song's generated files in import lines and the disk list.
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
        var newLabels = new Dictionary<string, string>(StringComparer.Ordinal);
        var newNames = new Dictionary<string, string>(StringComparer.Ordinal);
        var songInclude = updateReferences ? SongIncludeRegex(project, path) : null;
        var newStem = songInclude is null ? string.Empty : AssetPipeline.GeneratedStem(project, newPath, Song.Extension);
        if (updateReferences)
        {
            foreach (var change in LabelChanges(project, path, newPath))
            {
                if (change.Names is { } names)
                {
                    foreach (var (oldName, newName) in names)
                    {
                        newNames.TryAdd(oldName, newName);
                    }

                    continue;
                }

                newLabels.TryAdd(change.OldLabel, change.NewLabel);
                newLabels.TryAdd(change.OldLabel.ToUpperInvariant(), change.NewLabel.ToUpperInvariant());
            }
        }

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
        if (isEntry || references.DiskFiles.Count > 0)
        {
            if (isEntry)
            {
                // Always: a build can't start from a file that is gone.
                project.Manifest.Entry = Path.GetRelativePath(project.RootDirectory, newPath).Replace('\\', '/');
            }

            var disk = project.Manifest.Target.DiskFiles;
            for (var i = 0; i < disk.Count; i++)
            {
                if (references.DiskFiles.Contains(disk[i]))
                {
                    disk[i] = disk[i][..(disk[i].LastIndexOfAny(['/', '\\']) + 1)] + newStem + ".prg";
                }
            }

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

        var labelRegex = newLabels.Count + newNames.Count > 0 ? CodeRegex([.. newNames.Keys], [.. newLabels.Keys]) : null;
        var newFileName = Path.GetFileName(newPath);
        foreach (var source in ImportingFiles(project))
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

            if (songInclude is not null)
            {
                updated = songInclude.Replace(updated, _ => newStem + ".song.asm");
            }

            if (labelRegex is not null && IsSource(source))
            {
                // All at once, so that a new label is not taken for another asset's old one.
                updated = labelRegex.Replace(updated, m => (m.Groups["name"].Success ? newNames : newLabels)[m.Value]);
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
        foreach (Match match in (IsKsb(source) ? KsbImportRegex() : ImportRegex()).Matches(text))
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

    /// <summary>INCLUDE "x" in KickStudio BASIC, and what its ASM blocks import.</summary>
    [GeneratedRegex(@"(?:^[ \t]*\d*[ \t]*INCLUDE|#import(?:if\b[^""\r\n]*)?|\.import\s+\w+)\s*""(?<path>[^""\r\n]+)""", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex KsbImportRegex();

    /// <summary>
    /// A file's labels in code: the label itself (hero), labels that start with it (hero_walk) and the upper case
    /// constants (HERO_POINTER). Not part of a longer name (superhero, my_hero).
    /// </summary>
    internal static Regex LabelRegex(string label) => CodeRegex([], [label, label.ToUpperInvariant()]);

    /// <summary>
    /// Matches any of the whole names, as the group "name", or a name that is or starts with one of the labels, the
    /// longest label first (medusa_sprites before medusa).
    /// </summary>
    private static Regex CodeRegex(IReadOnlyList<string> names, IReadOnlyList<string> labels)
    {
        static string Any(IReadOnlyList<string> items) => string.Join('|', items.OrderByDescending(l => l.Length).Select(Regex.Escape));
        var parts = new List<string>();
        if (names.Count > 0)
        {
            parts.Add($@"(?<name>{Any(names)})\b");
        }

        if (labels.Count > 0)
        {
            parts.Add($@"(?:{Any(labels)})(?=_|\b)");
        }

        return new Regex($@"(?<!\w)(?:{string.Join('|', parts)})", RegexOptions.CultureInvariant);
    }
}
