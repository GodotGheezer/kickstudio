using KickStudio.Core.Projects;

namespace KickStudio.Core.Build;

public enum BuildMode
{
    /// <summary>Full assemble: writes the program, debug dump, VICE symbols and asminfo.</summary>
    Full,

    /// <summary>Parse-only pass (-noeval) for live diagnostics while typing. Writes no program.</summary>
    Check,
}

/// <summary>Builds the Kick Assembler argument list for a project.</summary>
public static class KickAssemblerCommand
{
    /// <param name="project">The project to build.</param>
    /// <param name="mode">Full build or parse-only check.</param>
    /// <param name="replacements">Unsaved editor buffers: original path to temporary file path (-replacefile).</param>
    public static IReadOnlyList<string> BuildArguments(
        KickProject project,
        BuildMode mode,
        IReadOnlyDictionary<string, string>? replacements = null)
    {
        var manifest = project.Manifest;
        var args = new List<string>
        {
            project.EntryPath,
            "-odir", project.OutputDirectory,
            "-o", project.ProgramPath,
            "-asminfo", mode == BuildMode.Full ? "files|errors|syntax" : "errors|syntax",
            "-asminfofile", project.AsmInfoPath,
            "-libdir", project.GeneratedDirectory,
        };

        foreach (var dir in manifest.LibraryDirectories)
        {
            args.Add("-libdir");
            args.Add(project.Resolve(dir));
        }

        foreach (var symbol in manifest.GetActiveProfile().Defines)
        {
            args.Add("-define");
            args.Add(symbol);
        }

        if (replacements is not null)
        {
            foreach (var (original, replacement) in replacements)
            {
                args.Add("-replacefile");
                args.Add(original);
                args.Add(replacement);
            }
        }

        if (mode == BuildMode.Check)
        {
            args.Add("-noeval");
            args.Add("-nooutput");
        }
        else
        {
            args.Add("-debugdump");
            args.Add("-vicesymbols");
            args.Add("-showmem");
        }

        return args;
    }
}
