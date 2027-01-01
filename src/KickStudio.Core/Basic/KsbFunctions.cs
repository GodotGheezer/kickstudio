namespace KickStudio.Core.Basic;

/// <summary>A function made with DEF FN.</summary>
internal sealed class KsbFunctionDefinition(KsbDefine source, string label)
{
    public KsbDefine Source { get; } = source;

    public string Label { get; } = label;

    /// <summary>Holds the value the function gets.</summary>
    public KsbVariable? Parameter { get; set; }

    /// <summary>The formula, once something has looked at it.</summary>
    public KsbValue? Body { get; set; }

    public bool IsUsed { get; set; }

    /// <summary>True while the formula is being read, to notice one that uses itself.</summary>
    public bool IsOpen { get; set; }
}

/// <summary>V2's functions, decimal math, text and DEF FN.</summary>
internal sealed partial class KsbNames
{
    /// <summary>The functions that the C64's ROM works out, and how to do it for a fixed number.</summary>
    private static readonly Dictionary<string, Func<double, double>> Calculations = new(StringComparer.Ordinal)
    {
        ["ATN"] = Math.Atan,
        ["COS"] = Math.Cos,
        ["EXP"] = Math.Exp,
        ["LOG"] = Math.Log,
        ["SIN"] = Math.Sin,
        ["SQR"] = Math.Sqrt,
        ["TAN"] = Math.Tan,
    };

    /// <summary>The functions of DEF FN that the program uses.</summary>
    public IEnumerable<KsbFunctionDefinition> UsedFunctions => _functions.Values.Where(f => f.IsUsed);

    /// <summary>Looks for mistakes in the functions that nothing uses.</summary>
    public void CheckFunctions()
    {
        foreach (var function in _functions.Values)
        {
            BindBody(function);
        }
    }

    /// <summary>Code that works a number out and then calls a routine for it.</summary>
    private static Action<KsbGenerator> Calculate(KsbValue argument, string routine) => g =>
    {
        g.Number(argument);
        g.Add($"jsr {g.Use(routine)}");
    };

    private KsbValue BindFunction(KsbCall call)
    {
        var span = call.Arguments[0].Span;
        var argument = Bind(call.Arguments[0]);
        if (argument == Unknowable)
        {
            return Unknowable;
        }

        if (Calculations.TryGetValue(call.Name, out var calculate))
        {
            var number = Decimal(argument, span);
            if (number is not KsbDecimalConstant c)
            {
                return new KsbDecimalRoutine([number], Calculate(number, "rt_num_" + call.Name.ToLowerInvariant()));
            }

            if (call.Name switch { "SQR" => c.Value < 0, "LOG" => c.Value <= 0, _ => false })
            {
                Error($"{call.Name} needs a number {(call.Name == "LOG" ? "above" : "of")} zero{(call.Name == "LOG" ? string.Empty : " or more")}.", span);
                return Unknowable;
            }

            var result = FromConstant(calculate(c.Value), call.Span);
            return result == Unknowable ? result : Decimal(result, call.Span);
        }

        switch (call.Name)
        {
            case "PEEK":
                var address = Whole(argument, span);
                CheckAddress(address, span);
                return new KsbPeekValue(address);
            case "INT" when argument.Kind == KsbKind.Whole:
                return argument;
            case "INT":
                return argument is KsbDecimalConstant i ? FromConstant(Math.Floor(i.Value), call.Span)
                    : new KsbDecimalRoutine([Decimal(argument, span)], Calculate(Decimal(argument, span), "rt_num_int")) { RoundsDown = true };
            case "ABS" when argument.Kind == KsbKind.Whole:
                return Apply(KsbFunction.Absolute, argument, call.Span);
            case "ABS":
                return argument is KsbDecimalConstant a ? new KsbDecimalConstant(Math.Abs(a.Value))
                    : new KsbDecimalRoutine([Decimal(argument, span)], Calculate(Decimal(argument, span), "rt_num_abs"));
            case "SGN" when argument.Kind == KsbKind.Whole:
                return Apply(KsbFunction.Sign, argument, call.Span);
            case "SGN":
                return argument is KsbDecimalConstant s ? new KsbConstantValue(Math.Sign(s.Value))
                    : new KsbRoutineValue([Decimal(argument, span)], Calculate(Decimal(argument, span), "rt_num_sgn"), -1, 1);
            case "RND":
                var kind = Decimal(argument, span);
                return new KsbDecimalRoutine([kind], Calculate(kind, "rt_num_rnd"));
            case "POS":
                return new KsbRoutineValue([], g => g.Add("sec", "jsr KERNAL_PLOT", "tya"), 0, 255);
            case "FRE":
                return new KsbRoutineValue([], g => g.Add($"jsr {g.Use("rt_text_free_memory")}"), 0, 65535);
            case "TAB":
            case "SPC":
                Error($"{call.Name} only works directly in PRINT.", call.Span);
                return Unknowable;
            case "CHR$":
                return BindCharacter(Whole(argument, span), span);
            case "STR$":
                var printed = Decimal(argument, span);
                return new KsbTextRoutine([printed], (g, place) =>
                {
                    Calculate(printed, "rt_num_text")(g);
                    g.AppendRaw(place);
                });
        }

        // The rest work on a text.
        var text = Text(argument, span);
        switch (call.Name)
        {
            case "LEN":
                return text is KsbTextConstant t ? new KsbConstantValue(t.Bytes.Length)
                    : new KsbRoutineValue([text], g => g.UseText(text, "rt_text_length"), 0, 255);
            case "ASC":
                return new KsbRoutineValue([text], g => g.UseText(text, "rt_text_code"), 0, 255);
            case "VAL":
                return new KsbDecimalRoutine([text], g => g.UseText(text, "rt_text_value"));
            default:
                var first = BindWhole(call.Arguments[1]);
                var count = call.Arguments.Count == 3 ? BindWhole(call.Arguments[2]) : new KsbConstantValue(255);
                if (call.Name == "MID$" && first is KsbConstantValue { Value: < 1 })
                {
                    Error("The first character of a text is number 1.", call.Arguments[1].Span);
                }

                return new KsbTextRoutine([text, first, count], (g, place) =>
                {
                    if (call.Name == "MID$")
                    {
                        g.AppendPart(text, "rt_text_mid", place, (first, "rt_b", null), (count, "rt_b + 1", null));
                    }
                    else
                    {
                        g.AppendPart(text, call.Name == "LEFT$" ? "rt_text_left" : "rt_text_right", place, (first, "rt_b + 1", null));
                    }
                });
        }
    }

