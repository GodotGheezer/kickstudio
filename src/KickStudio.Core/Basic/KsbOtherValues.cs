namespace KickStudio.Core.Basic;

/// <summary>A decimal number or a text: a value without a range.</summary>
internal abstract record KsbOtherValue() : KsbValue(int.MinValue, int.MaxValue);

internal abstract record KsbDecimalValue : KsbOtherValue
{
    public override KsbKind Kind => KsbKind.Decimal;
}

internal sealed record KsbDecimalConstant(double Value) : KsbDecimalValue;

/// <summary>A whole number that takes part in decimal maths.</summary>
internal sealed record KsbToDecimal(KsbValue Operand) : KsbDecimalValue
{
    public override bool ReadsMemory => Operand.ReadsMemory;
}

/// <summary>A decimal number cut to a whole one: rounded down, and then the lowest 16 bits.</summary>
internal sealed record KsbToWhole(KsbValue Operand, int From, int To) : KsbValue(From, To)
{
    public override bool ReadsMemory => Operand.ReadsMemory;
}

/// <param name="Routine">The runtime routine that works out left and right, given in the ROM's order.</param>
internal sealed record KsbDecimalOperation(string Routine, KsbValue Left, KsbValue Right) : KsbDecimalValue
{
    public bool WorksEitherWay => Routine is "rt_num_add" or "rt_num_multiply";

    public override bool ReadsMemory => Left.ReadsMemory || Right.ReadsMemory;
}

/// <summary>A function with a decimal result.</summary>
/// <param name="Arguments">The values it works with.</param>
/// <param name="Load">Leaves the result in the ROM's place for the current number.</param>
internal sealed record KsbDecimalRoutine(IReadOnlyList<KsbValue> Arguments, Action<KsbGenerator> Load) : KsbDecimalValue
{
    /// <summary>True for INT, which changes nothing when the result becomes a whole number anyway.</summary>
    public bool RoundsDown { get; init; }

    public override bool ReadsMemory => Arguments.Any(a => a.ReadsMemory);
}

/// <summary>A comparison of decimal numbers or of texts.</summary>
/// <param name="Load">Leaves 0 in A when the sides are equal, 1 when the left one is more, and 255 when it is less.</param>
/// <param name="Operator">One of =, &lt;&gt;, &lt; and &gt;=. The other two have their sides swapped.</param>
internal sealed record KsbTestValue(IReadOnlyList<KsbValue> Arguments, Action<KsbGenerator> Load, KsbOperator Operator) : KsbValue(-1, 0)
{
    public override bool IsTruth => true;

    public override bool ReadsMemory => Arguments.Any(a => a.ReadsMemory);
}

internal abstract record KsbTextValue : KsbOtherValue
{
    public override KsbKind Kind => KsbKind.Text;
}

internal sealed record KsbTextConstant(byte[] Bytes) : KsbTextValue;

/// <summary>Texts put one after the other.</summary>
internal sealed record KsbJoinValue(IReadOnlyList<KsbValue> Parts) : KsbTextValue
{
    public override bool ReadsMemory => Parts.Any(a => a.ReadsMemory);
}

/// <summary>A function with a text for its result.</summary>
/// <param name="Arguments">The values it works with.</param>
/// <param name="Load">Adds the result to the text place with the given number.</param>
internal sealed record KsbTextRoutine(IReadOnlyList<KsbValue> Arguments, Action<KsbGenerator, int> Load) : KsbTextValue
{
    public override bool ReadsMemory => Arguments.Any(a => a.ReadsMemory);
}
