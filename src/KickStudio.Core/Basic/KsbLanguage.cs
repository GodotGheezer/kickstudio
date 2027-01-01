namespace KickStudio.Core.Basic;

/// <summary>The words of KickStudio BASIC, for the editor.</summary>
public static class KsbLanguage
{
    public static IReadOnlyList<string> Words { get; } =
        [.. KsbParser.StatementWords, .. KsbParser.TypeWords, .. KsbParser.OperatorWords, .. KsbParser.Functions, .. KsbParser.FreeWords];
}
