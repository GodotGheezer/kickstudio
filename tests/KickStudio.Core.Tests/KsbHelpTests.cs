using System.Text.RegularExpressions;
using KickStudio.Core.Basic;
using KickStudio.Core.Languages;
using KickStudio.Core.Projects;

namespace KickStudio.Core.Tests;

/// <summary>The help page with the keywords has them all, and its examples work.</summary>
public sealed partial class KsbHelpTests : IDisposable
{
    private static readonly string Page = File.ReadAllText(Path.Combine(ExampleProjectTests.FindExamples(), "..", "src", "KickStudio.App", "Help", "basic-keywords.md")).ReplaceLineEndings("\n");

    private readonly string _dir = Directory.CreateTempSubdirectory("kickstudio-help-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    public static TheoryData<int> Examples => [.. Enumerable.Range(0, Example().Count(Page))];

    [Theory]
    [MemberData(nameof(Examples))]
    public void ExamplesHaveNoMistakes(int number)
    {
        var project = KickProject.Create(_dir, "help", ProjectLanguage.KickStudioBasic);
        ExampleProjectTests.Copy(Path.Combine(ExampleProjectTests.FindExamples(), "alien-dodge", "assets"), Path.Combine(_dir, "assets"));
        project.Manifest.Target.Format = OutputFormat.Crt;
        project.Manifest.Target.Cartridge = CartridgeType.EasyFlash;

        // What the example for INCLUDE includes.
        foreach (var (name, content) in new[] { ("player.ksb", "move_player: BORDER 1 : RETURN"), ("enemies.ksb", "move_enemies: BORDER 2 : RETURN") })
        {
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(project.EntryPath)!, name), content);
        }

        var text = Example().Matches(Page)[number].Groups["code"].Value;
        Assert.Empty(KsbConverter.Convert(text, project.EntryPath, KsbAssets.Read(project)).Diagnostics.Select(d => $"{d.Line}: {d.Message}\n{text}"));
    }

    [Fact]
    public void EveryKeywordIsExplained()
    {
        // In a heading or the line below it, or at the start of a table's row.
        var explained = string.Join('\n', Page.Split('\n').Where(l => l.StartsWith("##", StringComparison.Ordinal) || l.StartsWith('`') || l.StartsWith("| `", StringComparison.Ordinal)).Select(l => l.StartsWith('|') ? l.Split('|')[1] : l));
        Assert.DoesNotContain(KsbLanguage.Words, w => !Regex.IsMatch(explained, $@"(?<!\w){Regex.Escape(w)}(?![\w$])"));
    }

    [GeneratedRegex("```\n(?<code>.*?)```", RegexOptions.Singleline)]
    private static partial Regex Example();
}
