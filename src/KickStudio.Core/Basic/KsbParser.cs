using System.Text.RegularExpressions;
using KickStudio.Core.Build;

namespace KickStudio.Core.Basic;

/// <summary>Reads KickStudio BASIC (.ksb) text into statements. It goes on after a mistake, so all of them show at once.</summary>
internal sealed partial class KsbParser
{
    /// <summary>Words that begin a statement or join its parts. They can't be names.</summary>
    public static readonly IReadOnlyList<string> StatementWords =
    [
        "ASM", "CONST", "DATA", "DIM", "ELSE", "END", "ENDIF", "FOR", "GOSUB", "GOTO", "IF", "INCLUDE", "LET", "NEXT", "ON", "POKE", "PRINT",
        "READ", "REM", "RESTORE", "RETURN", "STEP", "STOP", "SYS", "THEN", "TO", "WAIT", "WEND", "WHILE", "AS",
        "AT", "BACKGROUND", "BORDER", "DRAW", "MUSIC", "OFF", "SCROLL", "SHOW", "SOUND", "SPRITE", "VSYNC",
        "CLOSE", "CLR", "CMD", "DEF", "FN", "GET", "INPUT", "LOAD", "OPEN", "PART", "RASTER", "RUN", "SAVE",
    ];

    public static readonly IReadOnlyList<string> TypeWords = ["BYTE", "WORD", "INTEGER"];

    public static readonly IReadOnlyList<string> OperatorWords = ["AND", "OR", "NOT"];

    public static readonly IReadOnlyList<string> Functions =
    [
        "ABS", "ASC", "ATN", "CHR$", "COS", "EXP", "FLAGS", "FRE", "HIT", "HITBG", "INT", "JOY", "LEFT$", "LEN", "LOG", "MID$", "PEEK", "POS",
        "RANDOM", "RIGHT$", "RND", "SGN", "SIN", "SPC", "SQR", "STR$", "TAB", "TAN", "TILE", "VAL",
    ];

    /// <summary>V2 words that ASM blocks replace.</summary>
    private static readonly HashSet<string> NotYet = ["USR", "VERIFY"];

    /// <summary>V2 words that need the program to be there as BASIC while it runs.</summary>
    private static readonly HashSet<string> Never = ["LIST", "NEW", "CONT"];

    private static readonly HashSet<string> Reserved = [.. StatementWords, .. TypeWords, .. OperatorWords, .. Functions, .. NotYet, .. Never];

    private readonly KsbProgramText _text;
    private readonly List<Diagnostic> _diagnostics;
    private readonly KsbSource _source = new();
    private readonly Stack<Frame> _frames = new();
    private List<KsbToken> _tokens = [];
    private int _next;
    private int _line;
    private bool _wrongClose;

    private KsbParser(KsbProgramText text, List<Diagnostic> diagnostics)
    {
        _text = text;
        _diagnostics = diagnostics;
        _frames.Push(new Frame(null, _source.Statements));
    }

    private KsbToken Current => _tokens[_next];

    private bool AtEnd => Current.Kind == KsbTokenKind.End;

    private bool AtStatementEnd => AtEnd || Current.Is(":") || Current.Is("ELSE");

    public static KsbSource Parse(KsbProgramText text, List<Diagnostic> diagnostics)
    {
        var parser = new KsbParser(text, diagnostics);
        parser.FindSubs([.. text.Lines]);
        parser.Read([.. text.Lines]);
        return parser._source;
    }

    private void Read(string[] lines)
    {
        for (var n = 0; n < lines.Length; n++)
        {
            _line = n + 1;
            if (KsbProgramText.AsmLine().IsMatch(lines[n]))
            {
                var end = Array.FindIndex(lines, n + 1, l => KsbProgramText.EndAsmLine().IsMatch(l));
                var span = LineSpan(lines[n]);
                if (end < 0)
                {
                    Error("This ASM block has no END ASM.", span);
                    break;
                }

                Add(new KsbAsm(span, n + 2, lines[(n + 1)..end]));
                n = end;
                continue;
            }

            _tokens = KsbLexer.Read(lines[n], (message, from, to) => Error(message, new KsbSpan(_line, from, to)));
            _next = 0;
            try
            {
                ReadLine();
            }
            catch (KsbSyntaxException ex)
            {
                Error(ex.Message, ex.Span);
            }

            CloseOneLineIfs();
        }

        // A block that was closed in the wrong way has been reported already.
        while (_frames.Count > 1 && !_wrongClose)
        {
            Error($"This {_frames.Peek().Name} has no {_frames.Peek().Closer}.", _frames.Peek().Statement!.Span);
            _frames.Pop();
        }
    }

