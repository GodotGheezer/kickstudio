using System.ComponentModel;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using KickStudio.Core.Projects;

namespace KickStudio.App.Views;

/// <summary>Rename and Delete in the project file list (right-click, F2 and Delete).</summary>
public partial class MainWindow
{
    /// <summary>The file selected in the project list, as a full path.</summary>
    private string? SelectedProjectFile =>
        _project is not null && FileList.SelectedItem is ProjectFileRow { RelativePath: { } relative } ? _project.Resolve(relative) : null;

    private void SelectInFileList(string path) =>
        FileList.SelectedItem = ProjectFileRow.ForFile(Path.GetRelativePath(_project!.RootDirectory, path));

    /// <summary>Folder headings can't be selected, and don't open the menu, which acts on the selected file.</summary>
    private static void IgnoreFolderHeading(object? sender, RoutedEventArgs e)
    {
        if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is ProjectFileRow { IsFolder: true })
        {
            e.Handled = true;
        }
    }

    private void OnFileListMenuOpening(object? sender, CancelEventArgs e)
    {
        var any = SelectedProjectFile is not null;
        RenameFileMenu.IsEnabled = any;
        DeleteFileMenu.IsEnabled = any;
    }

    private void OnFileListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        if (e.Key == Key.F2)
        {
            e.Handled = true;
            OnRenameFile(sender, new RoutedEventArgs());
        }
        else if (e.Key == Key.Delete)
        {
            e.Handled = true;
            OnDeleteFile(sender, new RoutedEventArgs());
        }
    }

    private async void OnRenameFile(object? sender, RoutedEventArgs e)
    {
        if (_project is null || SelectedProjectFile is not { } path)
        {
            return;
        }

        var name = Path.GetFileName(path);
        var stem = ProjectFiles.AssetExtension(path) is { } extension ? name[..^extension.Length] : Path.GetFileNameWithoutExtension(name);
        var typed = await FileDialogs.AskNameAsync(this, "Rename",
            ProjectFiles.AssetExtension(path) is null
                ? $"New name for {name}:"
                : $"New name for {name} (the {ProjectFiles.AssetExtension(path)} ending is kept):",
            name, stem.Length);
        if (typed is null)
        {
            return;
        }

        if (ProjectFiles.RenameTarget(path, typed) is not { } newPath)
        {
            SetStatus($"\"{typed}\" can't be a file name. Use letters, digits, - and _.");
            return;
        }

        if (string.Equals(newPath, path, StringComparison.Ordinal))
        {
            return;
        }

        if (!string.Equals(newPath, path, StringComparison.OrdinalIgnoreCase) && File.Exists(newPath))
        {
            SetStatus($"{Path.GetFileName(newPath)} already exists.");
            return;
        }

        SaveAll();
        var references = ProjectFiles.FindReferences(_project, path);
        var details = DescribeForRename(references, ProjectFiles.LabelChanges(_project, path, newPath));
        var update = false;
        if (details.Length > 0)
        {
            var choice = await FileDialogs.ChooseAsync(this, "Rename",
                $"Rename {name} to {Path.GetFileName(newPath)} and update what uses it?",
                details, "Rename and Update", "Just Rename", "Cancel");
            if (choice < 0)
            {
                return;
            }

            update = choice == 0;
        }

        RenameFile(path, newPath, update);
    }

    /// <summary>Renames a project file, keeps it open under its new name and reloads the files the rename changed.</summary>
    internal void RenameFile(string path, string newPath, bool updateReferences)
    {
        if (_project is null)
        {
            return;
        }

        path = Path.GetFullPath(path);
        newPath = Path.GetFullPath(newPath);
        SaveAll();
        var wasShowing = string.Equals(_currentAsset?.FilePath ?? _current?.Path, path, StringComparison.OrdinalIgnoreCase);
        IReadOnlyList<string> changed;
        try
        {
            changed = ProjectFiles.Rename(_project, path, newPath, updateReferences);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
        {
            SetStatus($"Could not rename {Path.GetFileName(path)}: {ex.Message}");
            return;
        }

        // A source file keeps its text, undo history and breakpoints; it just answers to the new path.
        if (_documents.Remove(path, out var doc))
        {
            doc.Path = newPath;
            doc.Document.FileName = newPath;
            _documents[newPath] = doc;
        }

        // Asset editors read their file when made, so drop the old ones and open them again from disk.
        _assetEditors.Remove(path);
        foreach (var file in changed)
        {
            ReloadFromDisk(file);
        }

        RefreshFileList();
        if (wasShowing)
        {
            OpenFile(newPath);
        }
        else if ((_currentAsset?.FilePath ?? _current?.Path) is { } open)
        {
            OpenFile(open);
        }

        UpdateEditorTitle();
        SetStatus(changed.Count == 0
            ? $"Renamed to {Path.GetFileName(newPath)}."
            : $"Renamed to {Path.GetFileName(newPath)} and updated {string.Join(", ", changed.Select(Path.GetFileName))}.");
    }

    private async void OnDeleteFile(object? sender, RoutedEventArgs e)
    {
        if (_project is null || SelectedProjectFile is not { } path)
        {
            return;
        }

        var name = Path.GetFileName(path);
        SaveAll();
        var references = ProjectFiles.FindReferences(_project, path);
        if (references.IsEntry)
        {
            SetStatus($"{name} is the project's entry file, where builds start, so it can't be deleted. Rename it instead.");
            return;
        }

        var where = OperatingSystem.IsWindows() ? "It goes to the Recycle Bin." : "This can't be undone.";
        var choice = await FileDialogs.ChooseAsync(this, "Delete",
            $"Delete {name}? {where}",
            DescribeForDelete(references, ProjectFiles.LabelChanges(_project, path, null)), "Delete", "Cancel");
        if (choice != 0)
        {
            return;
        }

        DeleteFile(path, toRecycleBin: OperatingSystem.IsWindows());
    }

    /// <summary>Closes a project file's editor and deletes the file.</summary>
    internal void DeleteFile(string path, bool toRecycleBin)
    {
        if (_project is null)
        {
            return;
        }

        path = Path.GetFullPath(path);
        var wasShowing = string.Equals(_currentAsset?.FilePath ?? _current?.Path, path, StringComparison.OrdinalIgnoreCase);
        try
        {
            if (toRecycleBin && OperatingSystem.IsWindows())
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            }
            else
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            SetStatus($"Could not delete {Path.GetFileName(path)}: {ex.Message}");
            return;
        }

        _documents.Remove(path);
        _assetEditors.Remove(path);
        if (wasShowing)
        {
            _current = null;
            _currentAsset = null;
            AssetHost.Content = null;
        }

        RefreshFileList();
        if (wasShowing)
        {
            OpenFile(_project.EntryPath);
        }

        SetStatus($"Deleted {Path.GetFileName(path)}.");
    }

    /// <summary>Brings a file the rename rewrote back into its open editor, if it has one.</summary>
    private void ReloadFromDisk(string file)
    {
        if (_documents.TryGetValue(file, out var doc))
        {
            // Replace the text as one edit, so undo can take it back; the document was saved just before.
            doc.Document.Replace(0, doc.Document.TextLength, File.ReadAllText(file));
            doc.IsDirty = false;
        }

        _assetEditors.Remove(file);
    }

    private string DescribeForRename(FileReferences references, IReadOnlyList<LabelChange> labelChanges)
    {
        var sb = new StringBuilder();
        if (references.IsEntry)
        {
            sb.AppendLine("It is the project's entry file: kickstudio.json will point at the new name.");
        }

        foreach (var user in references.CharsetUsers)
        {
            sb.AppendLine($"{Relative(user)} uses it as its charset.");
        }

        foreach (var import in references.Imports)
        {
            sb.AppendLine($"{Relative(import.Path)} imports it ({Times(import.Count)}).");
        }

        foreach (var file in references.DiskFiles)
        {
            sb.AppendLine($"The disk image includes {file}: the list in Project Options will have the new name. The song's name on the disk changes too, so change the name your code loads it by.");
        }

        foreach (var change in labelChanges.Where(c => c.Uses.Count > 0))
        {
            var (oldLabel, newLabel) = (change.OldLabel, change.NewLabel);
            sb.AppendLine();
            if (change.Names is { } names)
            {
                var (oldName, newName) = names.Last();
                sb.AppendLine($"The names of {Relative(change.AssetPath)} in code change, such as {oldName} to {newName}. Code that uses them:");
                foreach (var use in change.Uses)
                {
                    sb.AppendLine($"  {Relative(use.Path)}: {Times(use.Count)}");
                }

                continue;
            }

            sb.AppendLine($"The labels of {Relative(change.AssetPath)} change from {oldLabel} to {newLabel} ({oldLabel.ToUpperInvariant()}_... to {newLabel.ToUpperInvariant()}_...). Code that uses them:");
            foreach (var use in change.Uses)
            {
                sb.AppendLine($"  {Relative(use.Path)}: {Times(use.Count)}");
            }

            sb.AppendLine($"Update renames every {oldLabel}, {oldLabel}_... and {oldLabel.ToUpperInvariant()}_... in those files, including your own labels that start the same way.");
        }

        return sb.ToString().TrimEnd();
    }

    private string DescribeForDelete(FileReferences references, IReadOnlyList<LabelChange> labelChanges)
    {
        var sb = new StringBuilder();
        foreach (var user in references.CharsetUsers)
        {
            sb.AppendLine($"{Relative(user)} uses it as its charset; builds will warn that the charset is missing.");
        }

        foreach (var import in references.Imports)
        {
            sb.AppendLine($"{Relative(import.Path)} imports it ({Times(import.Count)}); the build will fail until that line goes.");
        }

        foreach (var file in references.DiskFiles)
        {
            sb.AppendLine($"The disk image includes {file}. Take it off the list in Project Options.");
        }

        if (references.LabelUses.Count > 0)
        {
            sb.AppendLine($"Code uses its labels ({references.Label}...), so the build will fail until those lines go:");
            foreach (var use in references.LabelUses)
            {
                sb.AppendLine($"  {Relative(use.Path)}: {Times(use.Count)}");
            }
        }

        foreach (var change in labelChanges.Where(c => c.Uses.Count > 0))
        {
            sb.AppendLine($"Without it, the labels of {Relative(change.AssetPath)} go back from {change.OldLabel} to {change.NewLabel}. Code to change:");
            foreach (var use in change.Uses)
            {
                sb.AppendLine($"  {Relative(use.Path)}: {Times(use.Count)}");
            }
        }

        return sb.ToString().TrimEnd();
    }

    private string Relative(string path) =>
        _project is null ? path : Path.GetRelativePath(_project.RootDirectory, path).Replace('\\', '/');

    private static string Times(int count) => count == 1 ? "1 place" : $"{count} places";
}
