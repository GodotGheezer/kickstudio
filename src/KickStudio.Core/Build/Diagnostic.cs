using KickStudio.Core.AsmInfo;

namespace KickStudio.Core.Build;

public enum DiagnosticSeverity
{
    Error,
    Warning,
    Info,
}

/// <summary>A build problem mapped to a file position. Lines and columns are 1-based.</summary>
public sealed record Diagnostic(
    DiagnosticSeverity Severity,
    string Message,
    string? FilePath,
    int Line,
    int Column,
    int EndLine,
    int EndColumn)
{
    /// <summary>For a program the build wrote but left off the disk image, its path as the project's disk files list would have it.</summary>
    public string? MissingDiskFile { get; init; }

    /// <summary>True when the file lives inside the Kick Assembler jar rather than on disk.</summary>
    public bool IsInsideAssembler => FilePath?.StartsWith("KickAss.jar:", StringComparison.OrdinalIgnoreCase) == true;

    public string Location => FilePath is null ? string.Empty : $"{Path.GetFileName(FilePath)}({Line},{Column})";

    public override string ToString() => $"{Severity}: {Location} {Message}".Trim();

    /// <summary>Converts the errors section of an asminfo file into diagnostics with resolved paths.</summary>
    public static IReadOnlyList<Diagnostic> FromAsmInfo(AsmInfoFile info, string baseDirectory)
    {
        return info.Errors.Select(e =>
        {
            var path = info.GetFilePath(e.Range.FileIndex);
            if (path is not null && !path.StartsWith("KickAss.jar:", StringComparison.OrdinalIgnoreCase) && !Path.IsPathRooted(path))
            {
                path = Path.GetFullPath(Path.Combine(baseDirectory, path));
            }

            var severity = e.Severity switch
            {
                AsmInfoSeverity.Warning => DiagnosticSeverity.Warning,
                AsmInfoSeverity.Info => DiagnosticSeverity.Info,
                _ => DiagnosticSeverity.Error,
            };
            return new Diagnostic(severity, e.Message, path, e.Range.StartLine, e.Range.StartColumn, e.Range.EndLine, e.Range.EndColumn);
        }).ToList();
    }

    /// <summary>
    /// Maps diagnostics reported against a -replacefile temporary file back to the original file,
    /// so squiggles land in the editor buffer the user is typing in.
    /// </summary>
    public static IReadOnlyList<Diagnostic> MapReplacedFiles(IReadOnlyList<Diagnostic> diagnostics, IReadOnlyDictionary<string, string>? replacements)
    {
        if (replacements is null || replacements.Count == 0)
        {
            return diagnostics;
        }

        var back = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (original, replacement) in replacements)
        {
            back[Path.GetFullPath(replacement)] = original;
        }

        return diagnostics.Select(d =>
            d.FilePath is not null && !d.IsInsideAssembler && back.TryGetValue(Path.GetFullPath(d.FilePath), out var original)
                ? d with { FilePath = original }
                : d).ToList();
    }
}
