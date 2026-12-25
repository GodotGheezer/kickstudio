using KickStudio.Core.Build;

namespace KickStudio.Core.Basic;

/// <summary>The variables and constants of a program. Turns expressions into <see cref="KsbValue"/>s and reports what is wrong with them.</summary>
internal sealed class KsbNames
{
    private readonly string _path;
    private readonly List<Diagnostic> _diagnostics;
    private readonly Dictionary<string, KsbVariable> _variables = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _constants = new(StringComparer.Ordinal);
    private readonly HashSet<string> _reported = new(StringComparer.Ordinal);

    public KsbNames(KsbSource source, string path, List<Diagnostic> diagnostics)
    {
        _path = path;
        _diagnostics = diagnostics;
        foreach (var constant in source.Constants)
        {
            var value = Constant(constant.Value, $"A constant needs a fixed number. {constant.Name} uses something that can change.");
            if (constant.Name.EndsWith('%') || !_constants.TryAdd(constant.Name, value ?? 0))
            {
                Error(constant.Name.EndsWith('%') ? "A constant's name can't end with %." : $"There is a constant {constant.Name} already.", constant.Span);
            }
        }

        foreach (var declaration in source.Declarations)
        {
            Declare(declaration);
        }
    }

    public IReadOnlyCollection<KsbVariable> Variables => _variables.Values;

    public IReadOnlyDictionary<string, int> Constants => _constants;

    /// <summary>The label of a name in the generated code: SHIP_Y is ship_y, D% is d_int.</summary>
    public static string LabelPart(string name) => name.ToLowerInvariant().Replace("%", "_int", StringComparison.Ordinal);

    private void Declare(KsbDeclaration declaration)
    {
        var name = declaration.Name;
        var integer = name.EndsWith('%');
        if (integer && declaration.Type is not (null or KsbType.Integer))
        {
            Error($"The % makes {name} an INTEGER. Leave out the % to give it another type.", declaration.Span);
        }

        if (declaration.Type is null && !integer)
        {
            NeedsType(name, declaration.Span, declaration.Sizes is not null);
        }

        List<int>? sizes = null;
        if (declaration.Sizes is not null)
        {
            sizes = [];
            foreach (var size in declaration.Sizes)
            {
                var value = Constant(size, "The size of an array has to be a fixed number.") ?? 0;
                if (value < 0)
                {
                    Error("The size of an array can't be below zero.", size.Span);
                    value = 0;
                }

                sizes.Add(value);
            }
        }

        var type = integer ? KsbType.Integer : declaration.Type ?? KsbType.Integer;
        var variable = new KsbVariable(name, "var_" + LabelPart(name), type, sizes);
        if (sizes is not null && sizes.Aggregate(1L, (n, size) => Math.Min(n * (size + 1L), 1L << 40)) * (variable.IsByte ? 1 : 2) > 0x9000)
        {
            Error($"{name} is too big for the C64's memory.", declaration.Span);
            variable = variable with { Sizes = [0] };
        }

        if (_constants.ContainsKey(name))
        {
            Error($"{name} is a constant already.", declaration.Span);
        }
        else if (!_variables.TryAdd(name, variable) || _variables.Values.Any(v => v != variable && v.Label == variable.Label))
        {
            Error($"There is a variable {name} already.", declaration.Span);
        }
    }

    /// <summary>The value of an expression that has to be known while building, or null after reporting that it is not.</summary>
    public int? Constant(KsbExpression expression, string message)
    {
        // A name that isn't a constant would otherwise get the message about its type.
        if (Unknown(expression) is { } name)
        {
            Error(message, name.Span);
            return null;
        }

        if (Bind(expression) is KsbConstantValue constant)
        {
            return constant.Value;
        }

        Error(message, expression.Span);
        return null;
    }