    private KsbValue BindCharacter(KsbValue code, KsbSpan span)
    {
        if (code is KsbConstantValue { Value: var n })
        {
            if (n is < 0 or > 255)
            {
                Warning($"{n} doesn't fit: CHR$ takes one byte, so it becomes {n & 0xff}.", span);
            }

            return new KsbTextConstant([(byte)n]);
        }

        return new KsbTextRoutine([code], (g, place) =>
        {
            g.Byte(code);
            g.AppendCharacter(place);
        });
    }

    /// <summary>Joins or compares texts.</summary>
    private KsbValue BindTexts(KsbBinary binary, KsbValue left, KsbValue right)
    {
        if (left.Kind != right.Kind)
        {
            var number = left.Kind == KsbKind.Text ? binary.Right : binary.Left;
            Error($"{binary.Operator} can't put text and a number together. STR$ makes text from a number, and VAL a number from text.", number.Span);
            return Unknowable;
        }

        if (binary.Operator == "+")
        {
            // Fixed texts next to each other become one.
            var parts = new List<KsbValue>();
            foreach (var part in new[] { left, right }.SelectMany(v => v is KsbJoinValue j ? j.Parts : [v]))
            {
                if (part is KsbTextConstant b && parts.Count > 0 && parts[^1] is KsbTextConstant a)
                {
                    parts[^1] = MakeText([.. a.Bytes, .. b.Bytes], binary.Span);
                }
                else
                {
                    parts.Add(part);
                }
            }

            return parts.Count == 1 ? parts[0] : new KsbJoinValue(parts);
        }

        if (Comparison(binary.Operator) is not { } op)
        {
            Error($"{binary.Operator} needs numbers. Texts can only be joined with + and compared.", binary.Span);
            return Unknowable;
        }

        if (left is KsbTextConstant l && right is KsbTextConstant r)
        {
            return Known(op, l.Bytes.AsSpan().SequenceCompareTo(r.Bytes));
        }

        return Test(op, left, right, (a, b) => g => g.CompareTexts(a, b));
    }

    private static KsbOperator? Comparison(string op) => op switch
    {
        "=" => KsbOperator.Equal,
        "<>" => KsbOperator.NotEqual,
        "<" => KsbOperator.Less,
        "<=" => KsbOperator.LessOrEqual,
        ">" => KsbOperator.Greater,
        ">=" => KsbOperator.GreaterOrEqual,
        _ => null,
    };

