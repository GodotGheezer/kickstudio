using KickStudio.Core.Assets;
using KickStudio.Core.Build;

namespace KickStudio.Core.Basic;

/// <summary>The variables and constants of a program. Turns expressions into <see cref="KsbValue"/>s and reports what is wrong with them.</summary>
internal sealed partial class KsbNames
{
    // The names of hardware.asm, such as VIC_BORDER_COLOR. They are constants, unless the program has its own of that name.
    private static readonly Dictionary<string, KsbConstantValue> Hardware = HardwareSource.All
        .ToDictionary(l => l.Name, l => new KsbConstantValue(l.Address), StringComparer.Ordinal);

    private readonly KsbProgramText _text;
    private readonly List<Diagnostic> _diagnostics;
    private readonly Dictionary<string, KsbVariable> _variables = new(StringComparer.Ordinal);
    private readonly Dictionary<string, KsbValue> _constants = new(StringComparer.Ordinal);
    private readonly Dictionary<string, KsbFunctionDefinition> _functions = new(StringComparer.Ordinal);

    // Undeclared variables: where they were first used, until something gives them a value.
    private readonly Dictionary<string, KsbSpan> _neverSet = new(StringComparer.Ordinal);

    // While the formula of DEF FN is read, the variable that stands for its value.
    private (string Name, KsbVariable Variable)? _parameter;

    private readonly Dictionary<string, KsbSubroutine> _subs = new(StringComparer.Ordinal);
    private readonly bool _hasZones;

    /// <summary>The SUB whose lines are being read. Its parameters come before everything else of the same name.</summary>
    public KsbSubroutine? Scope { get; set; }

    public IReadOnlyDictionary<string, KsbSubroutine> Subs => _subs;

    public KsbNames(KsbSource source, KsbProgramText text, List<Diagnostic> diagnostics)
    {
        _text = text;
        _diagnostics = diagnostics;
        foreach (var constant in source.Constants)
        {
            var value = FixedValue(constant.Value, $"A constant needs a fixed value. {constant.Name} uses something that can change.");
            var isText = constant.Name.EndsWith('$');
            if (constant.Name.EndsWith('%'))
            {
                Error("A constant's name can't end with %.", constant.Span);
            }
            else if (value is not null && isText != value.Kind is KsbKind.Text)
            {
                Error(isText ? $"The $ makes {constant.Name} a text, so it needs text in quotes." : $"The name of a text ends with $, such as {constant.Name}$.", constant.Span);
            }

            if (!_constants.TryAdd(constant.Name, value ?? (isText ? new KsbTextConstant([]) : new KsbConstantValue(0))))
            {
                Error($"There is a constant {constant.Name} already.", constant.Span);
            }
        }

        foreach (var declaration in source.Declarations)
        {
            Declare(declaration);
        }

        _hasZones = source.HasZones;
        foreach (var sub in source.Subs)
        {
            if (!_subs.TryAdd(sub.Name.Name, MakeSub(sub)))
            {
                Error($"There is a SUB {sub.Name.Name} already, on {_text.Describe(_subs[sub.Name.Name].Source.Span.Line, sub.Span.Line)}.", sub.Name.Span);
            }
        }

        foreach (var function in source.Functions)
        {
            if (!_functions.TryAdd(function.Name.Name, new KsbFunctionDefinition(function, "fn_" + LabelPart(function.Name.Name))))
            {
                Error($"There is a function FN {function.Name.Name} already. A .ksb file can have one of each name.", function.Name.Span);
            }
        }
    }

    public IReadOnlyCollection<KsbVariable> Variables => _variables.Values;

    public IReadOnlyDictionary<string, KsbValue> Constants => _constants;

    /// <summary>True for a name that stands for a fixed value: a CONST, or an address of the C64's hardware.</summary>
    public bool IsConstant(string name) => _constants.ContainsKey(name) || IsHardware(name);

    private bool IsHardware(string name) => Hardware.ContainsKey(name) && !_constants.ContainsKey(name) && !_variables.ContainsKey(name);

    /// <summary>True for MOUSEX and MOUSEY in a program that uses the mouse. In others they are variables like any other.</summary>
    private bool IsMouse(string name) => name is "MOUSEX" or "MOUSEY" && Game.Mouse && !_constants.ContainsKey(name) && !_variables.ContainsKey(name);

