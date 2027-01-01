namespace KickStudio.Core.Basic;

/// <summary>A SUB with the variables that its parameters are.</summary>
internal sealed class KsbSubroutine(KsbSub source, IReadOnlyList<KsbVariable> list)
{
    public KsbSub Source { get; } = source;

    /// <summary>The parameters in order.</summary>
    public IReadOnlyList<KsbVariable> List { get; } = list;

    public IReadOnlyDictionary<string, KsbVariable> Parameters { get; } = list.DistinctBy(v => v.Name).ToDictionary(v => v.Name, StringComparer.Ordinal);

    public string Label { get; } = "sub_" + KsbNames.LabelPart(source.Name.Name);
}

/// <summary>SUB, SELECT CASE, ZONE, KEY and PRESSED.</summary>
internal sealed partial class KsbNames
{
    private KsbSubroutine MakeSub(KsbSub sub)
    {
        var taken = _subs.Values.SelectMany(s => s.List).Select(v => v.Label).ToHashSet(StringComparer.Ordinal);
        var list = new List<KsbVariable>();
        foreach (var parameter in sub.Parameters)
        {
            var type = TypeOf(parameter.Name) ?? parameter.Type ?? KsbType.Decimal;
            if (parameter.Type is { } wrong && wrong != type)
            {
                Error($"The {parameter.Name[^1]} gives {parameter.Name} its type already, so it takes no other.", parameter.Span);
            }

            if (list.Any(v => v.Name == parameter.Name))
            {
                Error($"{sub.Name.Name} has two parameters {parameter.Name}.", parameter.Span);
                continue;
            }

            // SUB A_B(C) and SUB A(B_C) would have the same one.
            var label = $"arg_{LabelPart(sub.Name.Name)}_{LabelPart(parameter.Name)}";
            while (!taken.Add(label))
            {
                label += "_";
            }

            list.Add(new KsbVariable(parameter.Name, label, type, null));
        }

        return new KsbSubroutine(sub, list);
    }

    /// <summary>Compares the value of SELECT CASE with one of a CASE, or with a range.</summary>
    /// <param name="value">The value.</param>
    /// <param name="select">Where it comes from, for messages.</param>
    /// <param name="first">What to compare it with, or the first number of a range.</param>
    /// <param name="last">The last number of a range, or null.</param>
    public KsbValue BindCase(KsbValue value, KsbExpression select, KsbExpression first, KsbExpression? last)
    {
        var low = Bind(first);
        if (low != Unknowable && value != Unknowable && (low.Kind == KsbKind.Text) != (value.Kind == KsbKind.Text))
        {
            Error(value.Kind == KsbKind.Text ? "This SELECT CASE compares a text, so each CASE needs texts." : "This SELECT CASE compares a number, so each CASE needs numbers.", first.Span);
            return Unknowable;
        }

        if (last is null)
        {
            return BindBinary(new KsbBinary(first.Span, "=", select, first), value, low);
        }

        var high = Bind(last);
        if (Fixed(low) is { } from && Fixed(high) is { } to && from > to)
        {
            Error("A range goes from the lower number to the higher one.", first.Span with { EndColumn = last.Span.EndColumn });
        }

        var above = BindBinary(new KsbBinary(first.Span, ">=", select, first), value, low, warns: false);
        var below = BindBinary(new KsbBinary(last.Span, "<=", select, last), value, high, warns: false);
        return above == Unknowable || below == Unknowable ? Unknowable : Combine(KsbOperator.And, above, below, first.Span);

        static double? Fixed(KsbValue v) => v is KsbConstantValue c ? c.Value : (v as KsbDecimalConstant)?.Value;
    }

    /// <summary>Whether a number is known while building. It reports nothing.</summary>
    public bool IsFixed(KsbExpression expression) => Unknown(expression) is null;

    /// <summary>KEY, PRESSED and ZONE, or null when the name is an array of the program.</summary>
    private KsbValue? BindFreeFunction(KsbCall call)
    {
        if (_variables.ContainsKey(call.Name))
        {
            return null;
        }

        switch (call.Name)
        {
            case "KEY" when call.Arguments is [KsbName { Name: var text } name] && text.EndsWith('$'):
                if (FixedValue(name, "KEY needs a fixed key, such as KEY(\"W\").") is not KsbTextConstant { Bytes: var bytes })
                {
                    return Unknowable;
                }

                if (bytes.Length == 1 && KsbKeys.Find(((char)bytes[0]).ToString()) is { } code)
                {
                    return Bind(new KsbKey(call.Span, code));
                }

                Error($"{text} isn't the character of one key. Write the key in the parentheses, such as KEY(\"{{return}}\").", name.Span);
                return Unknowable;
            case "PRESSED" when call.Arguments is [_, KsbName { Name: "UP" or "DOWN" or "LEFT" or "RIGHT" or "FIRE" }]:
                if (BindJoystick(call) is not var (port, bit))
                {
                    return Unknowable;
                }

                Game.Presses = true;
                return new KsbBitsValue(g => g.Add($"lda #{1 << bit}", $"ldx #{(port == 2 ? 0 : 1)}", "jsr rt_pressed"), TrueWhenZero: false);
            case "ZONE" when _hasZones:
                if (call.Arguments.Count != 2)
                {
                    Error("ZONE takes the x and y of a place, such as ZONE(MOUSEX, MOUSEY).", call.Span);
                    return Unknowable;
                }

                var x = BindWhole(call.Arguments[0]);
                var y = BindWhole(call.Arguments[1]);
                Game.FindsZones = true;
                return new KsbRoutineValue([x, y], g =>
                {
                    g.Pass((x, "rt_a", "rt_a + 1"), (y, "rt_b", "rt_b + 1"));
                    g.Add("jsr rt_zone_find");
                }, 0, KsbGame.MostZones);
            default:
                return null;
        }
    }
}
