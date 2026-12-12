namespace KickStudio.Core.Language;

public enum KeywordKind
{
    Mnemonic,
    IllegalMnemonic,
    Mnemonic65C02,
    MnemonicDtv,
    Directive,
    PreprocessorDirective,
    Function,
    Constant,
    ColorConstant,
}

public sealed record KeywordInfo(string Name, KeywordKind Kind, string Description, string? Example = null);

/// <summary>
/// Kick Assembler 5.x vocabulary, taken from the reference appendix of the 5.25 manual.
/// This is the single source for highlighting, completion and hover help.
/// </summary>
public static class KickAssLanguage
{
    public static readonly string[] StandardMnemonics =
    [
        "adc", "and", "asl", "bcc", "bcs", "beq", "bit", "bmi", "bne", "bpl", "brk", "bvc", "bvs", "clc",
        "cld", "cli", "clv", "cmp", "cpx", "cpy", "dec", "dex", "dey", "eor", "inc", "inx", "iny", "jmp",
        "jsr", "lda", "ldx", "ldy", "lsr", "nop", "ora", "pha", "php", "pla", "plp", "rol", "ror", "rti",
        "rts", "sbc", "sec", "sed", "sei", "sta", "stx", "sty", "tax", "tay", "tsx", "txa", "txs", "tya",
    ];

    public static readonly string[] IllegalMnemonics =
    [
        "ahx", "alr", "anc", "anc2", "arr", "axs", "dcp", "isc", "las", "lax", "rla", "rra", "sax", "sbc2",
        "shx", "shy", "slo", "sre", "tas", "xaa",
    ];

    public static readonly string[] Mnemonics65C02 =
    [
        "bra", "phx", "phy", "plx", "ply", "stp", "stz", "trb", "tsb", "wai",
        "bbr0", "bbr1", "bbr2", "bbr3", "bbr4", "bbr5", "bbr6", "bbr7",
        "bbs0", "bbs1", "bbs2", "bbs3", "bbs4", "bbs5", "bbs6", "bbs7",
        "rmb0", "rmb1", "rmb2", "rmb3", "rmb4", "rmb5", "rmb6", "rmb7",
        "smb0", "smb1", "smb2", "smb3", "smb4", "smb5", "smb6", "smb7",
    ];

    public static readonly string[] DtvMnemonics = ["bra", "sac", "sir"];

    public static readonly KeywordInfo[] Directives =
    [
        D(".align", "Aligns the program counter to a multiple of the given value.", ".align $100"),
        D(".assert", "Asserts that an expression has the expected value.", ".assert \"Add\", 2+3, 5"),
        D(".asserterror", "Asserts that an expression gives an error.", ".asserterror \"Div\", 1/false"),
        D(".break", "Puts a breakpoint at the current address in the debug output.", ".break"),
        D(".by", "Alias for .byte.", ".by $01,$02"),
        D(".byte", "Outputs bytes.", ".byte $01,$02,$03"),
        D(".const", "Defines a constant.", ".const BORDER = $d020"),
        D(".cpu", "Selects the instruction set: _6502NoIllegals, _6502, dtv or _65c02.", ".cpu _65c02"),
        D(".define", "Defines a preprocessor symbol inside a block.", ".define DEBUG { }"),
        D(".disk", "Creates a D64 disk image with the given files.", ".disk [filename=\"game.d64\"] { }"),
        D(".dw", "Alias for .dword.", ".dw $12345678"),
        D(".dword", "Outputs 32-bit values.", ".dword $12345678"),
        D(".encoding", "Sets the character encoding used by .text.", ".encoding \"screencode_mixed\""),
        D(".enum", "Defines a series of constants.", ".enum {on, off}"),
        D(".error", "Stops assembling with an error message.", ".error \"Not supported\""),
        D(".errorif", "Gives an error if the condition is true.", ".errorif x>10, \"Too big\""),
        D(".eval", "Evaluates a script expression.", ".eval x = x + 1"),
        D(".file", "Writes segments to a file.", ".file [name=\"part.prg\", segments=\"Code\"]"),
        D(".filemodify", "Applies a modifier to the whole output file.", ".filemodify Encrypt(33)"),
        D(".filenamespace", "Puts the rest of the file in a namespace.", ".filenamespace myspace"),
        D(".fill", "Fills memory with values from an expression.", ".fill 256, sin(toRadians(i*360/256))*127"),
        D(".fillword", "Fills memory with 16-bit values from an expression.", ".fillword 8, i*40"),
        D(".for", "Loops over a block of code.", ".for (var i=0; i<8; i++) { }"),
        D(".function", "Defines a script function.", ".function area(w,h) { .return w*h }"),
        D(".if", "Assembles a block if the condition is true.", ".if (DEBUG) { }"),
        D(".import", "Imports a file of the given type (source, binary, c64, text).", ".import binary \"music.bin\""),
        D(".importonce", "Skips the file if it has already been imported.", ".importonce"),
        D(".label", "Defines a label at an address.", ".label screen = $0400"),
        D(".lohifill", "Fills a lo/hi byte table pair from an expression.", ".lohifill 25, screen + i*40"),
        D(".macro", "Defines a macro.", ".macro SetBorder(c) { lda #c\n sta $d020 }"),
        D(".memblock", "Starts a named memory block.", ".memblock \"Sprites\""),
        D(".modify", "Applies a modifier to the bytes of a block.", ".modify Encrypt(33) { }"),
        D(".namespace", "Starts a namespace block.", ".namespace player { }"),
        D(".pc", "Sets the program counter (same as *=).", ".pc = $1000 \"Code\""),
        D(".plugin", "Loads a Java plugin.", ".plugin \"my.Plugin\""),
        D(".print", "Prints a message during the last pass.", ".print \"size=\" + size"),
        D(".printnow", "Prints a message in every pass.", ".printnow \"pass\""),
        D(".pseudocommand", "Defines a pseudo command.", ".pseudocommand mov src:tar { }"),
        D(".pseudopc", "Assembles a block as if it ran at another address.", ".pseudopc $c000 { }"),
        D(".return", "Returns a value from a function.", ".return x*2"),
        D(".segment", "Switches to a segment.", ".segment Code"),
        D(".segmentdef", "Defines a segment.", ".segmentdef Code [start=$0810]"),
        D(".segmentout", "Outputs the bytes of other segments here.", ".segmentout [segments=\"Data\"]"),
        D(".struct", "Defines a structure type.", ".struct Point {x,y}"),
        D(".te", "Alias for .text.", ".te \"hello\""),
        D(".text", "Outputs text bytes using the current encoding.", ".text \"hello\""),
        D(".var", "Defines a variable.", ".var x = 0"),
        D(".watch", "Adds a watch on an address in the debug output.", ".watch $d020"),
        D(".while", "Repeats a block while the condition is true.", ".while (i<10) { }"),
        D(".wo", "Alias for .word.", ".wo $1234"),
        D(".word", "Outputs 16-bit values (little endian).", ".word $1234, start"),
        D(".zp", "Defines zero page variables.", ".zp { counter: .byte 0 }"),
    ];

