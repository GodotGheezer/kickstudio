using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace KickStudio.App.Help;

/// <summary>
/// Turns the help's Markdown into Avalonia controls. It covers what the help pages use: headings, paragraphs, bullet
/// and numbered lists, fenced code, tables, and inline code, bold and links.
/// </summary>
public static partial class MarkdownRenderer
{
    public const string MonoFont = "Cascadia Code,Consolas,Menlo,DejaVu Sans Mono,monospace";

    private static readonly IBrush CodeBackground = new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x80, 0x80));
    private static readonly IBrush InlineCodeForeground = new SolidColorBrush(Color.FromRgb(0xce, 0x91, 0x78));
    private static readonly IBrush LinkForeground = new SolidColorBrush(Color.FromRgb(0x4f, 0xb3, 0xff));
    private static readonly IBrush RuleBrush = new SolidColorBrush(Color.FromArgb(0x50, 0x80, 0x80, 0x80));

    /// <summary>The rendered page, and its headings by anchor (such as "profiles" for "## Profiles").</summary>
    public sealed record Result(StackPanel Content, IReadOnlyDictionary<string, Control> Anchors);

    public static Result Render(string markdown, Action<string> onLink)
    {
        var root = new StackPanel { Spacing = 10 };
        var anchors = new Dictionary<string, Control>(StringComparer.OrdinalIgnoreCase);
        var lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var i = 0;
        while (i < lines.Length)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line))
            {
                i++;
                continue;
            }

            if (line.StartsWith("```", StringComparison.Ordinal))
            {
                var code = new StringBuilder();
                i++;
                while (i < lines.Length && !lines[i].StartsWith("```", StringComparison.Ordinal))
                {
                    code.AppendLine(lines[i]);
                    i++;
                }

                i++;
                root.Children.Add(CodeBlock(code.ToString().TrimEnd('\n', '\r')));
                continue;
            }

            var heading = HeadingLine().Match(line);
            if (heading.Success)
            {
                var level = heading.Groups[1].Value.Length;
                var text = heading.Groups[2].Value.Trim();
                var block = Paragraph(text, onLink);
                block.FontWeight = FontWeight.SemiBold;
                block.FontSize = level switch { 1 => 26, 2 => 20, _ => 16 };
                block.Margin = new Thickness(0, level == 1 ? 0 : 8, 0, 0);
                root.Children.Add(block);
                anchors.TryAdd(Slug(text), block);
                i++;
                continue;
            }

            if (line.TrimStart().StartsWith('|'))
            {
                var rows = new List<string>();
                while (i < lines.Length && lines[i].TrimStart().StartsWith('|'))
                {
                    rows.Add(lines[i].Trim());
                    i++;
                }

                root.Children.Add(Table(rows, onLink));
                continue;
            }

            if (ListLine().IsMatch(line))
            {
                var list = new StackPanel { Spacing = 4 };
                var number = 1;
                while (i < lines.Length && ListLine().Match(lines[i]) is { Success: true } item)
                {
                    var indent = item.Groups[1].Value.Length;
                    var marker = item.Groups[2].Value;
                    var text = item.Groups[3].Value;
                    i++;

                    // Continuation lines of the same item.
                    while (i < lines.Length && lines[i].StartsWith("  ", StringComparison.Ordinal) && !ListLine().IsMatch(lines[i]))
                    {
                        text += " " + lines[i].Trim();
                        i++;
                    }

                    var bullet = marker is "-" or "*" ? "•" : $"{number++}.";
                    var row = new DockPanel { Margin = new Thickness(indent * 10, 0, 0, 0) };
                    var label = new TextBlock { Text = bullet, Width = 22, VerticalAlignment = VerticalAlignment.Top };
                    DockPanel.SetDock(label, Dock.Left);
                    row.Children.Add(label);
                    row.Children.Add(Paragraph(text, onLink));
                    list.Children.Add(row);
                }

                root.Children.Add(list);
                continue;
            }

            // A paragraph runs until a blank line or another block starts.
            var paragraph = new StringBuilder(line.Trim());
            i++;
            while (i < lines.Length && !string.IsNullOrWhiteSpace(lines[i]) && !StartsBlock(lines[i]))
            {
                paragraph.Append(' ').Append(lines[i].Trim());
                i++;
            }

            root.Children.Add(Paragraph(paragraph.ToString(), onLink));
        }

        return new Result(root, anchors);
    }

    /// <summary>The anchor of a heading, as GitHub makes it: "Project Options" becomes "project-options".</summary>
    public static string Slug(string heading)
    {
        var sb = new StringBuilder();
        foreach (var c in heading.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c) || c is '-' or '_')
            {
                sb.Append(c);
            }
            else if (c == ' ')
            {
                sb.Append('-');
            }
        }

        return sb.ToString();
    }

    /// <summary>Plain text with the inline Markdown removed, for tests and searching.</summary>
    public static string PlainText(string text) => InlineToken().Replace(text, m =>
        m.Groups["code"].Success ? m.Groups["code"].Value
        : m.Groups["bold"].Success ? m.Groups["bold"].Value
        : m.Groups["text"].Value);

    private static bool StartsBlock(string line) =>
        line.StartsWith("```", StringComparison.Ordinal) || HeadingLine().IsMatch(line) || line.TrimStart().StartsWith('|') || ListLine().IsMatch(line);

    private static SelectableTextBlock Paragraph(string text, Action<string> onLink)
    {
        var block = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap };
        AddInlines(block.Inlines!, text, onLink);
        return block;
    }

    private static void AddInlines(InlineCollection inlines, string text, Action<string> onLink)
    {
        var at = 0;
        foreach (Match m in InlineToken().Matches(text))
        {
            if (m.Index > at)
            {
                inlines.Add(new Run(text[at..m.Index]));
            }

            if (m.Groups["code"].Success)
            {
                inlines.Add(new Run(m.Groups["code"].Value)
                {
                    FontFamily = new FontFamily(MonoFont),
                    Foreground = InlineCodeForeground,
                    Background = CodeBackground,
                });
            }
            else if (m.Groups["bold"].Success)
            {
                var bold = new Bold();
                AddInlines(bold.Inlines, m.Groups["bold"].Value, onLink);
                inlines.Add(bold);
            }
            else
            {
                var target = m.Groups["href"].Value;
                var link = new TextBlock
                {
                    Text = PlainText(m.Groups["text"].Value),
                    Foreground = LinkForeground,
                    TextDecorations = TextDecorations.Underline,
                    Cursor = new Cursor(StandardCursorType.Hand),
                };
                ToolTip.SetTip(link, target);
                link.PointerPressed += (_, e) =>
                {
                    e.Handled = true;
                    onLink(target);
                };
                inlines.Add(new InlineUIContainer(link) { BaselineAlignment = BaselineAlignment.Baseline });
            }

            at = m.Index + m.Length;
        }

        if (at < text.Length)
        {
            inlines.Add(new Run(text[at..]));
        }
    }

    private static Control CodeBlock(string code) => new Border
    {
        Background = CodeBackground,
        CornerRadius = new CornerRadius(4),
        Padding = new Thickness(12, 8),
        Child = new SelectableTextBlock
        {
            Text = code,
            FontFamily = new FontFamily(MonoFont),
            FontSize = 13,
            TextWrapping = TextWrapping.NoWrap,
        },
    };

    private static Control Table(List<string> rows, Action<string> onLink)
    {
        var cells = rows
            .Where(r => !SeparatorRow().IsMatch(r))
            .Select(SplitRow)
            .ToList();
        var columns = cells.Max(r => r.Count);

        // Share the width by the longest cell in each column, so short columns don't wrap and long ones do.
        var widths = Enumerable.Range(0, columns)
            .Select(c => Math.Clamp(cells.Max(r => c < r.Count ? PlainText(r[c]).Length : 0), 6, 60))
            .ToList();
        var grid = new Grid();
        foreach (var w in widths)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(w, GridUnitType.Star));
        }

        for (var r = 0; r < cells.Count; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (var c = 0; c < columns; c++)
            {
                var block = Paragraph(c < cells[r].Count ? cells[r][c] : string.Empty, onLink);
                if (r == 0)
                {
                    block.FontWeight = FontWeight.SemiBold;
                }

                var border = new Border
                {
                    BorderBrush = RuleBrush,
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    Background = r == 0 ? CodeBackground : null,
                    Padding = new Thickness(8, 4),
                    Child = block,
                };
                Grid.SetRow(border, r);
                Grid.SetColumn(border, c);
                grid.Children.Add(border);
            }
        }

        return grid;
    }

    private static List<string> SplitRow(string row)
    {
        var inner = row.Trim().Trim('|');
        var cells = new List<string>();
        var current = new StringBuilder();
        var inCode = false;
        foreach (var c in inner)
        {
            if (c == '`')
            {
                inCode = !inCode;
            }

            if (c == '|' && !inCode)
            {
                cells.Add(current.ToString().Trim());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }

        cells.Add(current.ToString().Trim());
        return cells;
    }

    [GeneratedRegex(@"^(#{1,6})\s+(.*)$")]
    private static partial Regex HeadingLine();

    [GeneratedRegex(@"^(\s*)([-*]|\d+\.)\s+(.*)$")]
    private static partial Regex ListLine();

    [GeneratedRegex(@"^\|?\s*:?-{3,}")]
    private static partial Regex SeparatorRow();

    [GeneratedRegex(@"`(?<code>[^`]+)`|\*\*(?<bold>.+?)\*\*|\[(?<text>[^\]]+)\]\((?<href>[^)\s]+)\)")]
    private static partial Regex InlineToken();
}