    private KsbExpression? Unknown(KsbExpression expression) => expression switch
    {
        KsbName n => _constants.ContainsKey(n.Name) ? null : n,
        KsbUnary u => Unknown(u.Operand),
        KsbBinary b => Unknown(b.Left) ?? Unknown(b.Right),
        KsbCall { Name: "PEEK" or "JOY" or "HIT" or "HITBG" or "FLAGS" or "RANDOM" } c => c,
        KsbCall c when KsbParser.Functions.Contains(c.Name) => c.Arguments.Select(Unknown).FirstOrDefault(u => u is not null),
        KsbCall c => c,
        _ => null,
    };

    /// <summary>The variable or array item an assignment or READ stores in, or null after reporting a mistake.</summary>
    public KsbValue? BindTarget(KsbExpression target)
    {
        if (target is KsbName name && _constants.ContainsKey(name.Name))
        {
            Error($"{name.Name} is a constant, so it can't change.", name.Span);
            return null;
        }

        return Bind(target) is var value and (KsbVariableValue or KsbItemValue) ? value : null;
    }

    public KsbValue Bind(KsbExpression expression)
    {
        switch (expression)
        {
            case KsbNumber number:
                return new KsbConstantValue((int)number.Value);
            case KsbName name:
                if (_constants.TryGetValue(name.Name, out var constant))
                {
                    return new KsbConstantValue(constant);
                }

                var variable = Find(name.Name, name.Span, isArray: false);
                if (variable?.Sizes is not null)
                {
                    Error($"{name.Name} is an array, so it needs an index: {name.Name}(0).", name.Span);
                    return Unknowable;
                }

                return variable is null ? Unknowable : new KsbVariableValue(variable);
            case KsbCall call:
                return BindCall(call);
            case KsbUnary unary:
                return Apply(unary.Operator == "-" ? KsbFunction.Negate : KsbFunction.Not, Bind(unary.Operand), unary.Span);
            case KsbBinary binary:
                return BindBinary(binary);
            default:
                Error("Text in quotes only works in PRINT for now.", expression.Span);
                return Unknowable;
        }
    }

    // Stands in for something that has been reported, so that nothing else is said about it.
    private static readonly KsbValue Unknowable = new KsbVariableValue(new KsbVariable("?", "var_unknown", KsbType.Integer, null));

    private KsbVariable? Find(string name, KsbSpan span, bool isArray)
    {
        if (_variables.TryGetValue(name, out var variable))
        {
            return variable;
        }

        if (name.EndsWith('%') && !isArray)
        {
            return _variables[name] = new KsbVariable(name, "var_" + LabelPart(name), KsbType.Integer, null);
        }

        if (isArray)
        {
            if (_reported.Add(name))
            {
                Error($"There is no array {name}. Add DIM {name}(10){(name.EndsWith('%') ? string.Empty : " AS BYTE")} with the size and type you need.", span);
            }
        }
        else
        {
            NeedsType(name, span, false);
        }

        return null;
    }

    private void NeedsType(string name, KsbSpan span, bool isArray)
    {
        if (_reported.Add(name))
        {
            Error($"{name} has no type. Add DIM {name}{(isArray ? "(...)" : string.Empty)} AS BYTE (0 to 255), AS WORD (0 to 65535) or AS INTEGER (-32768 to 32767). Decimal numbers come later.", span);
        }
    }

