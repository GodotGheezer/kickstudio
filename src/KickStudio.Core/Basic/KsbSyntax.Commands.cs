namespace KickStudio.Core.Basic;

/// <summary>SUB: a command of the program's own, up to END SUB.</summary>
/// <param name="Parameters">The variables that get the values of a call. They only exist inside it.</param>
internal sealed record KsbSub(KsbSpan Span, KsbTarget Name, IReadOnlyList<KsbDeclaration> Parameters, List<KsbStatement> Body) : KsbStatement(Span)
{
    public KsbSpan EndSpan { get; set; } = Span;
}

/// <summary>A call of a SUB, which is its name with the values behind it.</summary>
internal sealed record KsbSubCall(KsbSpan Span, KsbTarget Name, IReadOnlyList<KsbExpression> Arguments) : KsbStatement(Span);

internal sealed record KsbSelect(KsbSpan Span, KsbExpression Value, List<KsbCase> Cases) : KsbStatement(Span);

/// <param name="Values">What the value is compared with. One with a second number is a range. Null for CASE ELSE.</param>
internal sealed record KsbCase(KsbSpan Span, IReadOnlyList<(KsbExpression First, KsbExpression? Last)>? Values, List<KsbStatement> Body);

/// <summary>PRINT WRAP.</summary>
/// <param name="Place">The column, the row and the width.</param>
/// <param name="StaysThere">True with a semicolon at the end, which leaves the cursor behind the text.</param>
internal sealed record KsbPrintWrap(KsbSpan Span, IReadOnlyList<KsbExpression> Place, bool Center, IReadOnlyList<KsbExpression> Items, bool StaysThere) : KsbStatement(Span);

/// <param name="Charset">The font for PRINT, or null for the C64's own.</param>
internal sealed record KsbCharset(KsbSpan Span, KsbTarget? Charset) : KsbStatement(Span);

/// <param name="Places">Left, top, right and bottom.</param>
internal sealed record KsbZone(KsbSpan Span, KsbExpression Number, IReadOnlyList<KsbExpression> Places) : KsbStatement(Span);

/// <param name="Number">The zone, or null for all of them.</param>
internal sealed record KsbZoneOff(KsbSpan Span, KsbExpression? Number) : KsbStatement(Span);

internal sealed record KsbPause(KsbSpan Span, KsbExpression Frames) : KsbStatement(Span);

/// <summary>KEY with a fixed key.</summary>
/// <param name="Code">The key's number in <see cref="KsbKeys"/>.</param>
internal sealed record KsbKey(KsbSpan Span, int Code) : KsbExpression(Span);
