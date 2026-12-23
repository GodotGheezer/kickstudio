namespace KickStudio.Core.Projects;

/// <summary>A row in the project file list: a folder heading, or a file under one.</summary>
/// <param name="Text">What the row shows: the folder's path, or the file's name.</param>
/// <param name="RelativePath">The file's path in the project; null for a folder heading.</param>
public sealed record ProjectFileRow(string Text, string? RelativePath)
{
    /// <summary>True for a file, false for a folder heading.</summary>
    public bool IsFile => RelativePath is not null;

    /// <summary>True for a folder heading.</summary>
    public bool IsFolder => RelativePath is null;

    /// <summary>True for a file that is under a folder heading, not directly in the project folder.</summary>
    public bool IsInFolder => RelativePath is not null && Path.GetDirectoryName(RelativePath) is { Length: > 0 };

    /// <summary>The row for a file.</summary>
    public static ProjectFileRow ForFile(string relativePath) => new(Path.GetFileName(relativePath), relativePath);

    public override string ToString() => Text;
}

/// <summary>Arranges a project's files for the file list.</summary>
public static class ProjectFileList
{
    /// <summary>
    /// Groups files under a heading for each folder, folders and files both from A to Z. Files directly in
    /// the project folder come first, without a heading. A subfolder gets its own heading after its parent.
    /// </summary>
    public static IReadOnlyList<ProjectFileRow> Rows(IEnumerable<string> relativePaths)
    {
        var rows = new List<ProjectFileRow>();
        var folders = relativePaths
            .GroupBy(f => (Path.GetDirectoryName(f) ?? "").Replace(Path.DirectorySeparatorChar, '/'))
            // '/' sorts as the lowest character, so "gfx/title" follows "gfx" and not "gfx-old".
            .OrderBy(g => g.Key.Replace('/', '\0'), StringComparer.OrdinalIgnoreCase);
        foreach (var folder in folders)
        {
            if (folder.Key.Length > 0)
            {
                rows.Add(new ProjectFileRow(folder.Key, null));
            }

            rows.AddRange(folder.Select(ProjectFileRow.ForFile).OrderBy(r => r.Text, StringComparer.OrdinalIgnoreCase));
        }

        return rows;
    }
}