    private KsbValue BindCall(KsbCall call)
    {
        if (call.Name is "JOY" or "HIT" or "HITBG" or "FLAGS" or "RANDOM")
        {
            return BindGameFunction(call);
        }

        if (KsbParser.Functions.Contains(call.Name))
        {
            var argument = Bind(call.Arguments[0]);
            switch (call.Name)
            {
                case "PEEK":
                    CheckAddress(argument, call.Arguments[0].Span);
                    return new KsbPeekValue(argument);
                case "ABS":
                    return Apply(KsbFunction.Absolute, argument, call.Span);
                case "SGN":
                    return Apply(KsbFunction.Sign, argument, call.Span);
                case "INT":
                    return argument;
                default:
                    Error($"{call.Name} only works directly in PRINT for now.", call.Span);
                    return Unknowable;
            }
        }

        var variable = Find(call.Name, call.Span with { EndColumn = call.Span.Column + call.Name.Length }, isArray: true);
        var indexes = call.Arguments.Select(Bind).ToList();
        if (variable is null)
        {
            return Unknowable;
        }

        if (variable.Sizes is null)
        {
            Error($"{call.Name} is not an array.", call.Span);
            return Unknowable;
        }

        if (variable.Sizes.Count != indexes.Count)
        {
            Error($"{call.Name} has {variable.Sizes.Count} {(variable.Sizes.Count == 1 ? "dimension" : "dimensions")}, not {indexes.Count}.", call.Span);
            return Unknowable;
        }

        // Several dimensions become one index: row by row, with the last index running fastest.
        KsbValue index = new KsbConstantValue(0);
        for (var i = 0; i < indexes.Count; i++)
        {
            var size = variable.Sizes[i];
            if (indexes[i].Minimum > size || indexes[i].Maximum < 0)
            {
                Error($"The index is outside the array. It goes from 0 to {size}.", call.Arguments[i].Span);
                return Unknowable;
            }

            index = Combine(KsbOperator.Add, Combine(KsbOperator.Multiply, index, new KsbConstantValue(size + 1), call.Span), indexes[i], call.Span);
        }

        return new KsbItemValue(variable, index);
    }

    private KsbValue BindGameFunction(KsbCall call)
    {
        switch (call.Name)
        {
            case "JOY":
                var directions = new[] { "UP", "DOWN", "LEFT", "RIGHT", "FIRE" };
                var bit = call.Arguments[1] is KsbName direction ? Array.IndexOf(directions, direction.Name) : -1;
                if (bit < 0)
                {
                    Error("After the port comes UP, DOWN, LEFT, RIGHT or FIRE, such as JOY(2, LEFT).", call.Arguments[1].Span);
                    return Unknowable;
                }

                if (Constant(call.Arguments[0], "The joystick port has to be a fixed number, 1 or 2.") is not { } port)
                {
                    return Unknowable;
                }

                if (port is not (1 or 2))
                {
                    Error("The joystick ports are 1 and 2.", call.Arguments[0].Span);
                    return Unknowable;
                }

                return new KsbBitsValue(g => g.Add($"lda {(port == 2 ? "CIA1_PORT_A" : "CIA1_PORT_B")}", $"and #{1 << bit}"), TrueWhenZero: true);
            case "HIT":
            case "HITBG":
                Game.Hits = true;
                var register = call.Name == "HIT" ? "rt_hit" : "rt_hit_background";
                if (BindSprite(call.Arguments[0]) is not { } number)
                {
                    return Unknowable;
                }

                return number is KsbConstantValue { Value: var n }
                    ? new KsbBitsValue(g => g.Add($"lda {register}", $"and #{1 << n}"), TrueWhenZero: false)
                    : new KsbBitsValue(g =>
                    {
                        g.Byte(number);
                        g.Add("and #7", "tay", $"lda {register}", "and rt_bits, y");
                    }, TrueWhenZero: false);
            case "FLAGS":
                Game.Flags = true;
                var column = Bind(call.Arguments[0]);
                var row = Bind(call.Arguments[1]);
                return new KsbRoutineValue([column, row], g =>
                {
                    g.Pass((column, "rt_a", null), (row, "rt_b", null));
                    g.Add("lda rt_a", "ldy rt_b", "jsr rt_flags");
                }, 0, 255);
            default:
                Game.Random = true;
                var limit = Bind(call.Arguments[0]);
                if (limit is KsbConstantValue { Value: < 1 })
                {
                    Error("RANDOM needs a number of 1 or more. RANDOM(10) gives 0 to 9.", call.Arguments[0].Span);
                    return Unknowable;
                }

                return new KsbRoutineValue([limit], g =>
                {
                    g.Word(limit);
                    g.Add("jsr rt_random");
                }, 0, limit.IsSigned ? 65535 : Math.Max(limit.Maximum - 1, 0));
        }
    }

    /// <summary>The number of a hardware sprite, or null after reporting one that doesn't exist.</summary>
    public KsbValue? BindSprite(KsbExpression expression)
    {
        var number = Bind(expression);
        if (number.Minimum <= 7 && number.Maximum >= 0)
        {
            return number;
        }

        Error("The C64 has sprites 0 to 7.", expression.Span);
        return null;
    }