    private void ReadLine()
    {
        if (Current.Kind == KsbTokenKind.Number)
        {
            Add(new KsbLabel(SpanOf(Current), Current.Text));
            _next++;
        }

        if (Current.Kind == KsbTokenKind.Word && _tokens[_next + 1].Is(":") && !Reserved.Contains(Current.Text) && !_subs.Contains(Current.Text))
        {
            CheckName(Current, "A label");
            Add(new KsbLabel(SpanOf(Current), Current.Text));
            _next += 2;
        }

        while (!AtEnd)
        {
            if (Current.Is(":"))
            {
                _next++;
                continue;
            }

            ReadStatement();
            if (!AtEnd && !Current.Is(":") && !Current.Is("ELSE") && !_afterThen)
            {
                throw new KsbSyntaxException($"I didn't expect {Describe(Current)} here.", SpanOf(Current));
            }

            _afterThen = false;
        }
    }

    // After THEN and ELSE the next statement follows without a colon.
    private bool _afterThen;

    private void ReadStatement()
    {
        var token = Current;
        var span = SpanOf(token);
        if (token.Is("?"))
        {
            _next++;
            ReadPrint(span);
            return;
        }

        if (token.Kind != KsbTokenKind.Word)
        {
            throw new KsbSyntaxException($"A statement can't begin with {Describe(token)}.", span);
        }

        _next++;
        if (ReadFreeStatement(token, span))
        {
            return;
        }

        switch (token.Text)
        {
            case "LET":
                ReadAssignment();
                break;
            case "DIM":
                ReadDim();
                break;
            case "INCLUDE":
                // The lines that are right have been replaced by the file already.
                throw new KsbSyntaxException("INCLUDE needs a line of its own, with the name of a file in quotes, such as INCLUDE \"enemies.ksb\".", span);
            case "CONST":
                do
                {
                    var name = ReadName("a name for the constant");
                    Expect("=");
                    _source.Constants.Add(new KsbConstant(SpanOf(name), name.Text, ReadExpression()));
                }
                while (Accept(","));
                break;
            case "PART":
                var part = ReadName("a name for the part");
                if (AtEnd)
                {
                    ReadPartCode(span, part);
                    break;
                }

                Expect("=");
                _source.Parts.Add(new KsbPart(new KsbTarget(SpanOf(part), part.Text), ReadList(ReadPartAsset)));
                break;
            case "IF":
                ReadIf(span, chained: false);
                break;
            case "ELSE":
                ReadElse(span);
                break;
            case "ENDIF":
                CloseIf(span);
                break;
            case "END" when Accept("IF"):
                CloseIf(span with { EndColumn = _tokens[_next - 1].EndColumn });
                break;
            case "END" when Accept("PART"):
                var here = span with { EndColumn = _tokens[_next - 1].EndColumn };
                if (_frames.Peek().Statement is not KsbPartCode)
                {
                    throw new KsbSyntaxException(CloseMessage("END PART", "PART"), here);
                }

                _frames.Pop();
                break;
            case "END" when Accept("SUB"):
                CloseSub(span with { EndColumn = _tokens[_next - 1].EndColumn });
                break;
            case "END" when Accept("SELECT"):
                CloseSelect(span with { EndColumn = _tokens[_next - 1].EndColumn });
                break;
            case "END" when Current.Is("ASM"):
                throw new KsbSyntaxException("END ASM without ASM. ASM and END ASM each need a line of their own.", span);
            case "END":
            case "STOP":
                Add(new KsbEnd(span));
                break;
            case "CLR":
            case "RUN":
                Add(new KsbClear(span, token.Text == "RUN"));
                break;
            case "INPUT":
                ReadInput(span);
                break;
            case "GET":
                var from = ReadFile();
                Add(new KsbGet(span, from, ReadList(ReadVariable)));
                break;
            case "OPEN":
                var parts = ReadList(ReadExpression);
                Add(parts.Count <= 4 ? new KsbOpen(span, parts[0], parts.ElementAtOrDefault(1), parts.ElementAtOrDefault(2), parts.ElementAtOrDefault(3))
                    : throw new KsbSyntaxException("OPEN takes a file number, a device, a channel and a name.", span));
                break;
            case "CLOSE":
                Add(new KsbClose(span, ReadExpression()));
                break;
            case "CMD":
                var output = ReadExpression();
                Accept(",");
                _source.HasCmd = true;
                ReadPrint(span, output, staysOpen: true);
                break;
            case "LOAD" when Accept("PART"):
                Add(new KsbLoadPart(span, ReadAssetName("the name of a part")));
                break;
            case "LOAD" or "SAVE" when Accept("GAME"):
                Add(new KsbSaveGame(span with { EndColumn = _tokens[_next - 1].EndColumn }, token.Text == "LOAD", ReadList(ReadSaved)));
                break;
            case "LOAD":
                var loaded = ReadList(ReadExpression);
                Add(loaded.Count <= 3 ? new KsbLoad(span, loaded[0], loaded.ElementAtOrDefault(1), loaded.ElementAtOrDefault(2))
                    : throw new KsbSyntaxException("LOAD takes a name, a device, and 1 to load data to its own address.", span));
                break;
            case "SAVE":
                var saved = ReadList(ReadExpression);
                Add(saved.Count == 4 ? new KsbSave(span, saved[0], saved[1], saved[2], saved[3])
                    : throw new KsbSyntaxException("In a .ksb file SAVE writes memory: SAVE name, device, first address, last address.", span));
                break;
            case "DEF":
                ReadDefine(span);
                break;
            case "ASM":
                throw new KsbSyntaxException("ASM needs a line of its own. The assembly code goes on the lines below it, up to END ASM.", span);
            case "FOR":
                ReadFor(span);
                break;
            case "NEXT":
                ReadNext(span);
                break;
            case "WHILE":
                var loop = new KsbWhile(span, ReadExpression(), []);
                Add(loop);
                _frames.Push(new Frame(loop, loop.Body));
                break;
            case "WEND":
                var top = _frames.Peek();
                if (top.Statement is not KsbWhile open)
                {
                    throw new KsbSyntaxException(CloseMessage("WEND", "WHILE"), span);
                }

                open.WendSpan = span;
                _frames.Pop();
                break;
            case "GOTO":
            case "GOSUB":
                Add(new KsbJump(span, ReadTarget(), token.Text == "GOSUB"));
                break;
            case "ON":
                ReadOn(span);
                break;
            case "RETURN":
                Add(new KsbReturn(span));
                break;
            case "POKE":
                var address = ReadExpression();
                Expect(",");
                Add(new KsbPoke(span, address, ReadExpression()));
                break;
            case "SPRITE":
                ReadSprite(span);
                break;
            case "MOUSE" when Current.Kind == KsbTokenKind.Word:
                ReadMouse(span);
                break;
            case "SHOW":
                Add(new KsbShow(span, ReadAssetName("the name of a screen or bitmap"), Accept(",") ? ReadExpression() : null));
                break;
            case "PATCH" when Current.Kind == KsbTokenKind.Word:
                var patch = ReadAssetName("the name of a bitmap");
                Expect(",");
                var area = ReadList(ReadExpression);
                Add(area.Count == 4 ? new KsbPatch(span, patch, area)
                    : throw new KsbSyntaxException($"PATCH takes four numbers after the name, a column, a row, a width and a height, not {area.Count}.", span));
                break;
            case "STREAM" when Current.Kind == KsbTokenKind.Word:
                _source.Streams.AddRange(ReadList(() => ReadAssetName("the name of a sprite sheet")));
                break;
            case "DRAW":
                Add(new KsbDraw(span, ReadAssetName("the name of a map"), Accept(",") ? ReadExpression() : null));
                break;
            case "SCROLL":
                Add(new KsbScrollTo(span, ReadExpression(), Accept(",") ? ReadExpression() : null));
                break;
            case "TILE":
                Expect("(");
                var tilePlace = ReadList(ReadExpression);
                Expect(")");
                Expect("=");
                Add(tilePlace.Count == 2 ? new KsbPutTile(span, tilePlace[0], tilePlace[1], ReadExpression())
                    : throw new KsbSyntaxException($"TILE takes two values, a column and a row, not {tilePlace.Count}.", span));
                break;
            case "MUSIC":
                Add(new KsbMusic(span, Accept("OFF") ? null : ReadAssetName("the name of a tune, or OFF")));
                break;
            case "SOUND":
                Add(new KsbSound(span, ReadAssetName("the name of a sound effect"), Accept("ON") ? true : Accept("OFF") ? false : null));
                break;
            case "VSYNC":
                Add(new KsbVsync(span));
                break;
            case "BORDER":
                Add(new KsbColor(span, true, [ReadExpression()]));
                break;
            case "BACKGROUND":
                var colors = ReadList(ReadExpression);
                Add(colors.Count <= 4 ? new KsbColor(span, false, colors)
                    : throw new KsbSyntaxException($"BACKGROUND takes up to 4 colors, not {colors.Count}.", span));
                break;
            case "PRINT":
                ReadPrint(span);
                break;
            case "DATA":
                Add(new KsbData(span, ReadList(ReadDataItem)));
                break;
            case "READ":
                Add(new KsbRead(span, ReadList(ReadVariable)));
                break;
            case "RESTORE":
                Add(new KsbRestore(span, AtStatementEnd ? null : ReadTarget()));
                break;
            case "SYS":
                Add(new KsbSys(span, ReadExpression()));
                break;
            case "WAIT":
                var place = ReadExpression();
                Expect(",");
                var mask = ReadExpression();
                Add(new KsbWait(span, place, mask, Accept(",") ? ReadExpression() : null));
                break;
            default:
                if (Reserved.Contains(token.Text))
                {
                    throw Unusable(token);
                }

                if (!Current.Is("=") && !Current.Is("("))
                {
                    throw new KsbSyntaxException($"{token.Text} is not a command. To give it a value, write {token.Text} = ... To jump to it, write GOTO {token.Text}.", span);
                }

                _next--;
                ReadAssignment();
                break;
        }
    }

