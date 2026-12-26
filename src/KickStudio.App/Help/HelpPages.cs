using System.Reflection;

namespace KickStudio.App.Help;

/// <summary>A page of the help: its file name (such as "sprites.md"), title and Markdown text.</summary>
public sealed record HelpPage(string Name, string Title, string Markdown);

/// <summary>The help pages, embedded in the app as Markdown resources named Help.&lt;file&gt;.md.</summary>
public static class HelpPages
{
    /// <summary>Page order in the contents list.</summary>
    public static readonly string[] Order =
    [
        "index.md", "projects.md", "code-editor.md", "basic-v2.md", "kickstudio-basic.md", "basic-keywords.md", "debugging.md", "assets.md",
        "sprites.md", "charsets.md", "tilemaps.md", "screens.md", "bitmaps.md",
        "sound-effects.md", "tracker.md", "sound-player.md", "labels.md", "shortcuts.md", "troubleshooting.md",
    ];

    private static readonly Lazy<IReadOnlyList<HelpPage>> pages = new(Load);

    public static IReadOnlyList<HelpPage> All => pages.Value;

    public static HelpPage? Find(string name) =>
        All.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The pages whose title or text contains every word of the query.</summary>
    public static IEnumerable<HelpPage> Search(string? query)
    {
        var words = (query ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return All.Where(p => words.All(w => p.Markdown.Contains(w, StringComparison.OrdinalIgnoreCase)));
    }

    private static List<HelpPage> Load()
    {
        var assembly = typeof(HelpPages).Assembly;
        var result = new List<HelpPage>();
        foreach (var name in Order)
        {
            using var stream = assembly.GetManifestResourceStream("Help." + name);
            if (stream is null)
            {
                continue;
            }

            using var reader = new StreamReader(stream);
            var text = reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal);
            var title = text.Split('\n').FirstOrDefault(l => l.StartsWith("# ", StringComparison.Ordinal))?[2..].Trim() ?? name;
            result.Add(new HelpPage(name, title, text));
        }

        return result;
    }
}
