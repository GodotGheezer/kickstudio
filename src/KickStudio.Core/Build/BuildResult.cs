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
    public int ErrorCount => Diagnostics.Count(d => d.Severity == DiagnosticSeverity.Error);

    public int WarningCount => Diagnostics.Count(d => d.Severity == DiagnosticSeverity.Warning);
}
