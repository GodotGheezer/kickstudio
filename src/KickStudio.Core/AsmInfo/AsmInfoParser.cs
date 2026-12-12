using System.Globalization;

namespace KickStudio.Core.AsmInfo;

/// <summary>
/// Parses the asminfo format described in chapter 15 of the Kick Assembler 5.x manual.
/// Sections start with "[name]"; each line holds semicolon separated fields, and the last
/// field of some sections may itself contain semicolons.
/// </summary>
public static class AsmInfoParser
{
    public static AsmInfoFile Parse(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var result = new AsmInfoFile();
        string? section = null;

        foreach (var rawLine in content.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line.Length == 0)
            {
                continue;
            }

            if (line[0] == '[' && line.EndsWith(']'))
            {
                section = line[1..^1].Trim().ToLowerInvariant();
                continue;
            }

            switch (section)
            {
                case "version":
                    result.Version = line.Trim();
                    break;
                case "libraries":
                    ParseLibrary(line, result);
                    break;
                case "directives":
                    if (ParseDirective(line) is { } directive)
                    {
                        result.Directives.Add(directive);
                    }

                    break;
                case "ppdirectives":
                case "preprocessordirectives":
                    if (ParseDirective(line) is { } ppDirective)
                    {
                        result.PreprocessorDirectives.Add(ppDirective);
                    }

                    break;
                case "files":
                    ParseFile(line, result);
                    break;
                case "syntax":
                    ParseSyntax(line, result);
                    break;
                case "errors":
                    ParseError(line, result);
                    break;
            }
        }

        return result;
    }

    private static void ParseLibrary(string line, AsmInfoFile result)
    {
        var fields = line.Split(';');
        if (fields.Length < 3)
        {
            return;
        }

        if (fields[1].Equals("constant", StringComparison.OrdinalIgnoreCase))
        {
            result.Libraries.Add(new AsmInfoLibraryEntry(fields[0], LibraryEntryKind.Constant, fields[2], 0));
        }
        else if (fields[1].Equals("function", StringComparison.OrdinalIgnoreCase))
        {
            var args = fields.Length > 3 && int.TryParse(fields[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
            result.Libraries.Add(new AsmInfoLibraryEntry(fields[0], LibraryEntryKind.Function, fields[2], args));
        }
    }

    private static AsmInfoDirective? ParseDirective(string line)
    {
        // directive;example;description  (description may contain semicolons)
        var fields = line.Split(';', 3);
        return fields.Length switch
        {
            3 => new AsmInfoDirective(fields[0], fields[1], fields[2]),
            2 => new AsmInfoDirective(fields[0], fields[1], string.Empty),
            _ => null,
        };
    }

    private static void ParseFile(string line, AsmInfoFile result)
    {
        // index;filepath  (path may contain semicolons)
        var fields = line.Split(';', 2);
        if (fields.Length == 2 && int.TryParse(fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
        {
            result.Files[index] = fields[1];
        }
    }

    private static void ParseSyntax(string line, AsmInfoFile result)
    {
        var fields = line.Split(';');
        if (fields.Length >= 2 && SourceRange.TryParse(fields[1], out var range))
        {
            result.Syntax.Add(new AsmInfoSyntaxEntry(fields[0], range));
        }
    }

    private static void ParseError(string line, AsmInfoFile result)
    {
        // level;sourcerange;message  (message may contain semicolons)
        var fields = line.Split(';', 3);
        if (fields.Length < 3 || !SourceRange.TryParse(fields[1], out var range))
        {
            return;
        }

        var severity = fields[0].Trim().ToLowerInvariant() switch
        {
            "warning" => AsmInfoSeverity.Warning,
            "info" => AsmInfoSeverity.Info,
            _ => AsmInfoSeverity.Error,
        };
        result.Errors.Add(new AsmInfoError(severity, range, fields[2]));
    }
}