    private static KsbConstantValue Known(KsbOperator op, int order) => new(op switch
    {
        KsbOperator.Equal => order == 0,
        KsbOperator.NotEqual => order != 0,
        KsbOperator.Less => order < 0,
        KsbOperator.LessOrEqual => order <= 0,
        KsbOperator.Greater => order > 0,
        _ => order >= 0,
    } ? -1 : 0);

    private static KsbTestValue Test(KsbOperator op, KsbValue left, KsbValue right, Func<KsbValue, KsbValue, Action<KsbGenerator>> compare) => op switch
    {
        KsbOperator.Greater => new KsbTestValue([right, left], compare(right, left), KsbOperator.Less),
        KsbOperator.LessOrEqual => new KsbTestValue([right, left], compare(right, left), KsbOperator.GreaterOrEqual),
        _ => new KsbTestValue([left, right], compare(left, right), op),
    };

    /// <summary>Decimal math.</summary>
    private KsbValue Calculate(string op, KsbValue leftValue, KsbValue rightValue, KsbBinary binary)
    {
        var left = Decimal(leftValue, binary.Left.Span);
        var right = Decimal(rightValue, binary.Right.Span);
        var comparison = Comparison(op);
        if (op == "/" && right is KsbDecimalConstant { Value: 0 })
        {
            Error("This divides by zero.", binary.Span);
            return Unknowable;
        }

        if (left is KsbDecimalConstant { Value: var a } && right is KsbDecimalConstant { Value: var b })
        {
            if (comparison is { } known)
            {
                return Known(known, a.CompareTo(b));
            }

            var result = FromConstant(op switch
            {
                "+" => a + b,
                "-" => a - b,
                "*" => a * b,
                "/" => a / b,
                _ => Math.Pow(a, b),
            }, binary.Span);
            return result is KsbConstantValue c ? new KsbDecimalConstant(c.Value) : result;
        }

        return comparison is { } test
            ? Test(test, left, right, (l, r) => g => g.CompareNumbers(l, r))
            : new KsbDecimalOperation(op switch
            {
                "+" => "rt_num_add",
                "-" => "rt_num_subtract",
                "*" => "rt_num_multiply",
                "/" => "rt_num_divide",
                _ => "rt_num_power",
            }, left, right);
    }

    /// <summary>A call of a function made with DEF FN.</summary>
    private KsbValue BindDefined(KsbCall call)
    {
        var name = call.Name[3..];
        if (!_functions.TryGetValue(name, out var function))
        {
            Error($"There is no function FN {name}. DEF FN {name}(X) = ... makes one.", call.Span);
            return Unknowable;
        }

        if (function.IsOpen)
        {
            Error($"FN {name} can't use itself.", call.Span);
            return Unknowable;
        }

        // The value belongs to the caller, so its names mean what they mean there.
        var argument = Bind(call.Arguments[0]);
        var body = BindBody(function);
        if (argument == Unknowable || body == Unknowable)
        {
            return Unknowable;
        }

        function.IsUsed = true;
        var parameter = function.Parameter!;
        var value = Convert(argument, parameter.Type, call.Arguments[0].Span);
        void Load(KsbGenerator g)
        {
            g.Store(new KsbVariableValue(parameter), value);
            g.Add($"jsr {function.Label}");
        }

        return body.Kind == KsbKind.Decimal ? new KsbDecimalRoutine([value, body], Load) : new KsbRoutineValue([value, body], Load, body.Minimum, body.Maximum);
    }

    private KsbValue BindBody(KsbFunctionDefinition function)
    {
        if (function.Body is not null)
        {
            return function.Body;
        }

        var name = function.Source.Parameter.Name;
        var type = TypeOf(name) ?? (_variables.TryGetValue(name, out var variable) && variable.Sizes is null ? variable.Type : KsbType.Decimal);
        function.Parameter = new KsbVariable(name, function.Label + "_value", type, null);
        if (type == KsbType.Text)
        {
            Error("DEF FN works with numbers, not with text.", function.Source.Parameter.Span);
        }

        // The function belongs to the whole program, also when a SUB is the first to use it.
        var (outer, scope) = (_parameter, Scope);
        Scope = null;
        _parameter = (name, function.Parameter);
        function.IsOpen = true;
        var body = Bind(function.Source.Body);
        function.IsOpen = false;
        _parameter = outer;
        Scope = scope;
        if (body.Kind == KsbKind.Text)
        {
            Error("DEF FN works with numbers, not with text.", function.Source.Body.Span);
            body = Unknowable;
        }

        return function.Body = body;
    }
}