    private void ReadAssignment()
    {
        var start = SpanOf(Current);
        var target = ReadVariable();
        Expect("=");
        Add(new KsbAssign(start, target, ReadExpression()));
    }

    private void ReadDim()
    {
        // A type also counts for the names before it that have none: DIM X, Y AS BYTE.
        var waiting = new List<(KsbToken Name, IReadOnlyList<KsbExpression>? Sizes)>();
        do
        {
            if (Accept("SPRITE"))
            {
                Expect("(");
                _source.LastSprite = ReadExpression();
                Expect(")");
                continue;
            }

            var name = ReadName("a variable name");
            IReadOnlyList<KsbExpression>? sizes = null;
            if (Accept("("))
            {
                sizes = ReadList(ReadExpression);
                Expect(")");
            }

            waiting.Add((name, sizes));
            if (Accept("AS"))
            {
                Declare(waiting, ReadType());
            }
        }
        while (Accept(","));
        if (waiting.Count > 0)
        {
            Declare(waiting, null);
        }
    }

    private void Declare(List<(KsbToken Name, IReadOnlyList<KsbExpression>? Sizes)> names, KsbType? type)
    {
        // DIM A$, X AS BYTE only gives X the type, because A$ has one.
        var single = names.Count == 1;
        _source.Declarations.AddRange(names.Select(n => new KsbDeclaration(SpanOf(n.Name), n.Name.Text, n.Sizes, n.Name.Text.EndsWith('$') && !single ? null : type)));
        names.Clear();
    }

