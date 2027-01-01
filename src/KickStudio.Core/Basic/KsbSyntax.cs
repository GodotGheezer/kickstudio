namespace KickStudio.Core.Basic;

/// <summary>A position in a .ksb file. Lines and columns are 1-based.</summary>
internal readonly record struct KsbSpan(int Line, int Column, int EndColumn);

internal abstract record KsbExpression(KsbSpan Span);

internal sealed record KsbNumber(KsbSpan Span, double Value, bool IsDecimal = false) : KsbExpression(Span);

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

/// <summary>ON RASTER: a subroutine that runs whenever the picture gets to a line, or stops doing that.</summary>
/// <param name="Line">The raster line, or null for OFF.</param>
/// <param name="Target">The subroutine, or null for all of them.</param>
internal sealed record KsbRaster(KsbSpan Span, KsbExpression? Line, KsbTarget? Target) : KsbStatement(Span);

internal sealed record KsbReturn(KsbSpan Span) : KsbStatement(Span);

internal sealed record KsbEnd(KsbSpan Span) : KsbStatement(Span);

/// <param name="Items">Expressions, with null for a comma that moves to the next column. Semicolons leave no trace.</param>
/// <param name="At">The column and row to begin at, or null for where the cursor is.</param>
internal sealed record KsbPrint(KsbSpan Span, IReadOnlyList<KsbExpression?> Items, bool NewLine, (KsbExpression Column, KsbExpression Row)? At = null) : KsbStatement(Span)
{
    /// <summary>The number of the file for PRINT# and CMD, or null for the screen.</summary>
    public KsbExpression? File { get; init; }

    /// <summary>True for CMD, which leaves the output going to the file.</summary>
    public bool StaysOpen { get; init; }
}

/// <param name="File">The number of the file for INPUT#, or null for the keyboard.</param>
internal sealed record KsbInput(KsbSpan Span, KsbExpression? File, KsbText? Prompt, IReadOnlyList<KsbExpression> Targets) : KsbStatement(Span);

/// <param name="File">The number of the file for GET#, or null for the keyboard.</param>
internal sealed record KsbGet(KsbSpan Span, KsbExpression? File, IReadOnlyList<KsbExpression> Targets) : KsbStatement(Span);

internal sealed record KsbOpen(KsbSpan Span, KsbExpression File, KsbExpression? Device, KsbExpression? Channel, KsbExpression? Name) : KsbStatement(Span);

internal sealed record KsbClose(KsbSpan Span, KsbExpression File) : KsbStatement(Span);

internal sealed record KsbLoad(KsbSpan Span, KsbExpression Name, KsbExpression? Device, KsbExpression? Channel) : KsbStatement(Span);

internal sealed record KsbSave(KsbSpan Span, KsbExpression Name, KsbExpression Device, KsbExpression First, KsbExpression Last) : KsbStatement(Span);

/// <summary>SAVE GAME, or LOAD GAME when <paramref name="Load"/> is true.</summary>
/// <param name="Items">The variables, and for each whether it is a whole array.</param>
internal sealed record KsbSaveGame(KsbSpan Span, bool Load, IReadOnlyList<(KsbTarget Name, bool IsArray)> Items) : KsbStatement(Span);

/// <summary>CLR, or RUN when <paramref name="Restart"/> is true.</summary>
internal sealed record KsbClear(KsbSpan Span, bool Restart) : KsbStatement(Span);

/// <summary>DEF FN. It gives its function a meaning wherever it stands, so nothing happens when the program gets to it.</summary>
internal sealed record KsbDefine(KsbSpan Span, KsbTarget Name, KsbTarget Parameter, KsbExpression Body) : KsbStatement(Span);

internal sealed record KsbData(KsbSpan Span, IReadOnlyList<KsbExpression> Items) : KsbStatement(Span);

internal sealed record KsbRead(KsbSpan Span, IReadOnlyList<KsbExpression> Targets) : KsbStatement(Span);

internal sealed record KsbRestore(KsbSpan Span, KsbTarget? Target) : KsbStatement(Span);

internal sealed record KsbSys(KsbSpan Span, KsbExpression Address) : KsbStatement(Span);

internal sealed record KsbWait(KsbSpan Span, KsbExpression Address, KsbExpression Mask, KsbExpression? Flip) : KsbStatement(Span);

/// <param name="Number">The hardware sprite, or null for all of them.</param>
internal sealed record KsbSpriteOff(KsbSpan Span, KsbExpression? Number) : KsbStatement(Span);

/// <summary>SPRITE COLORS: the two colors that all multicolor sprites share.</summary>
internal sealed record KsbSpriteColors(KsbSpan Span, KsbExpression First, KsbExpression Second) : KsbStatement(Span);

/// <summary>SPRITE n COLOR.</summary>
/// <param name="Color">The sprite's own color, or null for the one from the sheet.</param>
internal sealed record KsbSpriteColor(KsbSpan Span, KsbExpression Number, KsbExpression? Color) : KsbStatement(Span);

/// <summary>SPRITE n SIZE. Each of the two is 1, or 2 for double.</summary>
internal sealed record KsbSpriteSize(KsbSpan Span, KsbExpression Number, KsbExpression Width, KsbExpression Height) : KsbStatement(Span);

/// <summary>SPRITE n BEHIND.</summary>
internal sealed record KsbSpriteBehind(KsbSpan Span, KsbExpression Number, bool On) : KsbStatement(Span);

/// <summary>MOUSE ON and MOUSE OFF.</summary>
/// <param name="Port">The port of the mouse, or null for OFF.</param>
internal sealed record KsbMouse(KsbSpan Span, KsbExpression? Port) : KsbStatement(Span);

