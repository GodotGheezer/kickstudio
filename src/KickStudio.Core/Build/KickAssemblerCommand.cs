using KickStudio.Core.Projects;

namespace KickStudio.Core.Build;

public enum BuildMode
{
    /// <summary>Full assemble: writes the program, debug dump, VICE symbols and asminfo.</summary>
    Full,

    /// <summary>
    /// Live check while typing: a full assemble of the unsaved buffers into a scratch folder,
    /// so evaluation errors (such as an unknown label) are caught, not only syntax errors.
    /// </summary>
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
        var check = mode == BuildMode.Check;
        var args = new List<string>
        {
            project.EntryPath,
            "-odir", check ? project.CheckDirectory : project.OutputDirectory,
            "-o", check ? Path.Combine(project.CheckDirectory, "check.prg") : project.ProgramPath,
            "-asminfo", "files|errors|syntax",
            "-asminfofile", check ? project.CheckAsmInfoPath : project.AsmInfoPath,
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

        args.AddRange(manifest.GetActiveProfile().KickArguments.Where(a => !string.IsNullOrWhiteSpace(a)));

        if (replacements is not null)
        {
            foreach (var (original, replacement) in replacements)
            {
                args.Add("-replacefile");
                args.Add(original);
                args.Add(replacement);
            }
        }

        if (!check)
        {
            args.Add("-debugdump");
            args.Add("-vicesymbols");
            args.Add("-showmem");
        }

        return args;
    }
}
