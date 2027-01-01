using System.Text.RegularExpressions;

namespace KickStudio.Core.Basic;

/// <summary>
/// SUB, SELECT CASE, ENUM and the commands whose names aren't reserved. Programs from before these commands can have
/// variables with the same names, so a word only is a command where a variable can't be.
/// </summary>
internal sealed partial class KsbParser
{
    /// <summary>The words of this file, for the editor. They can also be names.</summary>
    public static readonly IReadOnlyList<string> FreeWords = ["CASE", "CENTER", "CHARSET", "ENUM", "KEY", "PAUSE", "PRESSED", "SELECT", "SUB", "WRAP", "ZONE"];

    // The names of every SUB, known before anything else, because a call can be above it.
    private readonly HashSet<string> _subs = new(StringComparer.Ordinal);

    [GeneratedRegex(@"^\s*\d*\s*sub\s+(?<name>[a-z_]\w*)(?![\w%$.])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SubLine();

    private void FindSubs(string[] lines)
    {
        var inAsm = false;
        foreach (var line in lines)
        {
            inAsm = inAsm ? !KsbProgramText.EndAsmLine().IsMatch(line) : KsbProgramText.AsmLine().IsMatch(line);
            if (!inAsm && SubLine().Match(line) is { Success: true } sub && sub.Groups["name"].Value.ToUpperInvariant() is var name && !Reserved.Contains(name))
            {
                _subs.Add(name);
            }
        }
    }

    /// <summary>Reads a statement that begins with a word that isn't reserved. False when the word is a variable here.</summary>
    private bool ReadFreeStatement(KsbToken token, KsbSpan span)
    {
        if (_subs.Contains(token.Text))
        {
            ReadSubCall(token, span);
            return true;
        }

        if (IsAssignment())
        {
            return false;
        }

        switch (token.Text)
        {
            case "SUB":
                ReadSub(span);
                return true;
            case "SELECT":
                Expect("CASE");
                var select = new KsbSelect(span with { EndColumn = _tokens[_next - 1].EndColumn }, ReadExpression(), []);
                Add(select);
                _frames.Push(new Frame(select, []));
                return true;
            case "CASE":
                ReadCase(span);
                return true;
            case "ENUM":
                ReadEnum();
                return true;
            case "CHARSET":
                Add(new KsbCharset(span, Accept("OFF") ? null : ReadAssetName("the name of a charset, or OFF")));
                return true;
            case "PAUSE":
                Add(new KsbPause(span, !AtStatementEnd ? ReadExpression() : throw new KsbSyntaxException("PAUSE takes the number of frames to wait, such as PAUSE 30.", span)));
                return true;
            case "ZONE":
                ReadZone(span);
                return true;
            default:
                return false;
        }
    }

    /// <summary>Whether the word before this place gets a value: NAME = ... or NAME(index) = ...</summary>
    private bool IsAssignment()
    {
        var at = _next;
        if (Current.Is("("))
        {
            at = AfterParentheses();
        }

        return _tokens[at].Is("=");
    }

    /// <summary>The place behind the parenthesis that closes the one here.</summary>
    private int AfterParentheses()
    {
        var depth = 0;
        for (var i = _next; i < _tokens.Count - 1; i++)
        {
            depth += _tokens[i].Is("(") ? 1 : _tokens[i].Is(")") ? -1 : 0;
            if (depth == 0)
            {
                return i + 1;
            }
        }

        return _tokens.Count - 1;
    }

    // ----- SUB -----

    private void ReadSub(KsbSpan span)
    {
        if (_frames.Peek().Statement is { } outer and not KsbPartCode)
        {
            throw new KsbSyntaxException(outer is KsbSub ? $"The SUB on {_text.Describe(outer.Span.Line, _line)} needs its END SUB first." : $"A SUB can't be inside a {_frames.Peek().Name}.", span);
        }

        var name = Current;
        if (name.Kind != KsbTokenKind.Word)
        {
            throw new KsbSyntaxException("SUB needs a name, such as SUB SAY(TEXT$).", span);
        }

        if (Reserved.Contains(name.Text))
        {
            throw new KsbSyntaxException($"{name.Text} is a BASIC word, so it can't be the name of a SUB.", SpanOf(name));
        }

        if (name.Text[^1] is '%' or '$' || name.Text.Contains('.', StringComparison.Ordinal))
        {
            throw new KsbSyntaxException("The name of a SUB has only letters, digits and _, because a SUB gives no value.", SpanOf(name));
        }

        if (!_subs.Contains(name.Text))
        {
            throw new KsbSyntaxException("SUB has to be at the start of a line.", span);
        }

        _next++;
        var parameters = new List<KsbDeclaration>();
        if (Accept("(") && !Accept(")"))
        {
            // As in DIM, a type also counts for the names before it that have none.
            var waiting = new List<KsbToken>();
            do
            {
                var parameter = ReadName("a name for the value");
                if (Current.Is("("))
                {
                    throw new KsbSyntaxException("A SUB can't take an array. All arrays belong to the whole program, so it can use them anyway.", SpanOf(Current));
                }

                waiting.Add(parameter);
                if (Accept("AS"))
                {
                    DeclareParameters(ReadType());
                }
            }
            while (Accept(","));
            DeclareParameters(null);
            Expect(")");

            void DeclareParameters(KsbType? type)
            {
                var single = waiting.Count == 1;
                parameters.AddRange(waiting.Select(w => new KsbDeclaration(SpanOf(w), w.Text, null, w.Text[^1] is '$' or '%' && !single ? null : type)));
                waiting.Clear();
            }
        }

        var sub = new KsbSub(span, new KsbTarget(SpanOf(name), name.Text), parameters, []);
        _source.Subs.Add(sub);
        Add(sub);
        _frames.Push(new Frame(sub, sub.Body));
    }

    private KsbType ReadType()
    {
        var type = Current.Text switch
        {
            "BYTE" => KsbType.Byte,
            "WORD" => KsbType.Word,
            "INTEGER" => KsbType.Integer,
            _ => throw new KsbSyntaxException("After AS comes BYTE (0 to 255), WORD (0 to 65535) or INTEGER (-32768 to 32767).", SpanOf(Current)),
        };
        _next++;
        return type;
    }

    private void CloseSub(KsbSpan span)
    {
        if (_frames.Peek().Statement is not KsbSub sub)
        {
            throw new KsbSyntaxException(CloseMessage("END SUB", "SUB"), span);
        }

        sub.EndSpan = span;
        _frames.Pop();
    }

    private void ReadSubCall(KsbToken name, KsbSpan span)
    {
        if (Current.Is("="))
        {
            throw new KsbSyntaxException(IsSubMessage(name.Text), span);
        }

        IReadOnlyList<KsbExpression> arguments = [];
        var after = _tokens[Current.Is("(") ? AfterParentheses() : _next];
        if (Current.Is("(") && (after.Kind == KsbTokenKind.End || after.Is(":") || after.Is("ELSE")))
        {
            _next++;
            if (!Accept(")"))
            {
                arguments = ReadList(ReadExpression);
                Expect(")");
            }
        }
        else if (!AtStatementEnd)
        {
            arguments = ReadList(ReadExpression);
        }

        Add(new KsbSubCall(SpanTo(name), new KsbTarget(span, name.Text), arguments));
    }

    private static string IsSubMessage(string name) => $"{name} is a SUB. It works as a command of its own, and can't be a variable, a constant or a label too.";

    // ----- SELECT CASE -----

    private void ReadCase(KsbSpan span)
    {
        var frame = _frames.Peek();
        if (frame.Statement is not KsbSelect select)
        {
            throw new KsbSyntaxException(CloseMessage("CASE", "SELECT CASE"), span);
        }

        if (select.Cases is [.., { Values: null }])
        {
            throw new KsbSyntaxException("CASE ELSE has to be the last one, because it takes everything that is left.", span);
        }

        var next = new KsbCase(span, Accept("ELSE") ? null : ReadList(() => (ReadExpression(), Accept("TO") ? ReadExpression() : null)), []);
        select.Cases.Add(next);
        frame.Body = next.Body;
    }

    private void CloseSelect(KsbSpan span)
    {
        if (_frames.Peek().Statement is not KsbSelect select)
        {
            throw new KsbSyntaxException(CloseMessage("END SELECT", "SELECT CASE"), span);
        }

        _frames.Pop();
        if (select.Cases.Count == 0)
        {
            throw new KsbSyntaxException("This SELECT CASE has no CASE.", select.Span);
        }
    }

    // ----- The others -----

    private void ReadEnum()
    {
        // ENUM A, B, C or ENUM 32, A, B, C. A lone name in front is the first of the list.
        KsbExpression? start = null;
        if (Current.Kind != KsbTokenKind.Word || _tokens[_next + 1] is not ({ Kind: KsbTokenKind.End } or { Kind: KsbTokenKind.Symbol, Text: "," or ":" }))
        {
            start = ReadExpression();
            Expect(",");
        }

        var number = 0;
        do
        {
            var name = ReadName("a name for the number");
            var span = SpanOf(name);
            KsbExpression value = new KsbNumber(span, number);
            if (start is not null)
            {
                value = number == 0 ? start : new KsbBinary(start.Span, "+", start, value);
            }

            _source.Constants.Add(new KsbConstant(span, name.Text, value));
            number++;
        }
        while (Accept(","));
    }

    private void ReadZone(KsbSpan span)
    {
        _source.HasZones = true;
        if (Accept("OFF"))
        {
            Add(new KsbZoneOff(span, null));
            return;
        }

        var number = ReadExpression();
        if (Accept("OFF"))
        {
            Add(new KsbZoneOff(span, number));
            return;
        }

        IReadOnlyList<KsbExpression> places = Accept(",") ? ReadList(ReadExpression) : [];
        Add(places.Count == 4 ? new KsbZone(span, number, places)
            : throw new KsbSyntaxException("ZONE takes a number and then the left, top, right and bottom, such as ZONE 1, 24, 50, 100, 90.", span));
    }

    /// <summary>Whether WRAP behind PRINT is the command. A variable of that name has nothing but an operator or a separator behind it.</summary>
    private bool IsWrap() => Current.Is("WRAP") && _tokens[_next + 1] is { Kind: KsbTokenKind.Number } or { Kind: KsbTokenKind.Word, Text: not ("AND" or "OR" or "ELSE") };

    private void ReadPrintWrap(KsbSpan span)
    {
        var place = new List<KsbExpression> { ReadExpression() };
        var center = false;
        while (Accept(","))
        {
            if (place.Count == 3)
            {
                center = Accept("CENTER") ? true : throw new KsbSyntaxException("Behind the width can come CENTER, or a semicolon and the text.", SpanOf(Current));
                break;
            }

            place.Add(ReadExpression());
        }

        if (place.Count != 3 || !Accept(";"))
        {
            throw new KsbSyntaxException("PRINT WRAP takes a column, a row and a width, and then a semicolon and the text, such as PRINT WRAP 1, 19, 38; S$.", place.Count != 3 ? span : SpanOf(Current));
        }

        var items = new List<KsbExpression>();
        var stays = false;
        while (!AtStatementEnd)
        {
            stays = Accept(";");
            if (stays)
            {
                continue;
            }

            if (Current.Is(","))
            {
                throw new KsbSyntaxException("PRINT WRAP has no columns for a comma to go to. Put semicolons between the texts.", SpanOf(Current));
            }

            items.Add(ReadExpression());
        }

        Add(new KsbPrintWrap(span, place, center, items, stays));
    }

    /// <summary>KEY with a key in quotes. Anything else is an array of that name.</summary>
    private KsbKey? ReadKey()
    {
        if (!Current.Is("KEY") || !_tokens[_next + 1].Is("(") || _tokens[_next + 2].Kind != KsbTokenKind.Text)
        {
            return null;
        }

        var first = Current;
        _next += 2;
        var text = Current;
        _next++;
        Expect(")");
        if (KsbKeys.Find(text.Text.Trim('"')) is { } code)
        {
            return new KsbKey(SpanTo(first), code);
        }

        throw new KsbSyntaxException(text.Text is "\"\"" ? "KEY needs a key, such as KEY(\"W\")."
            : $"There is no key {text.Text}. Write what is on the key without SHIFT, such as \"W\" or \"1\", or a name in braces, such as \"{{space}}\", \"{{return}}\", \"{{shift}}\" or \"{{f1}}\".", SpanOf(text));
    }
}
