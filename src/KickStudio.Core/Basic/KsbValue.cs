namespace KickStudio.Core.Basic;

/// <summary>A variable or an array of the program.</summary>
internal sealed record KsbVariable(string Name, string Label, KsbType Type, IReadOnlyList<int>? Sizes)
{
    public int Count => Sizes?.Aggregate(1, (n, size) => n * (size + 1)) ?? 1;

    public bool IsByte => Type == KsbType.Byte;

    public bool IsDecimal => Type == KsbType.Decimal;

    public bool IsText => Type == KsbType.Text;

    public bool IsWhole => !IsDecimal && !IsText;

    /// <summary>The bytes one item takes. A text variable has the length and the address of its text.</summary>
    public int ItemSize => Type switch
    {
        KsbType.Byte => 1,
        KsbType.Decimal => 5,
        KsbType.Text => 3,
        _ => 2,
    };

    /// <summary>
    /// An array of WORD or INTEGER items with up to 256 of them keeps its low and high bytes apart, so an index register
    /// reaches every item. A longer one keeps the two bytes of an item together.
    /// </summary>
    public bool IsSplit => IsWhole && !IsByte && Sizes is not null && Count <= 256;

    public int Minimum => Type switch
    {
        KsbType.Integer => short.MinValue,
        KsbType.Byte or KsbType.Word => 0,
        _ => int.MinValue,
    };

    public int Maximum => Type switch
    {
        KsbType.Byte => 255,
        KsbType.Word => 65535,
        KsbType.Integer => short.MaxValue,
        _ => int.MaxValue,
    };

    public string TypeName => Type.ToString().ToUpperInvariant();
}

internal enum KsbKind
{
    Whole,
    Decimal,
    Text,
}

/// <summary>
/// An expression whose names are resolved. A whole number has the smallest and largest number it can be. That range decides
/// whether 8 bits are enough and whether the 16 bits are signed. Decimal numbers and text have no useful range.
/// </summary>
internal abstract record KsbValue(int Minimum, int Maximum)
{
    public virtual KsbKind Kind => KsbKind.Whole;

    public bool FitsByte => Minimum >= 0 && Maximum <= 255;

    public bool IsSigned => Minimum < 0;

    /// <summary>True for a comparison, or comparisons joined by AND, OR and NOT: always 0 or -1.</summary>
    public virtual bool IsTruth => false;

    public virtual bool ReadsMemory => false;
}

internal sealed record KsbConstantValue(int Value) : KsbValue(Value, Value)
{
    public override bool IsTruth => Value is 0 or -1;
}

internal sealed record KsbVariableValue(KsbVariable Variable) : KsbValue(Variable.Minimum, Variable.Maximum)
{
    public override KsbKind Kind => KindOf(Variable.Type);

    public static KsbKind KindOf(KsbType type) => type switch
    {
        KsbType.Decimal => KsbKind.Decimal,
        KsbType.Text => KsbKind.Text,
        _ => KsbKind.Whole,
    };
}

internal sealed record KsbItemValue(KsbVariable Variable, KsbValue Index) : KsbValue(Variable.Minimum, Variable.Maximum)
{
    public override KsbKind Kind => KsbVariableValue.KindOf(Variable.Type);

    public override bool ReadsMemory => Index.ReadsMemory;
}

internal sealed record KsbPeekValue(KsbValue Address) : KsbValue(0, 255)
{
    public override bool ReadsMemory => true;
}

/// <summary>What a function of the game commands gives.</summary>
/// <param name="Arguments">The values it works with.</param>
/// <param name="Load">Puts the result in A, or in A and X when it can be more than 255.</param>
internal sealed record KsbRoutineValue(IReadOnlyList<KsbValue> Arguments, Action<KsbGenerator> Load, int Minimum, int Maximum) : KsbValue(Minimum, Maximum)
{
    public override bool ReadsMemory => Arguments.Any(a => a.ReadsMemory);
}

/// <summary>True or false, from bits that <paramref name="Load"/> leaves in A with the zero flag set by them.</summary>
/// <param name="Load">Puts the bits in A.</param>
/// <param name="TrueWhenZero">Whether no bits mean true, as for a joystick.</param>
internal sealed record KsbBitsValue(Action<KsbGenerator> Load, bool TrueWhenZero) : KsbValue(-1, 0)
{
    public override bool IsTruth => true;
}

internal enum KsbFunction
{
    Negate,
    Not,
    Absolute,
    Sign,
}

internal sealed record KsbFunctionValue(KsbFunction Function, KsbValue Operand, int Minimum, int Maximum) : KsbValue(Minimum, Maximum)
{
    public override bool IsTruth => Function == KsbFunction.Not && Operand.IsTruth;

    public override bool ReadsMemory => Operand.ReadsMemory;
}

internal enum KsbOperator
{
    Add,
    Subtract,
    Multiply,
    Divide,
    And,
    Or,
    Equal,
    NotEqual,
    Less,
    LessOrEqual,
    Greater,
    GreaterOrEqual,
}

internal sealed record KsbOperationValue(KsbOperator Operator, KsbValue Left, KsbValue Right, int Minimum, int Maximum) : KsbValue(Minimum, Maximum)
{
    public bool IsComparison => Operator >= KsbOperator.Equal;

    public override bool IsTruth => IsComparison || (Operator is KsbOperator.And or KsbOperator.Or && Left.IsTruth && Right.IsTruth);

    public override bool ReadsMemory => Left.ReadsMemory || Right.ReadsMemory;
}
