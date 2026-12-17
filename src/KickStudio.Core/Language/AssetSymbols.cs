using System.Text.RegularExpressions;
using KickStudio.Core.Assets;
using KickStudio.Core.Projects;

namespace KickStudio.Core.Language;

public enum AssetSymbolKind
{
    /// <summary>A <c>.label NAME = value</c> such as SPRITES_SHIP_POINTER or SFX_SHOOT.</summary>
    Value,

    /// <summary>An address label such as <c>font:</c>, <c>playfield_map:</c> or <c>sound_init:</c>.</summary>
    Label,

    /// <summary>A macro such as <c>title_show()</c> or <c>playfield_draw(screen, colors)</c>.</summary>
    Macro,
}

/// <summary>A name that the generated asset includes define, for code completion.</summary>
/// <param name="Name">The name as code writes it.</param>
/// <param name="Kind">What sort of name it is.</param>
/// <param name="Detail">The value, or the macro's parameter list, such as "= SPRITES_POINTER + 1" or "(screen, colors)".</param>
/// <param name="Comment">The comment that the include gives it, or an empty string.</param>
/// <param name="Source">The asset file it comes from (such as assets/sprites.sprites.json), or the generated file name.</param>
public sealed record AssetSymbol(string Name, AssetSymbolKind Kind, string Detail, string Comment, string Source)
{
    /// <summary>The text completion inserts: macros get their parentheses.</summary>
    public string InsertText => Kind == AssetSymbolKind.Macro ? Name + (Detail == "()" ? "()" : "(") : Name;
}

/// <summary>
/// Reads the names (values, labels and macros) out of the includes that <see cref="AssetPipeline"/> generates.
/// The includes are made in memory, so completion knows them before the first build and right after an asset is saved.
/// </summary>
public static partial class AssetSymbols
{
    /// <summary>Internal names of the sound player, not meant for game code.</summary>
    private const string PlayerPrefix = "kp_";

    /// <summary>The names every asset in the project defines.</summary>
    public static IReadOnlyList<AssetSymbol> For(KickProject project) =>
        FromIncludes(AssetPipeline.GenerateIncludes(project));

    /// <summary>The names defined by a set of generated includes, keyed by file name.</summary>
    public static IReadOnlyList<AssetSymbol> FromIncludes(IReadOnlyDictionary<string, string> includes)
    {
        var symbols = new List<AssetSymbol>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (file, text) in includes.OrderBy(f => f.Key, StringComparer.OrdinalIgnoreCase))
        {
            foreach (var symbol in Parse(file, text))
            {
                if (seen.Add(symbol.Name))
                {
                    symbols.Add(symbol);
                }
            }
        }

        return symbols;
    }

    /// <summary>The names one generated include defines.</summary>
    public static IReadOnlyList<AssetSymbol> Parse(string fileName, string text)
    {
        var symbols = new List<AssetSymbol>();
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var source = fileName;
        if (lines.Length > 0 && GeneratedFrom().Match(lines[0]) is { Success: true } header)
        {
            source = header.Groups[1].Value;
        }

        var depth = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var (code, comment) = SplitComment(line);
            if (depth == 0)
            {
                if (LabelDirective().Match(code) is { Success: true } value)
                {
                    var name = value.Groups[1].Value;
                    if (!name.StartsWith(PlayerPrefix, StringComparison.Ordinal))
                    {
                        symbols.Add(new AssetSymbol(name, AssetSymbolKind.Value, "= " + value.Groups[2].Value.Trim(), comment, source));
                    }
                }
                else if (MacroDirective().Match(code) is { Success: true } macro)
                {
                    var parameters = "(" + string.Join(", ", macro.Groups[2].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)) + ")";
                    var macroComment = CommentAbove(lines, i, skipOneLine: true);
                    if (symbols.Count > 0 && symbols[^1] is { Kind: AssetSymbolKind.Label } table && table.Comment == macroComment && table.Comment.Length > 0)
                    {
                        // The comment sits above the macro's table, but it describes the macro.
                        symbols[^1] = table with { Comment = string.Empty };
                    }

                    symbols.Add(new AssetSymbol(macro.Groups[1].Value, AssetSymbolKind.Macro, parameters, macroComment, source));
                }
                else if (CodeLabel().Match(code) is { Success: true } label)
                {
                    var name = label.Groups[1].Value;
                    if (!name.StartsWith(PlayerPrefix, StringComparison.Ordinal))
                    {
                        var rest = label.Groups[2].Value.Trim();
                        var detail = rest.StartsWith(".import binary", StringComparison.Ordinal) ? rest[".import ".Length..] : rest;
                        if (detail.Length > 48)
                        {
                            detail = detail[..45] + "...";
                        }

                        symbols.Add(new AssetSymbol(name, AssetSymbolKind.Label, detail, comment.Length > 0 ? comment : CommentAbove(lines, i), source));
                    }
                }
            }

            depth = Math.Max(0, depth + code.Count(c => c == '{') - code.Count(c => c == '}'));
        }

        return symbols;
    }

    /// <summary>Splits "code // comment" (ignoring // inside strings).</summary>
    private static (string Code, string Comment) SplitComment(string line)
    {
        var inString = false;
        for (var i = 0; i < line.Length - 1; i++)
        {
            if (line[i] == '"')
            {
                inString = !inString;
            }
            else if (!inString && line[i] == '/' && line[i + 1] == '/')
            {
                return (line[..i], line[(i + 2)..].Trim());
            }
        }

        return (line, string.Empty);
    }

    /// <summary>
    /// The block of // lines right above a line. A macro may skip one line of data between them,
    /// as the draw macros have their index table there.
    /// </summary>
    private static string CommentAbove(string[] lines, int index, bool skipOneLine = false)
    {
        var end = index - 1;
        while (skipOneLine && end >= 1 && lines[end].Trim().Length == 0)
        {
            end--;
        }

        if (skipOneLine && end >= 1 && !IsComment(lines[end]) && lines[end].Trim().Length > 0 && IsComment(lines[end - 1]))
        {
            end--;
        }

        var start = end;
        while (start >= 0 && IsComment(lines[start]))
        {
            start--;
        }

        var block = lines[(start + 1)..(end + 1)]
            .Select(l => l.TrimStart()[2..].Trim().TrimStart('-').Trim())
            .Where(l => !l.StartsWith("Generated by KickStudio", StringComparison.Ordinal));
        return string.Join(" ", block).Trim();
    }

    private static bool IsComment(string line) => line.TrimStart().StartsWith("//", StringComparison.Ordinal);

    [GeneratedRegex(@"^//\s*Generated by KickStudio from (.+?)\. Do not edit")]
    private static partial Regex GeneratedFrom();

    [GeneratedRegex(@"^\s*\.label\s+([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(.+)$")]
    private static partial Regex LabelDirective();

    [GeneratedRegex(@"^\s*\.macro\s+([A-Za-z_][A-Za-z0-9_]*)\s*\(([^)]*)\)")]
    private static partial Regex MacroDirective();

    [GeneratedRegex(@"^([A-Za-z_][A-Za-z0-9_]*):(.*)$")]
    private static partial Regex CodeLabel();
}