    private void ReadIf(KsbSpan span, bool chained)
    {
        var condition = ReadExpression();
        var statement = new KsbIf(span, condition, []);
        if (Current.Is("GOTO"))
        {
            _afterThen = true;
        }
        else
        {
            Expect("THEN");
        }

        Add(statement);
        _frames.Push(new Frame(statement, statement.Then) { OneLine = !AtEnd && !chained, Chained = chained });
        if (Current.Kind == KsbTokenKind.Number)
        {
            Add(new KsbJump(SpanOf(Current), ReadTarget(), false));
        }
        else
        {
            _afterThen = true;
        }
    }

    private void ReadElse(KsbSpan span)
    {
        // An ELSE after an IF that has one already belongs to the IF outside it.
        while (_frames.Peek() is { OneLine: true, Statement: KsbIf { Else: not null } })
        {
            _frames.Pop();
        }

        var frame = _frames.Peek();
        if (frame.Statement is not KsbIf { Else: null } statement)
        {
            throw new KsbSyntaxException(frame.Statement is KsbIf ? "This IF has an ELSE already." : CloseMessage("ELSE", "IF"), span);
        }

        statement.Else = [];
        frame.Body = statement.Else;
        if (!frame.OneLine && Current.Is("IF"))
        {
            var inner = SpanOf(Current);
            _next++;
            ReadIf(inner, chained: true);
            return;
        }

        if (Current.Kind == KsbTokenKind.Number)
        {
            Add(new KsbJump(SpanOf(Current), ReadTarget(), false));
        }

        _afterThen = true;
    }

    private void CloseIf(KsbSpan span)
    {
        if (_frames.Peek().Statement is not KsbIf || _frames.Peek().OneLine)
        {
            throw new KsbSyntaxException(CloseMessage("END IF", "IF"), span);
        }

        while (_frames.Pop().Chained)
        {
        }
    }

    private void ReadPartCode(KsbSpan span, KsbToken name)
    {
        if (_frames.Peek().Statement is { } outer)
        {
            throw new KsbSyntaxException(outer is KsbSub ? "A SUB can be inside a PART, but a PART can't be inside a SUB." : outer is KsbPartCode ? $"The PART on {_text.Describe(outer.Span.Line, _line)} needs its END PART first." : $"The code of a part can't be inside a {_frames.Peek().Name}.", span);
        }

        var code = new KsbPartCode(span, new KsbTarget(SpanOf(name), name.Text), []);
        Add(code);
        _frames.Push(new Frame(code, code.Body));
    }

    private void CloseOneLineIfs()
    {
        _afterThen = false;
        while (_frames.Any(f => f.OneLine))
        {
            var frame = _frames.Pop();
            if (frame.Statement is not KsbIf)
            {
                Error($"This {frame.Name} is inside a one-line IF, so its {frame.Closer} has to be on the same line.", frame.Statement!.Span);
            }
        }
    }

    private void ReadFor(KsbSpan span)
    {
        var name = ReadName("a variable");
        Expect("=");
        var first = ReadExpression();
        Expect("TO");
        var last = ReadExpression();
        var step = Accept("STEP") ? ReadExpression() : null;
        var loop = new KsbFor(span, new KsbName(SpanOf(name), name.Text), first, last, step, []);
        Add(loop);
        _frames.Push(new Frame(loop, loop.Body));
    }

    private void ReadNext(KsbSpan span)
    {
        do
        {
            var name = AtStatementEnd ? (KsbToken?)null : ReadName("a variable");
            if (_frames.Peek().Statement is not KsbFor loop)
            {
                throw new KsbSyntaxException(CloseMessage("NEXT", "FOR"), span);
            }

            if (name is { } n && n.Text != loop.Variable.Name)
            {
                _wrongClose = true;
                throw new KsbSyntaxException($"The innermost open loop is FOR {loop.Variable.Name}, so this has to be NEXT {loop.Variable.Name}.", SpanOf(n));
            }

            loop.NextSpan = span;
            _frames.Pop();
        }
        while (Accept(","));
    }