    /// <summary>Which game commands the program uses.</summary>
    public KsbGame Game { get; } = new();

    public void CheckAddress(KsbValue address, KsbSpan span)
    {
        if (address is KsbConstantValue { Value: < 0 })
        {
            Error("An address goes from 0 to 65535.", span);
        }
    }

    private KsbValue BindBinary(KsbBinary binary)
    {
        var left = Bind(binary.Left);
        var right = Bind(binary.Right);
        if (binary.Operator == "^")
        {
            if (left is not KsbConstantValue a || right is not KsbConstantValue { Value: >= 0 } b)
            {
                Error("^ needs fixed numbers for now. Write X*X for a square.", binary.Span);
                return Unknowable;
            }

            var power = Math.Pow(a.Value, b.Value);
            return FromConstant(power > int.MaxValue || power < int.MinValue ? int.MaxValue : (long)power, binary.Span);
        }

        var op = binary.Operator switch
        {
            "+" => KsbOperator.Add,
            "-" => KsbOperator.Subtract,
            "*" => KsbOperator.Multiply,
            "/" => KsbOperator.Divide,
            "AND" => KsbOperator.And,
            "OR" => KsbOperator.Or,
            "=" => KsbOperator.Equal,
            "<>" => KsbOperator.NotEqual,
            "<" => KsbOperator.Less,
            "<=" => KsbOperator.LessOrEqual,
            ">" => KsbOperator.Greater,
            _ => KsbOperator.GreaterOrEqual,
        };
        var value = Combine(op, left, right, binary.Span);
        if (value is KsbConstantValue { Value: var fixedResult } && op >= KsbOperator.Equal && !(left is KsbConstantValue && right is KsbConstantValue))
        {
            var range = right is KsbConstantValue ? $"The left side goes from {left.Minimum} to {left.Maximum}."
                : left is KsbConstantValue ? $"The right side goes from {right.Minimum} to {right.Maximum}."
                : $"The left side goes from {left.Minimum} to {left.Maximum}, and the right side from {right.Minimum} to {right.Maximum}.";
            Warning($"This is {(fixedResult == 0 ? "never" : "always")} true. {range}", binary.Span);
        }

        return value;
    }

    private KsbValue Apply(KsbFunction function, KsbValue operand, KsbSpan span)
    {
        long low = operand.Minimum, high = operand.Maximum;
        if (operand is KsbConstantValue)
        {
            return FromConstant(function switch
            {
                KsbFunction.Negate => -low,
                KsbFunction.Not => low > short.MaxValue ? (ushort)~low : ~low,
                KsbFunction.Absolute => Math.Abs(low),
                _ => Math.Sign(low),
            }, span);
        }

        switch (function)
        {
            case KsbFunction.Absolute when low >= 0:
                return operand;
            case KsbFunction.Absolute:
                return new KsbFunctionValue(function, operand, high < 0 ? (int)-high : 0, (int)Math.Max(-low, high));
            case KsbFunction.Sign:
                return new KsbFunctionValue(function, operand, Math.Sign(low), Math.Sign(high));
            default:
                (low, high) = function == KsbFunction.Negate ? (-high, -low) : (-high - 1, -low - 1);
                var (from, to) = Fit(low, high, function == KsbFunction.Negate || operand.IsSigned);
                return new KsbFunctionValue(function, operand, from, to);
        }
    }

