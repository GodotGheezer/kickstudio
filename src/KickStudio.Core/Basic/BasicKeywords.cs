namespace KickStudio.Core.Basic;

/// <summary>The keywords of Commodore BASIC V2, in the order of the ROM's own table. Token = $80 + index.</summary>
public static class BasicKeywords
{
    public const int FirstToken = 0x80;

    public static readonly string[] All =
    [
        "END", "FOR", "NEXT", "DATA", "INPUT#", "INPUT", "DIM", "READ", "LET", "GOTO", "RUN", "IF", "RESTORE", "GOSUB", "RETURN",
        "REM", "STOP", "ON", "WAIT", "LOAD", "SAVE", "VERIFY", "DEF", "POKE", "PRINT#", "PRINT", "CONT", "LIST", "CLR", "CMD",
        "SYS", "OPEN", "CLOSE", "GET", "NEW", "TAB(", "TO", "FN", "SPC(", "THEN", "NOT", "STEP", "+", "-", "*", "/", "^", "AND",
        "OR", ">", "=", "<", "SGN", "INT", "ABS", "USR", "FRE", "POS", "SQR", "RND", "LOG", "EXP", "COS", "SIN", "TAN", "ATN",
        "PEEK", "LEN", "STR$", "VAL", "ASC", "CHR$", "LEFT$", "RIGHT$", "MID$", "GO",
    ];

    /// <summary>END to NEW (and GO): the keywords that can start a statement.</summary>
    public static bool IsStatement(byte token) => token is >= FirstToken and <= 0xa2 or Go;

    public const byte Data = 0x83, Let = 0x88, Goto = 0x89, Run = 0x8a, If = 0x8b, Gosub = 0x8d, Rem = 0x8f, On = 0x91,
        Print = 0x99, Tab = 0xa3, To = 0xa4, Spc = 0xa6, Then = 0xa7, EqualSign = 0xb2, Go = 0xcb, Pi = 0xff;

    public static string Name(byte token) => All[token - FirstToken];
}