    /// <summary>Why a closing word does not fit: something else is open, or nothing is.</summary>
    private string CloseMessage(string word, string opener)
    {
        var top = _frames.Peek();
        _wrongClose = true;
        return top.Statement is null || !_frames.Any(f => f.Name == opener)
            ? $"{word} without {opener}."
            : top.OneLine ? $"This {word} is inside a one-line IF, but its {opener} is outside. Use IF ... END IF around the whole loop, or GOTO."
            : $"The {top.Name} on {_text.Describe(top.Statement.Span.Line, _line)} needs its {top.Closer} before this {word}.";
    }

    private void ReadOn(KsbSpan span)
    {
        if (Accept("RASTER"))
        {
            ReadRaster(span);
            return;
        }

        var value = ReadExpression();
        var subroutine = Current.Is("GOSUB");
        if (!subroutine && !Current.Is("GOTO"))
        {
            throw new KsbSyntaxException("ON needs GOTO or GOSUB after the number.", SpanOf(Current));
        }

        _next++;
        Add(new KsbOn(span, value, ReadList(ReadTarget), subroutine));
    }

    private void ReadRaster(KsbSpan span)
    {
        if (Accept("OFF"))
        {
            Add(new KsbRaster(span, null, AtStatementEnd ? null : ReadTarget()));
            return;
        }

        var line = ReadExpression();
        if (!Accept("GOSUB"))
        {
            throw new KsbSyntaxException("ON RASTER needs GOSUB after the line, such as ON RASTER 100 GOSUB BARS.", SpanOf(Current));
        }

        Add(new KsbRaster(span, line, ReadTarget()));
    }

    private void ReadSprite(KsbSpan span)
    {
        if (Accept("OFF"))
        {
            Add(new KsbSpriteOff(span, null));
            return;
        }

        if (IsSpriteColors())
        {
            _next++;
            var first = ReadExpression();
            if (!Accept(","))
            {
                throw new KsbSyntaxException("SPRITE COLORS takes the two colors that multicolor sprites share, such as SPRITE COLORS 2, 7.", SpanOf(Current));
            }

            Add(new KsbSpriteColors(span, first, ReadExpression()));
            return;
        }

        var number = ReadExpression();
        if (Accept("OFF"))
        {
            Add(new KsbSpriteOff(span, number));
            return;
        }

        if (Accept("COLOR"))
        {
            Add(new KsbSpriteColor(span, number, Accept("OFF") ? null : ReadExpression()));
            return;
        }

        if (Accept("SIZE"))
        {
            var width = ReadExpression();
            if (!Accept(","))
            {
                throw new KsbSyntaxException("SIZE takes a width and a height, each 1 or 2, such as SPRITE 0 SIZE 2, 1.", SpanOf(Current));
            }

            Add(new KsbSpriteSize(span, number, width, ReadExpression()));
            return;
        }

        if (Accept("BEHIND"))
        {
            var on = Accept("ON");
            if (!on && !Accept("OFF"))
            {
                throw new KsbSyntaxException("After BEHIND comes ON or OFF, such as SPRITE 0 BEHIND ON.", SpanOf(Current));
            }

            Add(new KsbSpriteBehind(span, number, on));
            return;
        }

        Expect(",");
        var picture = ReadAssetName("a sprite, such as SPRITES.SHIP");
        KsbExpression? frame = null;
        if (Accept("("))
        {
            frame = ReadExpression();
            Expect(")");
        }

        Expect(",");
        var x = ReadExpression();
        Expect(",");
        Add(new KsbSprite(span, number, picture, frame, x, ReadExpression()));
    }

    /// <summary>MOUSE ON, OFF, AT or LIMIT. MOUSE and LIMIT aren't reserved, so they can also be variables.</summary>
    private void ReadMouse(KsbSpan span)
    {
        if (Accept("ON"))
        {
            Add(new KsbMouse(span, !AtStatementEnd ? ReadExpression()
                : throw new KsbSyntaxException("MOUSE ON takes the port of the mouse, such as MOUSE ON 1.", SpanOf(Current))));
        }
        else if (Accept("OFF"))
        {
            Add(new KsbMouse(span, null));
        }
        else if (Accept("AT"))
        {
            var place = ReadList(ReadExpression);
            Add(place.Count == 2 ? new KsbMouseAt(span, place[0], place[1])
                : throw new KsbSyntaxException($"MOUSE AT takes two values, x and y, not {place.Count}.", span));
        }
        else if (Accept("LIMIT"))
        {
            var places = ReadList(ReadExpression);
            Add(places.Count == 4 ? new KsbMouseLimit(span, places)
                : throw new KsbSyntaxException($"MOUSE LIMIT takes four values, left, top, right and bottom, not {places.Count}.", span));
        }
        else
        {
            throw new KsbSyntaxException("After MOUSE comes ON, OFF, AT or LIMIT, such as MOUSE ON 1.", SpanOf(Current));
        }
    }