/// <summary>MOUSE AT: puts the pointer somewhere.</summary>
internal sealed record KsbMouseAt(KsbSpan Span, KsbExpression X, KsbExpression Y) : KsbStatement(Span);

/// <summary>MOUSE LIMIT: left, top, right and bottom of the area the pointer stays in.</summary>
internal sealed record KsbMouseLimit(KsbSpan Span, IReadOnlyList<KsbExpression> Places) : KsbStatement(Span);

/// <param name="Picture">A sprite, an object of several sprites or an animation.</param>
/// <param name="Frame">The picture of an animation, for a <paramref name="Picture"/> that is one.</param>
internal sealed record KsbSprite(KsbSpan Span, KsbExpression Number, KsbTarget Picture, KsbExpression? Frame, KsbExpression X, KsbExpression Y) : KsbStatement(Span);

/// <summary>LOAD PART.</summary>
internal sealed record KsbLoadPart(KsbSpan Span, KsbTarget Part) : KsbStatement(Span);

/// <summary>PART and END PART around code that is in memory with the assets of a part.</summary>
internal sealed record KsbPartCode(KsbSpan Span, KsbTarget Part, List<KsbStatement> Body) : KsbStatement(Span);

/// <param name="Rows">How many rows of a bitmap to show, with text below, or null for all of it.</param>
internal sealed record KsbShow(KsbSpan Span, KsbTarget Picture, KsbExpression? Rows) : KsbStatement(Span);

/// <summary>PATCH: cells of a second version of a bitmap go to the same place of the one on the screen.</summary>
/// <param name="Area">The column, the row, the width and the height.</param>
internal sealed record KsbPatch(KsbSpan Span, KsbTarget Picture, IReadOnlyList<KsbExpression> Area) : KsbStatement(Span);

internal sealed record KsbDraw(KsbSpan Span, KsbTarget Map, KsbExpression? Row) : KsbStatement(Span);

/// <summary>SCROLL: which pixel of the map goes to the corner.</summary>
internal sealed record KsbScrollTo(KsbSpan Span, KsbExpression X, KsbExpression? Y) : KsbStatement(Span);

/// <summary>TILE(column, row) = tile, which changes the map.</summary>
internal sealed record KsbPutTile(KsbSpan Span, KsbExpression Column, KsbExpression Row, KsbExpression Tile) : KsbStatement(Span);

/// <param name="Tune">The tune to start, or null to stop the music.</param>
internal sealed record KsbMusic(KsbSpan Span, KsbTarget? Tune) : KsbStatement(Span);

/// <param name="On">True to hold the effect, false to let a held one go, or null to play it once.</param>
internal sealed record KsbSound(KsbSpan Span, KsbTarget Effect, bool? On) : KsbStatement(Span);

internal sealed record KsbVsync(KsbSpan Span) : KsbStatement(Span);

/// <param name="Border">True for BORDER, false for BACKGROUND.</param>
/// <param name="Colors">One color. BACKGROUND can have up to three more, which characters share.</param>
internal sealed record KsbColor(KsbSpan Span, bool Border, IReadOnlyList<KsbExpression> Colors) : KsbStatement(Span);

/// <summary>An ASM block. The lines are passed to Kick Assembler as they are.</summary>
/// <param name="FirstLine">The line in the .ksb file of the first of <paramref name="Lines"/>.</param>
internal sealed record KsbAsm(KsbSpan Span, int FirstLine, IReadOnlyList<string> Lines) : KsbStatement(Span);

internal enum KsbType
{
    Byte,
    Word,
    Integer,
    Decimal,
    Text,
}

/// <param name="Sizes">The highest index of each dimension, or null for a plain variable.</param>
/// <param name="Type">Null when the declaration gives none.</param>
internal sealed record KsbDeclaration(KsbSpan Span, string Name, IReadOnlyList<KsbExpression>? Sizes, KsbType? Type);

internal sealed record KsbConstant(KsbSpan Span, string Name, KsbExpression Value);

/// <summary>PART: assets that are in memory together, and only while the program uses them.</summary>
/// <param name="Assets">Names of assets. One with an asterisk at its end stands for all that begin like it.</param>
internal sealed record KsbPart(KsbTarget Name, IReadOnlyList<KsbTarget> Assets);

internal sealed class KsbSource
{
    public List<KsbStatement> Statements { get; } = [];

    /// <summary>Every DIM, wherever it stands: variables exist before the program starts.</summary>
    public List<KsbDeclaration> Declarations { get; } = [];

    public List<KsbConstant> Constants { get; } = [];

    public List<KsbDefine> Functions { get; } = [];

    public List<KsbSub> Subs { get; } = [];

    /// <summary>True when the program makes zones. Otherwise ZONE is an array like any other.</summary>
    public bool HasZones { get; set; }

    /// <summary>Every PART line, in order. Several can add to one part.</summary>
    public List<KsbPart> Parts { get; } = [];

    /// <summary>The sprite sheets from every STREAM line.</summary>
    public List<KsbTarget> Streams { get; } = [];

    /// <summary>The highest sprite number from DIM SPRITE, or null for the eight that every program has.</summary>
    public KsbExpression? LastSprite { get; set; }

    /// <summary>True when HIT is used for one sprite, and for two.</summary>
    public (bool One, bool Two) Hits { get; set; }

    /// <summary>True when CMD can send what PRINT writes to a file.</summary>
    public bool HasCmd { get; set; }
}
