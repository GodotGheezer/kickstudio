using KickStudio.Core.Basic;
using KickStudio.Core.Build;
using KickStudio.Core.Debugging;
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

    public static readonly ProjectLanguage KickStudioBasic = new()
    {
        Name = "KickStudio BASIC",
        Extensions = [".ksb"],
        GrammarScope = KsbGrammar.ScopeName,
        GrammarJson = KsbGrammar.ToJson,
        StarterProgram = KsbBuilder.StarterProgram,
        UsesKickAssembler = true,
        CanDebug = true,
        CreateBuilder = assembler => new KsbBuilder(assembler),
        LoadDebugInfo = KsbBuilder.LoadDebugInfo,
    };

    private ProjectLanguage()
    {
    }

    public static IReadOnlyList<ProjectLanguage> All { get; } = [KickAssembler, BasicV2, KickStudioBasic];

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

    /// <summary>What builds a project of this language, given what runs Kick Assembler.</summary>
    public Func<IProjectBuilder, IProjectBuilder> CreateBuilder { get; init; } = assembler => assembler;

    /// <summary>Reads the debug information of the last build.</summary>
    public Func<KickProject, DebugInfo> LoadDebugInfo { get; init; } = project => DebugInfo.Load(project.DebugDumpPath);

    /// <summary>The language of a file. Anything unknown is Kick Assembler, which takes any extension.</summary>
    public static ProjectLanguage ForFile(string path) =>
        All.FirstOrDefault(l => l.Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)) ?? KickAssembler;
}