    /// <summary>
    /// Whether SPRITE COLORS sets colors. The word isn't reserved, so it can also be a variable with the number of a sprite:
    /// SPRITE COLORS, SHEET.SHIP, X, Y or SPRITE COLORS OFF.
    /// </summary>
    private bool IsSpriteColors()
    {
        if (!Current.Is("COLORS") || _tokens[_next + 1] is { Kind: KsbTokenKind.Symbol, Text: not ("(" or "-") })
        {
            return false;
        }

        var after = _tokens[_next + 1];
        if (after.Kind == KsbTokenKind.Number)
        {
            return true;
        }

        var (depth, commas) = (0, 0);
        foreach (var token in _tokens.Skip(_next + 1).TakeWhile(t => t.Kind != KsbTokenKind.End && !t.Is(":") && !t.Is("ELSE")))
        {
            depth += token.Is("(") ? 1 : token.Is(")") ? -1 : 0;
            commas += depth == 0 && token.Is(",") ? 1 : 0;
        }

        return commas == 1;
    }

    /// <summary>An asset's name. It can be a word that means something else elsewhere.</summary>
    private KsbTarget ReadAssetName(string what)
    {
        var token = Current;
        if (token.Kind != KsbTokenKind.Word)
        {
            throw new KsbSyntaxException($"I expected {what} here.", SpanOf(token));
        }

        _next++;
        return new KsbTarget(SpanOf(token), token.Text);
    }

    /// <summary>The name of an asset, or the beginning of some with an asterisk behind it.</summary>
    private KsbTarget ReadPartAsset()
    {
        var name = ReadAssetName("the name of an asset");
        return Accept("*") ? new KsbTarget(name.Span with { EndColumn = _tokens[_next - 1].EndColumn }, name.Name + "*") : name;
    }

    /// <summary>A lone word can be any word, because it may stand for itself.</summary>
    private KsbExpression ReadDataItem()
    {
        var token = Current;
        if (token.Kind == KsbTokenKind.Word && _tokens[_next + 1] is { Kind: KsbTokenKind.End } or { Kind: KsbTokenKind.Symbol, Text: "," or ":" })
        {
            _next++;
            return new KsbName(SpanOf(token), token.Text);
        }

        return ReadExpression();
    }

    /// <summary>The number and comma after the # of PRINT#, INPUT# and GET#, or null when there is no #.</summary>
    private KsbExpression? ReadFile()
    {
        if (!Accept("#"))
        {
            return null;
        }

        var file = ReadExpression();
        Expect(",");
        return file;
    }

    private void ReadInput(KsbSpan span)
    {
        var file = ReadFile();
        KsbText? prompt = null;
        if (file is null && Current.Kind == KsbTokenKind.Text)
        {
            prompt = new KsbText(SpanOf(Current), Current.Bytes!);
            _next++;
            Expect(";");
        }

        Add(new KsbInput(span, file, prompt, ReadList(ReadVariable)));
    }

    private void ReadDefine(KsbSpan span)
    {
        var name = ReadFunctionName();
        Expect("(");
        var parameter = ReadName("the variable that stands for the value");
        Expect(")");
        Expect("=");
        var define = new KsbDefine(span, name, new KsbTarget(SpanOf(parameter), parameter.Text), ReadExpression());
        _source.Functions.Add(define);
        Add(define);
    }

    /// <summary>The name of a function, written FNA or FN A.</summary>
    private KsbTarget ReadFunctionName()
    {
        var token = Current;
        if (Accept("FN"))
        {
            var name = ReadName("the name of the function");
            return new KsbTarget(SpanTo(token), name.Text);
        }

        if (!IsFunctionName(token))
        {
            throw new KsbSyntaxException("After DEF comes FN and a name, such as DEF FNA(X) = X * 2.", SpanOf(token));
        }

        _next++;
        return new KsbTarget(SpanOf(token), token.Text[2..]);
    }

    private static bool IsFunctionName(KsbToken token) =>
        token.Kind == KsbTokenKind.Word && token.Text.Length > 2 && token.Text.StartsWith("FN", StringComparison.Ordinal) && !token.Text.EndsWith('$') && !token.Text.EndsWith('%');

    private void ReadPrint(KsbSpan span, KsbExpression? file = null, bool staysOpen = false)
    {
        if (file is null && IsWrap())
        {
            _next++;
            ReadPrintWrap(span);
            return;
        }

        (KsbExpression, KsbExpression)? at = null;
        var newLine = true;
        if (file is null && Accept("#"))
        {
            file = ReadExpression();
            Accept(",");
        }

        if (Accept("AT"))
        {
            var column = ReadExpression();
            Expect(",");
            at = (column, ReadExpression());
            if (!AtStatementEnd && !Current.Is(";"))
            {
                throw new KsbSyntaxException("After PRINT AT column, row comes a semicolon.", SpanOf(Current));
            }

            // PRINT AT 10, 5; only moves the cursor.
            newLine = !Accept(";");
        }

        var items = new List<KsbExpression?>();
        while (!AtStatementEnd)
        {
            if (Accept(";"))
            {
                newLine = false;
            }
            else if (Accept(","))
            {
                items.Add(null);
                newLine = false;
            }
            else
            {
                var item = ReadExpression();
                items.Add(item);

                // TAB and SPC keep the line open, as in V2.
                newLine = item is not KsbCall { Name: "TAB" or "SPC" };
            }
        }

        Add(new KsbPrint(span, items, newLine, at) { File = file, StaysOpen = staysOpen });
    }

