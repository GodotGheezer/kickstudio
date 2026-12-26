using KickStudio.Core.Assets;
using KickStudio.Core.Basic;
using KickStudio.Core.Language;
using KickStudio.Core.Languages;
using KickStudio.Core.Projects;

namespace KickStudio.App.Editor;

/// <summary>
/// The names the project's assets generate, for completion. They are worked out again only when an asset file
/// is added, removed or saved, so typing stays quick.
/// </summary>
public sealed class AssetSymbolCache
{
    private string? _stamp;

    public IReadOnlyList<AssetSymbol> Symbols { get; private set; } = [];

    /// <summary>The generated include files (assets.asm, multiplexer.asm and so on) code can #import.</summary>
    public IReadOnlyList<string> Includes { get; private set; } = [];

    /// <summary>What the assets are called in KickStudio BASIC, with a description.</summary>
    public IReadOnlyList<(string Name, string Description, bool IsPartOnly)> BasicNames { get; private set; } = [];

    public void Clear()
    {
        BasicNames = [];
        _stamp = null;
        Symbols = [];
        Includes = [];
    }

    /// <summary>Brings the names up to date with the asset files on disk.</summary>
    public IReadOnlyList<AssetSymbol> Refresh(KickProject project)
    {
        string stamp;
        try
        {
            stamp = Stamp(project);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Symbols;
        }

        if (stamp == _stamp)
        {
            return Symbols;
        }

        try
        {
            var includes = AssetPipeline.GenerateIncludes(project);
            Symbols = AssetSymbols.FromIncludes(includes);
            Includes = includes.Keys.Order(StringComparer.OrdinalIgnoreCase).ToList();
            BasicNames = project.Language == ProjectLanguage.KickStudioBasic ? KsbAssets.Read(project).Names().ToList() : [];
            _stamp = stamp;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException or ArgumentException)
        {
            // An asset half written by another program: keep the last names and try again next time.
        }

        return Symbols;
    }

    private static string Stamp(KickProject project) => string.Join("|", AssetPipeline.Extensions
        .SelectMany(ext => AssetPipeline.FindAssets(project, ext))
        .Select(path => $"{path}:{File.GetLastWriteTimeUtc(path).Ticks}:{project.RootDirectory}"));
}