    public KsbValue Combine(KsbOperator op, KsbValue left, KsbValue right, KsbSpan span)
    {
        long a = left.Minimum, b = left.Maximum, c = right.Minimum, d = right.Maximum;
        if (op == KsbOperator.Divide && right is KsbConstantValue { Value: 0 })
        {
            Error("This divides by zero.", span);
            return Unknowable;
        }

        if (op >= KsbOperator.Equal)
        {
            bool? known = op switch
            {
                KsbOperator.Equal => b < c || a > d ? false : a == b && c == d && a == c ? true : null,
                KsbOperator.NotEqual => b < c || a > d ? true : a == b && c == d && a == c ? false : null,
                KsbOperator.Less => b < c ? true : a >= d ? false : null,
                KsbOperator.LessOrEqual => b <= c ? true : a > d ? false : null,
                KsbOperator.Greater => a > d ? true : b <= c ? false : null,
                _ => a >= d ? true : b < c ? false : null,
            };
            return known is { } k ? new KsbConstantValue(k ? -1 : 0) : new KsbOperationValue(op, left, right, -1, 0);
        }

        if (left is KsbConstantValue && right is KsbConstantValue)
        {
            return FromConstant(op switch
            {
                KsbOperator.Add => a + c,
                KsbOperator.Subtract => a - c,
                KsbOperator.Multiply => a * c,
                KsbOperator.Divide => a / c,
                KsbOperator.And => a & c,
                _ => a | c,
            }, span);
        }

        // Nothing to work out for X+0, X*1 and the like.
        if ((op is KsbOperator.Add or KsbOperator.Subtract or KsbOperator.Or && right is KsbConstantValue { Value: 0 })
            || (op is KsbOperator.Multiply or KsbOperator.Divide && right is KsbConstantValue { Value: 1 }))
        {
            return left;
        }

        if ((op is KsbOperator.Add or KsbOperator.Or && left is KsbConstantValue { Value: 0 }) || (op == KsbOperator.Multiply && left is KsbConstantValue { Value: 1 }))
        {
            return right;
        }

        long low, high;
        switch (op)
        {
            case KsbOperator.Add:
                (low, high) = (a + c, b + d);
                break;
            case KsbOperator.Subtract:
                (low, high) = (a - d, b - c);
                break;
            case KsbOperator.Multiply:
                long[] products = [a * c, a * d, b * c, b * d];
                (low, high) = (products.Min(), products.Max());
                break;
            case KsbOperator.Divide:
                (low, high) = a >= 0 && c >= 0 ? (a / Math.Max(d, 1), b / Math.Max(c, 1)) : (-Math.Max(Math.Abs(a), Math.Abs(b)), Math.Max(Math.Abs(a), Math.Abs(b)));
                break;
            case KsbOperator.And when left.IsTruth && right.IsTruth:
            case KsbOperator.Or when left.IsTruth && right.IsTruth:
                (low, high) = (-1, 0);
                break;
            case KsbOperator.And when a >= 0 || c >= 0:
                (low, high) = (0, a >= 0 && c >= 0 ? Math.Min(b, d) : a >= 0 ? b : d);
                break;
            case KsbOperator.Or when a >= 0 && c >= 0:
                (low, high) = (Math.Max(a, c), Math.Max(b, d) <= 255 ? 255 : 65535);
                break;
            default:
                (low, high) = (short.MinValue, short.MaxValue);
                break;
        }

        var (from, to) = Fit(low, high, left.IsSigned || right.IsSigned);
        return new KsbOperationValue(op, left, right, from, to);
    }

    /// <summary>The range a result has in 16 bits. One that doesn't fit wraps, so it can be anything.</summary>
    private static (int Low, int High) Fit(long low, long high, bool signed) =>
        (low >= 0 && high <= 65535) || (low >= short.MinValue && high <= short.MaxValue) ? ((int)low, (int)high)
        : signed ? (short.MinValue, short.MaxValue) : (0, 65535);

    private KsbValue FromConstant(long value, KsbSpan span)
    {
        if (value is < short.MinValue or > 65535)
        {
            Error("This number doesn't fit in 16 bits. The limits are -32768 and 65535.", span);
            return Unknowable;
        }

        return new KsbConstantValue((int)value);
    }

    public void Error(string message, KsbSpan span) => Report(DiagnosticSeverity.Error, message, span);

    public void Warning(string message, KsbSpan span) => Report(DiagnosticSeverity.Warning, message, span);

    private void Report(DiagnosticSeverity severity, string message, KsbSpan span) =>
        _diagnostics.Add(new Diagnostic(severity, message, _path, span.Line, span.Column, span.Line, span.EndColumn));
}