    private KsbTarget ReadTarget()
    {
        var token = Current;
        if (token.Kind != KsbTokenKind.Number && (token.Kind != KsbTokenKind.Word || Reserved.Contains(token.Text)))
        {
            throw new KsbSyntaxException("A label or a line number has to follow.", SpanOf(token));
        }

        if (_subs.Contains(token.Text))
        {
            throw new KsbSyntaxException($"{token.Text} is a SUB. To call it, write only its name, with the values behind it.", SpanOf(token));
        }

        _next++;
        return new KsbTarget(SpanOf(token), token.Text);
    }

    private KsbExpression ReadVariable()
    {
        var name = ReadName("a variable");
        if (!Accept("("))
        {
            return new KsbName(SpanOf(name), name.Text);
        }

        var indexes = ReadList(ReadExpression);
        Expect(")");
        return new KsbCall(SpanTo(name), name.Text, indexes);
    }

    /// <summary>A variable, or an array with empty parentheses.</summary>
    private (KsbTarget Name, bool IsArray) ReadSaved()
    {
        var name = ReadName("a variable");
        var isArray = Accept("(");
        if (isArray && !Accept(")"))
        {
            throw new KsbSyntaxException($"A saved game has whole arrays. Write {name.Text}().", SpanOf(Current));
        }

        return (new KsbTarget(SpanTo(name), name.Text), isArray);
    }

    private KsbToken ReadName(string what)
    {
        var token = Current;
        if (token.Kind != KsbTokenKind.Word)
        {
            throw new KsbSyntaxException($"I expected {what} here.", SpanOf(token));
        }

        if (Reserved.Contains(token.Text))
        {
            throw NotYet.Contains(token.Text) || Never.Contains(token.Text)
                ? Unusable(token)
                : new KsbSyntaxException($"{token.Text} is a BASIC word, so it can't be a name.", SpanOf(token));
        }

        if (_subs.Contains(token.Text))
        {
            throw new KsbSyntaxException(IsSubMessage(token.Text), SpanOf(token));
        }

        CheckName(token, "A name");
        _next++;
        return token;
    }

    private void CheckName(KsbToken token, string what)
    {
        if (token.Text.Contains('.', StringComparison.Ordinal))
        {
            throw new KsbSyntaxException($"{token.Text} looks like the name of an asset. Those only work in commands such as SPRITE. Other names can't have a dot.", SpanOf(token));
        }

        if (what == "A label" && token.Text[^1] is '%' or '$')
        {
            throw new KsbSyntaxException($"A label can't end with {token.Text[^1]}.", SpanOf(token));
        }
    }

    private List<T> ReadList<T>(Func<T> read)
    {
        var list = new List<T> { read() };
        while (Accept(","))
        {
            list.Add(read());
        }

        return list;
    }

    // ----- Expressions, from the loosest operator to the tightest, as in V2 -----

    private KsbExpression ReadExpression() => ReadOperators(0);

    private static readonly string[][] Levels = [["OR"], ["AND"], ["NOT"], ["=", "<", ">", "<=", ">=", "<>"], ["+", "-"], ["*", "/"]];

    private KsbExpression ReadOperators(int level)
    {
        if (level == Levels.Length)
        {
            return ReadSign();
        }

        if (Levels[level][0] == "NOT")
        {
            var not = Current;
            if (!Accept("NOT"))
            {
                return ReadOperators(level + 1);
            }

            var operand = ReadOperators(level);
            return new KsbUnary(SpanTo(not), "NOT", operand);
        }

        var first = Current;
        var left = ReadOperators(level + 1);
        while (Array.Find(Levels[level], Current.Is) is { } op)
        {
            _next++;
            var right = Current.Is("NOT") ? ReadOperators(2) : ReadOperators(level + 1);
            left = new KsbBinary(SpanTo(first), op, left, right);
        }

        return left;
    }

    private KsbExpression ReadSign()
    {
        var sign = Current;
        if (Accept("-"))
        {
            var operand = ReadSign();
            return new KsbUnary(SpanTo(sign), "-", operand);
        }

        if (Accept("+"))
        {
            return ReadSign();
        }

        var left = ReadOperand();
        while (Accept("^"))
        {
            var right = Current.Is("-") || Current.Is("+") ? ReadSign() : ReadOperand();
            left = new KsbBinary(SpanTo(sign), "^", left, right);
        }

        return left;
    }

