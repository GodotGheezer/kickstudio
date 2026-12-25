using KickStudio.Core.Projects;

namespace KickStudio.Core.Build;

/// <summary>Builds or checks a project in one language.</summary>
public interface IProjectBuilder
{
    /// <param name="project">The project to build.</param>
    /// <param name="mode">A full build, or a live check that leaves the build output alone.</param>
    /// <param name="replacements">Unsaved editor buffers: original path to temporary file path.</param>
    /// <param name="onOutputLine">Takes each line for the Output tab.</param>
    /// <param name="cancellationToken">Stops the build.</param>
    Task<BuildResult> BuildAsync(
        KickProject project,
        BuildMode mode = BuildMode.Full,
        IReadOnlyDictionary<string, string>? replacements = null,
        Action<string>? onOutputLine = null,
        CancellationToken cancellationToken = default);
}
