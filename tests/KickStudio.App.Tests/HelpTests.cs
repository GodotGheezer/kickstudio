using System.Text.RegularExpressions;
using Avalonia.Headless.XUnit;
using KickStudio.App.Help;
using KickStudio.App.Views;
using KickStudio.Core.Projects;

namespace KickStudio.App.Tests;

public partial class HelpTests
{
    [Fact]
    public void EveryHelpPageIsEmbeddedWithATitle()
    {
        Assert.Equal(HelpPages.Order.Length, HelpPages.All.Count);
        Assert.All(HelpPages.All, p => Assert.False(string.IsNullOrWhiteSpace(p.Title)));
        Assert.Equal("Welcome to KickStudio", HelpPages.Find("index.md")!.Title);
    }

    [Fact]
    public void EveryLinkGoesToAPageAndHeadingThatExist()
    {
        foreach (var page in HelpPages.All)
        {
            foreach (Match link in Link().Matches(page.Markdown))
            {
                var target = link.Groups[1].Value;
                var hash = target.IndexOf('#', StringComparison.Ordinal);
                var name = hash < 0 ? target : target[..hash];
                var linked = name.Length == 0 ? page : HelpPages.Find(name);
                Assert.True(linked is not null, $"{page.Name} links to missing page {target}");
                if (hash >= 0)
                {
                    var anchor = target[(hash + 1)..];
                    var headings = linked!.Markdown.Split('\n').Where(l => l.StartsWith('#')).Select(l => MarkdownRenderer.Slug(l.TrimStart('#')));
                    Assert.True(headings.Contains(anchor), $"{page.Name} links to missing heading {target}");
                }
            }
        }
    }

    [Fact]
    public void ContentsPageLinksToEveryOtherPage()
    {
        var index = HelpPages.Find("index.md")!.Markdown;
        foreach (var page in HelpPages.All.Where(p => p.Name != "index.md"))
        {
            Assert.Contains($"]({page.Name})", index, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void SearchFindsPagesContainingEveryWord()
    {
        var found = HelpPages.Search("sfx_play").Select(p => p.Name).ToList();
        Assert.Contains("sound-player.md", found);
        Assert.Contains("labels.md", found);
        Assert.DoesNotContain("charsets.md", found);
        Assert.Equal(HelpPages.All.Count, HelpPages.Search("  ").Count());
    }

    [Fact]
    public void SlugsMatchGitHubAnchors()
    {
        Assert.Equal("project-options", MarkdownRenderer.Slug("Project Options"));
        Assert.Equal("sound-player-in-your-code", MarkdownRenderer.Slug("Sound player in your code"));
        Assert.Equal("tile-maps-mapjson", MarkdownRenderer.Slug("Tile maps (`*.map.json`)"));
    }

    [AvaloniaFact]
    public void EveryPageRendersWithItsHeadings()
    {
        foreach (var page in HelpPages.All)
        {
            var result = MarkdownRenderer.Render(page.Markdown, _ => { });
            Assert.NotEmpty(result.Content.Children);
            Assert.Contains(MarkdownRenderer.Slug(page.Title), result.Anchors.Keys);
        }
    }

    [AvaloniaFact]
    public void HelpWindowFollowsLinksAndGoesBack()
    {
        var window = HelpWindow.Open(null, "index.md");
        try
        {
            Assert.Equal("index.md", window.CurrentPage);
            window.Navigate("projects.md#profiles");
            Assert.Equal("projects.md", window.CurrentPage);
            window.Navigate("sprites.md");
            Assert.Equal("sprites.md", window.CurrentPage);
            Assert.Same(window, HelpWindow.Open(null, "labels.md"));
            Assert.Equal("labels.md", window.CurrentPage);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void F1OpensThePageForTheOpenEditor()
    {
        var dir = Directory.CreateTempSubdirectory("kickstudio-app-").FullName;
        try
        {
            KickProject.Create(dir, "demo");
            var window = new MainWindow();
            window.Show();
            Assert.Equal("index.md", window.ContextHelpPage());
            window.TryOpenProject(dir);
            Assert.Equal("code-editor.md", window.ContextHelpPage());
            window.CreateSoundBank(Path.Combine(dir, "assets", "sfx"));
            Assert.Equal("sound-effects.md", window.ContextHelpPage());
            window.Close();
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [GeneratedRegex(@"\]\(([^)\s]+)\)")]
    private static partial Regex Link();
}