    private KsbExpression ReadOperand()
    {
        var token = Current;
        if (token.Kind == KsbTokenKind.Number)
        {
            _next++;
            return new KsbNumber(SpanOf(token), token.Value, token.IsDecimal);
        }

        if (token.Kind == KsbTokenKind.Text)
        {
            _next++;
            return new KsbText(SpanOf(token), token.Bytes!);
        }

        if (Accept("("))
        {
            var inner = ReadExpression();
            Expect(")");
            return inner;
        }

        if (token.Kind == KsbTokenKind.Word && Functions.Contains(token.Text))
        {
            _next++;
            Expect("(");
            var arguments = ReadList(ReadExpression);
            Expect(")");
            if (token.Text == "HIT" && arguments.Count is 1 or 2)
            {
                _source.Hits = (_source.Hits.One || arguments.Count == 1, _source.Hits.Two || arguments.Count == 2);
                return new KsbCall(SpanTo(token), token.Text, arguments);
            }

            var count = token.Text is "FLAGS" or "TILE" or "JOY" or "LEFT$" or "RIGHT$" or "MID$" ? 2 : 1;
            return arguments.Count == count || (token.Text == "MID$" && arguments.Count == 3) ? new KsbCall(SpanTo(token), token.Text, arguments)
                : throw new KsbSyntaxException($"{token.Text} takes {(count == 1 ? "one value" : "two values")}, not {arguments.Count}.", SpanTo(token));
        }

        if (ReadKey() is { } key)
        {
            return key;
        }

        if (token.Is("FN") || (IsFunctionName(token) && _tokens[_next + 1].Is("(")))
        {
            var name = ReadFunctionName();
            Expect("(");
            var argument = ReadExpression();
            Expect(")");
            return new KsbCall(SpanTo(token), "FN " + name.Name, [argument]);
        }

        return token.Kind == KsbTokenKind.Word
            ? ReadVariable()
            : throw new KsbSyntaxException(token.Kind == KsbTokenKind.End ? "Something is missing at the end of this line." : $"I expected a number, text or a variable instead of {Describe(token)}.", SpanOf(token));
    }

    // ----- Helpers -----

    private bool Accept(string text)
    {
        if (!Current.Is(text))
        {
            return false;
        }

        _next++;
        return true;
    }

    private void Expect(string text)
    {
        if (!Accept(text))
        {
            throw new KsbSyntaxException(AtEnd ? $"{text} is missing at the end of this line." : $"I expected {text} instead of {Describe(Current)}.", SpanOf(Current));
        }
    }

    private static KsbSyntaxException Unusable(KsbToken token, KsbSpan span) => new(
        Never.Contains(token.Text) ? $"{token.Text} can't work in a .ksb file, because the program is machine code when it runs. Use a .bas file for it."
        : NotYet.Contains(token.Text) ? $"{token.Text} doesn't work in .ksb files. {(token.Text == "USR" ? "Use SYS or an ASM block instead." : "Compare the memory in a loop instead.")}"
        : $"I didn't expect {token.Text} here.", span);

    private KsbSyntaxException Unusable(KsbToken token) => Unusable(token, SpanOf(token));

    private static string Describe(KsbToken token) => token.Kind switch
    {
        KsbTokenKind.End => "the end of the line",
        KsbTokenKind.Text => "text",
        _ => $"'{token.Text}'",
    };

    private KsbSpan SpanOf(KsbToken token) => new(_line, token.Column, Math.Max(token.EndColumn, token.Column + 1));

    private KsbSpan SpanTo(KsbToken first) => new(_line, first.Column, _tokens[_next - 1].EndColumn);

    private KsbSpan LineSpan(string line) => new(_line, line.Length - line.TrimStart().Length + 1, line.Length + 1);

    private void Add(KsbStatement statement)
    {
        if (_frames.Peek() is { Statement: KsbSelect { Cases.Count: 0 } })
        {
            throw new KsbSyntaxException("After SELECT CASE comes the first CASE.", statement.Span);
        }

        _frames.Peek().Body.Add(statement);
    }

    private void Error(string message, KsbSpan span) =>
        _diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, message, _text.FileOf(span.Line), span.Line, span.Column, span.Line, span.EndColumn));

    /// <summary>An open block: the statement and the list its statements go into.</summary>
    private sealed class Frame(KsbStatement? statement, List<KsbStatement> body)
    {
        public KsbStatement? Statement { get; } = statement;

        public List<KsbStatement> Body { get; set; } = body;

        /// <summary>True for IF ... THEN with something after it, which ends with its line.</summary>
        public bool OneLine { get; init; }

        /// <summary>True for the IF of an ELSE IF, which shares the END IF of the IF before it.</summary>
        public bool Chained { get; init; }

        public string Name => Statement switch
        {
            KsbIf => "IF",
            KsbFor => "FOR",
            KsbWhile => "WHILE",
            KsbPartCode => "PART",
            KsbSub => "SUB",
            KsbSelect => "SELECT CASE",
            _ => string.Empty,
        };

        public string Closer => Statement switch
        {
            KsbIf => "END IF",
            KsbFor => "NEXT",
            KsbPartCode => "END PART",
            KsbSub => "END SUB",
            KsbSelect => "END SELECT",
            _ => "WEND",
        };
    }
}

internal sealed class KsbSyntaxException(string message, KsbSpan span) : Exception(message)
{
    public KsbSpan Span { get; } = span;
}
