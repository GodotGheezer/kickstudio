using KickStudio.Core.AsmInfo;

namespace KickStudio.Core.Build;

public sealed record BuildResult(
    bool Success,
    int ExitCode,
    string Output,
    IReadOnlyList<Diagnostic> Diagnostics,
    AsmInfoFile? AsmInfo,
    TimeSpan Duration)
{
    /// <summary>Memory blocks from -showmem (full builds only).</summary>
    public IReadOnlyList<MemoryBlock> MemoryBlocks { get; init; } = [];

    public int ErrorCount => Diagnostics.Count(d => d.Severity == DiagnosticSeverity.Error);

    public int WarningCount => Diagnostics.Count(d => d.Severity == DiagnosticSeverity.Warning);
}
