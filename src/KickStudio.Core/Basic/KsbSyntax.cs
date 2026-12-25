namespace KickStudio.Core.Basic;

/// <summary>A position in a .ksb file. Lines and columns are 1-based.</summary>
internal readonly record struct KsbSpan(int Line, int Column, int EndColumn);

internal abstract record KsbExpression(KsbSpan Span);

internal sealed record KsbNumber(KsbSpan Span, long Value) : KsbExpression(Span);

internal sealed record KsbText(KsbSpan Span, byte[] Bytes) : KsbExpression(Span);

internal sealed record KsbName(KsbSpan Span, string Name) : KsbExpression(Span);

/// <summary>An array item or a function call: a name with something in brackets.</summary>
internal sealed record KsbCall(KsbSpan Span, string Name, IReadOnlyList<KsbExpression> Arguments) : KsbExpression(Span);

/// <param name="Operator">"-" or "NOT".</param>
internal sealed record KsbUnary(KsbSpan Span, string Operator, KsbExpression Operand) : KsbExpression(Span);

internal sealed record KsbBinary(KsbSpan Span, string Operator, KsbExpression Left, KsbExpression Right) : KsbExpression(Span);

internal abstract record KsbStatement(KsbSpan Span);

internal sealed record KsbLabel(KsbSpan Span, string Name) : KsbStatement(Span);

/// <param name="Target">A <see cref="KsbName"/>, or a <see cref="KsbCall"/> for an array item.</param>
internal sealed record KsbAssign(KsbSpan Span, KsbExpression Target, KsbExpression Value) : KsbStatement(Span);

internal sealed record KsbPoke(KsbSpan Span, KsbExpression Address, KsbExpression Value) : KsbStatement(Span);

internal sealed record KsbIf(KsbSpan Span, KsbExpression Condition, List<KsbStatement> Then) : KsbStatement(Span)
{
    public List<KsbStatement>? Else { get; set; }
}

internal sealed record KsbFor(KsbSpan Span, KsbName Variable, KsbExpression First, KsbExpression Last, KsbExpression? Step, List<KsbStatement> Body) : KsbStatement(Span)
{
    public KsbSpan NextSpan { get; set; } = Span;
}

internal sealed record KsbWhile(KsbSpan Span, KsbExpression Condition, List<KsbStatement> Body) : KsbStatement(Span)
{
    public KsbSpan WendSpan { get; set; } = Span;
}

internal sealed record KsbTarget(KsbSpan Span, string Name);

/// <param name="Subroutine">True for GOSUB, false for GOTO.</param>
internal sealed record KsbJump(KsbSpan Span, KsbTarget Target, bool Subroutine) : KsbStatement(Span);

internal sealed record KsbOn(KsbSpan Span, KsbExpression Value, IReadOnlyList<KsbTarget> Targets, bool Subroutine) : KsbStatement(Span);

internal sealed record KsbReturn(KsbSpan Span) : KsbStatement(Span);

internal sealed record KsbEnd(KsbSpan Span) : KsbStatement(Span);

/// <param name="Items">Expressions, with null for a comma that moves to the next column. Semicolons leave no trace.</param>
internal sealed record KsbPrint(KsbSpan Span, IReadOnlyList<KsbExpression?> Items, bool NewLine) : KsbStatement(Span);

internal sealed record KsbData(KsbSpan Span, IReadOnlyList<KsbExpression> Items) : KsbStatement(Span);

internal sealed record KsbRead(KsbSpan Span, IReadOnlyList<KsbExpression> Targets) : KsbStatement(Span);

internal sealed record KsbRestore(KsbSpan Span, KsbTarget? Target) : KsbStatement(Span);

internal sealed record KsbSys(KsbSpan Span, KsbExpression Address) : KsbStatement(Span);

internal sealed record KsbWait(KsbSpan Span, KsbExpression Address, KsbExpression Mask, KsbExpression? Flip) : KsbStatement(Span);

/// <summary>An ASM block. The lines are passed to Kick Assembler as they are.</summary>
/// <param name="FirstLine">The line in the .ksb file of the first of <paramref name="Lines"/>.</param>
internal sealed record KsbAsm(KsbSpan Span, int FirstLine, IReadOnlyList<string> Lines) : KsbStatement(Span);

internal enum KsbType
{
    Byte,
    Word,
    Integer,
}

/// <param name="Sizes">The highest index of each dimension, or null for a plain variable.</param>
/// <param name="Type">Null when the declaration gives none.</param>
internal sealed record KsbDeclaration(KsbSpan Span, string Name, IReadOnlyList<KsbExpression>? Sizes, KsbType? Type);

internal sealed record KsbConstant(KsbSpan Span, string Name, KsbExpression Value);

internal sealed class KsbSource
{
    public List<KsbStatement> Statements { get; } = [];

    /// <summary>Every DIM, wherever it stands: variables exist before the program starts.</summary>
    public List<KsbDeclaration> Declarations { get; } = [];

    public List<KsbConstant> Constants { get; } = [];
}
