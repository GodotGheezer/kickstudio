using KickStudio.Core.Basic;
using KickStudio.Core.Language;
using KickStudio.Core.Projects;

namespace KickStudio.Core.Languages;

/// <summary>A language a project can be written in. The extension of the project's entry file picks it.</summary>
public sealed class ProjectLanguage
{
    public static readonly ProjectLanguage KickAssembler = new()
    {
        Name = "Kick Assembler",
        Extensions = ProjectFiles.SourceExtensions,
        GrammarScope = KickAssGrammar.ScopeName,
        GrammarJson = () => KickAssGrammar.ToJson(),
        StarterProgram = KickProject.StarterProgram,
        UsesKickAssembler = true,
        CanDebug = true,
    };

    public static readonly ProjectLanguage BasicV2 = new()
    {
        Name = "BASIC V2",
        Extensions = [".bas"],
        GrammarScope = BasicGrammar.ScopeName,
        GrammarJson = BasicGrammar.ToJson,
        StarterProgram = BasicBuilder.StarterProgram,
    };

    private ProjectLanguage()
    {
    }

    public static IReadOnlyList<ProjectLanguage> All { get; } = [KickAssembler, BasicV2];

    public required string Name { get; init; }

    /// <summary>File extensions with their dot. New projects use the first.</summary>
    public required IReadOnlyList<string> Extensions { get; init; }

    public required string GrammarScope { get; init; }

    public required Func<string> GrammarJson { get; init; }

    public required string StarterProgram { get; init; }

    /// <summary>Whether building needs Java and KickAss.jar.</summary>
    public bool UsesKickAssembler { get; init; }

    /// <summary>Whether a build makes debug information, for breakpoints and stepping.</summary>
    public bool CanDebug { get; init; }

    /// <summary>The language of a file. Anything unknown is Kick Assembler, which takes any extension.</summary>
    public static ProjectLanguage ForFile(string path) =>
        All.FirstOrDefault(l => l.Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)) ?? KickAssembler;
}