    public static readonly KeywordInfo[] PreprocessorDirectives =
    [
        P("#define", "Defines a preprocessor symbol.", "#define DEBUG"),
        P("#elif", "Else-if for a preprocessor #if block.", "#elif TEST"),
        P("#else", "Starts the else part of a preprocessor #if block.", "#else"),
        P("#endif", "Ends a preprocessor #if block.", "#endif"),
        P("#if", "Discards the code that follows if the condition is false.", "#if !DEBUG"),
        P("#import", "Imports another source file.", "#import \"file2.asm\""),
        P("#importif", "Imports a source file if the condition is true.", "#importif !DEBUG \"file2.asm\""),
        P("#importonce", "Skips this file if it has already been imported.", "#importonce"),
        P("#undef", "Removes a preprocessor symbol.", "#undef DEBUG"),
    ];

    public static readonly string[] Functions =
    [
        // Math
        "abs", "acos", "asin", "atan", "atan2", "cbrt", "ceil", "cos", "cosh", "exp", "expm1", "floor",
        "hypot", "IEEEremainder", "log", "log10", "log1p", "max", "min", "mod", "pow", "random", "round",
        "signum", "sin", "sinh", "sqrt", "tan", "tanh", "toDegrees", "toRadians",
        // Values and conversion
        "toIntString", "toBinaryString", "toOctalString", "toHexString", "asNumber", "asBoolean",
        "charAt", "size", "substring", "string", "getType",
        // Data structures
        "Hashtable", "List", "Vector", "Matrix", "RotationMatrix", "ScaleMatrix", "MoveMatrix", "PerspectiveMatrix",
        // Files
        "LoadBinary", "LoadSid", "LoadPicture", "createFile", "getPath", "getFilename",
    ];

    public static readonly string[] Constants =
    [
        "PI", "E", "true", "false", "null", "cmdLineVars",
        "AT_ABSOLUTE", "AT_ABSOLUTEX", "AT_ABSOLUTEY", "AT_IMMEDIATE", "AT_INDIRECT", "AT_IZEROPAGEX",
        "AT_IZEROPAGEY", "AT_NONE", "AT_ZEROPAGE", "AT_ZEROPAGEX", "AT_ZEROPAGEY",
        "BF_C64FILE", "BF_BITMAP_SINGLECOLOR", "BF_KOALA", "BF_FLI",
    ];

    public static readonly string[] ColorConstants =
    [
        "BLACK", "WHITE", "RED", "CYAN", "PURPLE", "GREEN", "BLUE", "YELLOW", "ORANGE", "BROWN",
        "LIGHT_RED", "DARK_GRAY", "DARK_GREY", "GRAY", "GREY", "LIGHT_GREEN", "LIGHT_BLUE", "LIGHT_GRAY", "LIGHT_GREY",
    ];

    /// <summary>Macros defined in Kick Assembler's autoinclude file.</summary>
    public static readonly string[] BuiltInMacros = ["BasicUpstart", "BasicUpstart2"];

    public static IEnumerable<string> AllMnemonics =>
        StandardMnemonics.Concat(IllegalMnemonics).Concat(Mnemonics65C02).Concat(DtvMnemonics).Distinct();

    private static KeywordInfo D(string name, string description, string example) =>
        new(name, KeywordKind.Directive, description, example);

    private static KeywordInfo P(string name, string description, string example) =>
        new(name, KeywordKind.PreprocessorDirective, description, example);
}
