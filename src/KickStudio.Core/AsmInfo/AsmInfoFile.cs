namespace KickStudio.Core.AsmInfo;

public enum AsmInfoSeverity
{
    Error,
    Warning,
    Info,
}

public sealed record AsmInfoError(AsmInfoSeverity Severity, SourceRange Range, string Message);

public sealed record AsmInfoSyntaxEntry(string Type, SourceRange Range);

public sealed record AsmInfoDirective(string Name, string Example, string Description);

public enum LibraryEntryKind
{
    Constant,
    Function,
}

public sealed record AsmInfoLibraryEntry(string Library, LibraryEntryKind Kind, string Name, int ArgumentCount);

/// <summary>The parsed content of a Kick Assembler asminfo file.</summary>
public sealed class AsmInfoFile
{
    public string? Version { get; internal set; }

    public List<AsmInfoLibraryEntry> Libraries { get; } = [];

    public List<AsmInfoDirective> Directives { get; } = [];

    public List<AsmInfoDirective> PreprocessorDirectives { get; } = [];

    /// <summary>File index to path. Paths starting with "KickAss.jar:" live inside the assembler jar.</summary>
    public Dictionary<int, string> Files { get; } = [];

    public List<AsmInfoSyntaxEntry> Syntax { get; } = [];

    public List<AsmInfoError> Errors { get; } = [];

    public string? GetFilePath(int index) => Files.TryGetValue(index, out var path) ? path : null;
}