    /// <summary>The label of a name in the generated code: SHIP_Y is ship_y, D% is d_int and D$ is d_text.</summary>
    public static string LabelPart(string name) => name.ToLowerInvariant().Replace("%", "_int", StringComparison.Ordinal).Replace("$", "_text", StringComparison.Ordinal);

    private void Declare(KsbDeclaration declaration)
    {
        var name = declaration.Name;
        var integer = name.EndsWith('%');
        if (integer && declaration.Type is not (null or KsbType.Integer))
        {
            Error($"The % makes {name} an INTEGER. Leave out the % to give it another type.", declaration.Span);
        }

        if (name.EndsWith('$') && declaration.Type is not null)
        {
            Error($"The $ makes {name} a text, so it takes no type.", declaration.Span);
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

        var type = TypeOf(name) ?? declaration.Type ?? KsbType.Decimal;
        var variable = new KsbVariable(name, "var_" + LabelPart(name), type, sizes);
        if (sizes is not null && sizes.Aggregate(1L, (n, size) => Math.Min(n * (size + 1L), 1L << 40)) * variable.ItemSize > 0x9000)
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

    /// <summary>The type that the last character of a name gives it.</summary>
    private static KsbType? TypeOf(string name) => name[^1] switch
    {
        '%' => KsbType.Integer,
        '$' => KsbType.Text,
        _ => null,
    };

    /// <summary>A whole number that has to be known while building, or null after reporting that it is not.</summary>
    public int? Constant(KsbExpression expression, string message) =>
        FixedValue(expression, message) is { } value ? (Whole(value, expression.Span) as KsbConstantValue)?.Value : null;

    /// <summary>A number or text that has to be known while building, or null after reporting that it is not.</summary>
    public KsbValue? FixedValue(KsbExpression expression, string message)
    {
        // A name that isn't a constant would otherwise become a variable.
        if (Unknown(expression) is { } name)
        {
            Error(message, name.Span);
            return null;
        }

        var value = Bind(expression);
        if (value is KsbConstantValue or KsbDecimalConstant or KsbTextConstant || value == Unknowable)
        {
            return value == Unknowable ? null : value;
        }

        Error(message, expression.Span);
        return null;
    }

    private KsbExpression? Unknown(KsbExpression expression) => expression switch
    {
        KsbName n => IsConstant(n.Name) ? null : n,
        KsbUnary u => Unknown(u.Operand),
        KsbBinary b => Unknown(b.Left) ?? Unknown(b.Right),
        KsbCall c when c.Name is "ABS" or "SGN" or "INT" or "CHR$" || Calculations.ContainsKey(c.Name) => c.Arguments.Select(Unknown).FirstOrDefault(u => u is not null),
        KsbCall c => c,
        _ => null,
    };

    /// <summary>The variable or array item an assignment or READ stores in, or null after reporting a mistake.</summary>
    public KsbValue? BindTarget(KsbExpression target)
    {
        if (target is KsbName { Name: var own } && Scope?.Parameters.GetValueOrDefault(own) is { } parameter)
        {
            return new KsbVariableValue(parameter);
        }

        if (target is KsbName name && _constants.ContainsKey(name.Name))
        {
            Error($"{name.Name} is a constant, so it can't change.", name.Span);
            return null;
        }

        if (target is KsbName address && IsHardware(address.Name))
        {
            Error($"{address.Name} is an address of the C64, so it can't change. To store a byte there, write POKE {address.Name}, value.", address.Span);
            return null;
        }

        if (target is KsbName { Name: "TI" or "TI$" or "ST" } system && !_variables.ContainsKey(system.Name))
        {
            Error($"{system.Name} can't change here.{(system.Name == "TI$" ? " Give it a text with =, such as TI$ = \"000000\"." : system.Name == "TI" ? " Set the clock with TI$ = \"000000\"." : string.Empty)}", system.Span);
            return null;
        }

        if (target is KsbName pointer && IsMouse(pointer.Name))
        {
            Error($"{pointer.Name} is where the mouse is, so it can't change here. MOUSE AT puts the pointer somewhere.", pointer.Span);
            return null;
        }

        var value = Bind(target);
        var targetName = (target as KsbName)?.Name ?? ((KsbCall)target).Name;
        _neverSet.Remove(targetName);
        _wereSet.Add(targetName);
        return value is KsbVariableValue or KsbItemValue && value != Unknowable ? value : null;
    }

    /// <summary>A variable of SAVE GAME or LOAD GAME, or null after an error.</summary>
    /// <param name="target">Its name.</param>
    /// <param name="isArray">True for a whole array.</param>
    /// <param name="load">True when it gets a value.</param>
    public KsbVariable? BindSaved(KsbTarget target, bool isArray, bool load)
    {
        var name = target.Name;
        if (Scope?.Parameters.ContainsKey(name) == true)
        {
            Error($"{name} only has a value inside {Scope.Source.Name.Name}. Put it in a variable of the program, and save that.", target.Span);
            return null;
        }

        if (_constants.ContainsKey(name))
        {
            Error($"{name} is a constant, so there is nothing to save.", target.Span);
            return null;
        }

        if (IsHardware(name))
        {
            Error($"{name} is an address of the C64, so there is nothing to save. Put PEEK({name}) in a variable, and save that.", target.Span);
            return null;
        }

        if (name.EndsWith('$'))
        {
            Error($"A saved game can't have text. Put the characters of {name} in an array of BYTE with ASC, and save that.", target.Span);
            return null;
        }

        if ((name is "TI" or "ST" && !_variables.ContainsKey(name)) || IsMouse(name))
        {
            Error($"{name} belongs to the {(IsMouse(name) ? "mouse" : "C64")}. Put it in a variable, and save that.", target.Span);
            return null;
        }

        if (isArray && !_variables.ContainsKey(name))
        {
            Error($"{name}() needs a DIM that says how big it is.", target.Span);
            return null;
        }

        var variable = Find(name, target.Span);
        if (isArray != variable.Sizes is not null)
        {
            Error(isArray ? $"{name} is not an array. Leave out the parentheses." : $"{name} is an array. Write {name}() to save all of it.", target.Span);
            return null;
        }

        if (load)
        {
            _neverSet.Remove(name);
            _wereSet.Add(name);
        }

        return variable;
    }

    private readonly HashSet<string> _wereSet = new(StringComparer.Ordinal);

    /// <summary>Warns about names that nothing gives a value, which are often spelled wrong.</summary>
    /// <param name="assembly">The ASM blocks of the program, which can use variables too.</param>
    public void WarnAboutUnset(string assembly)
    {
        foreach (var (name, span) in _neverSet.Where(n => !assembly.Contains(_variables[n.Key].Label, StringComparison.OrdinalIgnoreCase)))
        {
            Warning($"Nothing gives {name} a value, so it is always {(name.EndsWith('$') ? "an empty text" : "0")}. Is it spelled right?", span);
        }
    }

    /// <summary>A number cut to a whole one, for everything that works with bytes and addresses.</summary>
    public KsbValue BindWhole(KsbExpression expression) => Whole(Bind(expression), expression.Span);

    /// <param name="value">Any value.</param>
    /// <param name="span">Where it is, for messages.</param>
    /// <param name="type">The type the number is for. A WORD can use all 16 bits for a number above zero.</param>
    public KsbValue Whole(KsbValue value, KsbSpan span, KsbType type = KsbType.Integer)
    {
        switch (value)
        {
            case { Kind: KsbKind.Whole }:
                return value;
            case { Kind: KsbKind.Text }:
                Error("This needs a number, not text.", span);
                return Unknowable;
            case KsbDecimalConstant { Value: var n }:
                if (Math.Floor(n) is < short.MinValue or > 65535)
                {
                    Error("This number doesn't fit in 16 bits. The limits are -32768 and 65535.", span);
                    return Unknowable;
                }

                return new KsbConstantValue((int)Math.Floor(n));
            default:
                var inner = value is KsbDecimalRoutine { RoundsDown: true } i ? i.Arguments[0] : value;
                return inner is KsbToDecimal w ? w.Operand
                    : type is KsbType.Word or KsbType.Byte ? new KsbToWhole(inner, 0, 65535) : new KsbToWhole(inner, short.MinValue, short.MaxValue);
        }
    }

    public KsbValue Decimal(KsbValue value, KsbSpan span)
    {
        switch (value)
        {
            case { Kind: KsbKind.Decimal }:
                return value;
            case { Kind: KsbKind.Text }:
                Error("This needs a number, not text.", span);
                return new KsbDecimalConstant(0);
            case KsbConstantValue c:
                return new KsbDecimalConstant(c.Value);
            default:
                return new KsbToDecimal(value);
        }
    }

    public KsbValue Text(KsbValue value, KsbSpan span)
    {
        if (value.Kind == KsbKind.Text)
        {
            return value;
        }

        if (value != Unknowable)
        {
            Error("This needs text, not a number. STR$ makes text from a number.", span);
        }

        return new KsbTextConstant([]);
    }

    /// <summary>The value as a variable of the type holds it.</summary>
    public KsbValue Convert(KsbValue value, KsbType type, KsbSpan span) => type switch
    {
        KsbType.Decimal => Decimal(value, span),
        KsbType.Text => Text(value, span),
        _ => Whole(value, span, type),
    };

    public KsbValue Bind(KsbExpression expression)
    {
        switch (expression)
        {
            case KsbNumber number:
                return number.IsDecimal ? new KsbDecimalConstant(number.Value) : new KsbConstantValue((int)number.Value);
            case KsbText text:
                return MakeText(text.Bytes, text.Span);
            case KsbName name:
                if (_parameter is { } parameter && parameter.Name == name.Name)
                {
                    return new KsbVariableValue(parameter.Variable);
                }

                if (Scope?.Parameters.GetValueOrDefault(name.Name) is { } local)
                {
                    return new KsbVariableValue(local);
                }

                if (_constants.TryGetValue(name.Name, out var constant))
                {
                    return constant;
                }

                if (IsHardware(name.Name))
                {
                    return Hardware[name.Name];
                }

                if (name.Name is "TI" or "TI$" or "ST" && !_variables.ContainsKey(name.Name))
                {
                    return SystemVariable(name.Name);
                }

                if (IsMouse(name.Name))
                {
                    return name.Name == "MOUSEX" ? new KsbRoutineValue([], g => g.Add("jsr rt_mouse_x"), 0, KsbMouseCode.LastX)
                        : new KsbRoutineValue([], g => g.Add("lda rt_mouse_at + 2"), 0, KsbMouseCode.LastY);
                }

                var variable = Find(name.Name, name.Span);
                if (variable.Sizes is not null)
                {
                    Error($"{name.Name} is an array, so it needs an index: {name.Name}(0).", name.Span);
                    return Unknowable;
                }

                return new KsbVariableValue(variable);
            case KsbKey key:
                return new KsbBitsValue(g => g.Add($"lda #{key.Code}", $"jsr {g.Use("rt_key")}"), TrueWhenZero: false);
            case KsbCall call:
                return BindCall(call);
            case KsbUnary unary:
                var operand = Bind(unary.Operand);
                return unary.Operator == "NOT" ? Apply(KsbFunction.Not, Whole(operand, unary.Operand.Span), unary.Span)
                    : operand.Kind == KsbKind.Whole ? Apply(KsbFunction.Negate, operand, unary.Span)
                    : operand is KsbDecimalConstant c ? new KsbDecimalConstant(-c.Value)
                    : new KsbDecimalRoutine([Decimal(operand, unary.Operand.Span)], Calculate(Decimal(operand, unary.Operand.Span), "rt_num_negate"));
            case KsbBinary binary:
                return BindBinary(binary);
            default:
                throw new InvalidOperationException($"No meaning for {expression}.");
        }
    }

    private KsbTextConstant MakeText(byte[] bytes, KsbSpan span)
    {
        if (bytes.Length <= 255)
        {
            return new KsbTextConstant(bytes);
        }

        Error("A text can have 255 characters at most.", span);
        return new KsbTextConstant([]);
    }

    private static KsbValue SystemVariable(string name) => name switch
    {
        "ST" => new KsbRoutineValue([], g => g.Add("jsr KERNAL_READST"), 0, 255),
        "TI" => new KsbDecimalRoutine([], g => g.Add($"jsr {g.Use("rt_time")}")),
        _ => new KsbTextRoutine([], (g, place) =>
        {
            g.Add($"jsr {g.Use("rt_time_text")}");
            g.AppendRaw(place);
        }),
    };

    // Stands in for something that has been reported, so that nothing else is said about it.
    private static readonly KsbValue Unknowable = new KsbVariableValue(new KsbVariable("?", "var_unknown", KsbType.Integer, null));

    /// <summary>A variable by name. One without DIM is a decimal number or a text, and an array without DIM has items 0 to 10, as in V2.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="span">Where it is used.</param>
    /// <param name="dimensions">How many indexes it has here, or 0 for a plain variable.</param>
    private KsbVariable Find(string name, KsbSpan span, int dimensions = 0)
    {
        if (_variables.TryGetValue(name, out var variable))
        {
            return variable;
        }

        variable = new KsbVariable(name, "var_" + LabelPart(name), TypeOf(name) ?? KsbType.Decimal, dimensions == 0 ? null : [.. Enumerable.Repeat(10, dimensions)]);
        if (_variables.Values.FirstOrDefault(v => v.Label == variable.Label) is { } same)
        {
            Error($"{name} and {same.Name} are too much alike. Rename one of them.", span);
        }

        if (variable.Count * (long)variable.ItemSize > 0x9000)
        {
            Error($"{name} is too big for the C64's memory. Give it a size with DIM.", span);
            variable = variable with { Sizes = [.. Enumerable.Repeat(0, dimensions)] };
        }

        if (!_wereSet.Contains(name))
        {
            _neverSet[name] = span;
        }

        return _variables[name] = variable;
    }

    private KsbValue BindCall(KsbCall call)
    {
        if (BindFreeFunction(call) is { } free)
        {
            return free;
        }

        if (call.Name is "JOY" or "HIT" or "HITBG" or "FLAGS" or "TILE" or "RANDOM")
        {
            return BindGameFunction(call);
        }

        if (KsbParser.Functions.Contains(call.Name))
        {
            return BindFunction(call);
        }

        if (call.Name.StartsWith("FN ", StringComparison.Ordinal))
        {
            return BindDefined(call);
        }

        var variable = Find(call.Name, call.Span with { EndColumn = call.Span.Column + call.Name.Length }, call.Arguments.Count);
        var indexes = call.Arguments.Select(BindWhole).ToList();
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

    /// <summary>The port and the bit of a direction, for JOY and PRESSED, or null after reporting a mistake.</summary>
    private (int Port, int Bit)? BindJoystick(KsbCall call)
    {
        var directions = new[] { "UP", "DOWN", "LEFT", "RIGHT", "FIRE" };
        var bit = call.Arguments[1] is KsbName direction ? Array.IndexOf(directions, direction.Name) : -1;
        if (bit < 0)
        {
            Error("After the port comes UP, DOWN, LEFT, RIGHT or FIRE, such as JOY(2, LEFT).", call.Arguments[1].Span);
            return null;
        }

        if (Constant(call.Arguments[0], "The joystick port has to be a fixed number, 1 or 2.") is not { } port)
        {
            return null;
        }

        if (port is 1 or 2)
        {
            return (port, bit);
        }

        Error("The joystick ports are 1 and 2.", call.Arguments[0].Span);
        return null;
    }

    private KsbValue BindGameFunction(KsbCall call)
    {
        switch (call.Name)
        {
            case "JOY":
                if (BindJoystick(call) is not var (port, bit))
                {
                    return Unknowable;
                }

                return new KsbBitsValue(g => g.Add($"lda {(port == 2 ? "CIA1_PORT_A" : "CIA1_PORT_B")}", $"and #{1 << bit}"), TrueWhenZero: true);
            case "HIT" when Game.IsShared || call.Arguments.Count == 2:
                var pair = call.Arguments.Select(BindSprite).ToList();
                if (pair.Contains(null))
                {
                    return Unknowable;
                }

                Game.Sprites = true;
                if (pair.Count == 2)
                {
                    return new KsbBitsValue(g =>
                    {
                        g.Pass((pair[0]!, "rt_a", null), (pair[1]!, "rt_b", null));
                        g.Add("ldx rt_a", "ldy rt_b", "jsr rt_hit_pair");
                    }, TrueWhenZero: false);
                }

                Game.HitsAny = true;
                return new KsbBitsValue(g =>
                {
                    g.Byte(pair[0]!);
                    g.Add("jsr rt_hit_any");
                }, TrueWhenZero: false);
            case "HITBG" when Game.IsShared:
                Error("HITBG only works with 8 sprites, because more of them share the C64's own. FLAGS tells what is on the map at a place.", call.Span);
                return Unknowable;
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
            case "TILE":
                Game.Tiles = true;
                var tileColumn = BindWhole(call.Arguments[0]);
                var tileRow = BindWhole(call.Arguments[1]);
                return new KsbRoutineValue([tileColumn, tileRow], g =>
                {
                    g.Pass((tileColumn, "rt_a", "rt_a + 1"), (tileRow, "rt_b", "rt_b + 1"));
                    g.Add("jsr rt_tile_get");
                }, 0, 255);
            case "FLAGS":
                Game.Flags = true;
                var column = BindWhole(call.Arguments[0]);
                var row = BindWhole(call.Arguments[1]);
                return new KsbRoutineValue([column, row], g =>
                {
                    if (Game.Scroll)
                    {
                        g.Pass((column, "rt_a", "rt_a + 1"), (row, "rt_b", "rt_b + 1"));
                        g.Add("jsr rt_flags");
                        return;
                    }

                    g.Pass((column, "rt_a", null), (row, "rt_b", null));
                    g.Add("lda rt_a", "ldy rt_b", "jsr rt_flags");
                }, 0, 255);
            default:
                Game.Random = true;
                var limit = BindWhole(call.Arguments[0]);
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
        var number = BindWhole(expression);
        if (number.Minimum < Game.SpriteCount && number.Maximum >= 0)
        {
            return number;
        }

        Error(Game.IsShared ? $"The program has sprites 0 to {Game.SpriteCount - 1}, from DIM SPRITE({Game.SpriteCount - 1})."
            : $"The C64 has sprites 0 to 7. For more, begin the program with DIM SPRITE({KsbSprites.Most - 1}).", expression.Span);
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
        return BindBinary(binary, Bind(binary.Left), Bind(binary.Right));
    }

    /// <summary>The same for values that are known already.</summary>
    /// <param name="binary">The operator and where it is.</param>
    /// <param name="left">Its left side.</param>
    /// <param name="right">Its right side.</param>
    /// <param name="warns">False to say nothing about a comparison that always has the same result.</param>
    private KsbValue BindBinary(KsbBinary binary, KsbValue left, KsbValue right, bool warns = true)
    {
        if (left == Unknowable || right == Unknowable)
        {
            return Unknowable;
        }

        if (binary.Operator == "^")
        {
            return left is KsbConstantValue a && right is KsbConstantValue { Value: >= 0 } b
                ? FromConstant(Math.Pow(a.Value, b.Value), binary.Span)
                : Calculate("^", left, right, binary);
        }

        if (left.Kind == KsbKind.Text || right.Kind == KsbKind.Text)
        {
            return BindTexts(binary, left, right);
        }

        if (binary.Operator is "AND" or "OR")
        {
            left = Whole(left, binary.Left.Span);
            right = Whole(right, binary.Right.Span);
        }
        else if (left.Kind == KsbKind.Decimal || right.Kind == KsbKind.Decimal
            || (binary.Operator == "/" && left is KsbConstantValue { Value: var x } && right is KsbConstantValue { Value: not 0 and var y } && x % y != 0))
        {
            return Calculate(binary.Operator, left, right, binary);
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
        if (warns && value is KsbConstantValue { Value: var fixedResult } && op >= KsbOperator.Equal && !(left is KsbConstantValue && right is KsbConstantValue))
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
                KsbOperator.Multiply => (double)a * c,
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

    /// <summary>A fixed number. One that is too big for 16 bits becomes a decimal number.</summary>
    private KsbValue FromConstant(double value, KsbSpan span)
    {
        if (Math.Abs(value) > KsbDecimal.Largest || double.IsNaN(value))
        {
            Error(double.IsNaN(value) ? "This has no result." : "This number is too big. Numbers go up to 1.70141183E+38.", span);
            return Unknowable;
        }

        if (value is < short.MinValue or > 65535 || Math.Floor(value) != value)
        {
            return new KsbDecimalConstant(value);
        }

        return new KsbConstantValue((int)value);
    }

    public void Error(string message, KsbSpan span) => Report(DiagnosticSeverity.Error, message, span);

    public void Warning(string message, KsbSpan span) => Report(DiagnosticSeverity.Warning, message, span);

    private void Report(DiagnosticSeverity severity, string message, KsbSpan span) =>
        _diagnostics.Add(new Diagnostic(severity, message, _text.FileOf(span.Line), span.Line, span.Column, span.Line, span.EndColumn));
}
