# KickStudio BASIC

A project whose entry file ends in `.ksb` is written in KickStudio BASIC. It looks like Commodore BASIC, but KickStudio converts it to Kick Assembler source, so it runs as machine code.

Choose **File > New KickStudio BASIC Project** to start one. **F5** builds the program and debugs it in VICE. For programs that the C64's own BASIC runs, see [BASIC V2](basic-v2.md).

This is the first version. Decimal numbers, text variables, `INPUT` and files don't work yet, and neither do cartridges.

```
' Count in the corner of the screen.
CONST SCREEN = 1024
DIM X AS BYTE

loop:
  FOR X = 48 TO 57
    POKE SCREEN, X
  NEXT
  GOTO loop
```

## Variables have types

| Declaration | Holds |
| --- | --- |
| `DIM X AS BYTE` | 0 to 255. The fastest type |
| `DIM S AS WORD` | 0 to 65535 |
| `DIM D AS INTEGER` | -32768 to 32767 |
| `D%` | The same as `INTEGER`, without a `DIM` |
| `DIM A(4) AS BYTE` | An array with the items 0 to 4 |
| `DIM M(20, 10) AS WORD` | An array with two dimensions |

`DIM X, Y AS BYTE` gives both variables the type. Variables start at zero. `CONST SPEED = 2` gives a fixed number a name and takes no memory.

- Whole-number maths uses 16 bits and is then cut to fit. With X=200 and Y=100, `(X + Y) / 2` is 150.
- A number that is too big wraps around: a `BYTE` at 255 plus 1 becomes 0.
- Division drops the fraction. Dividing by zero gives the largest number instead of an error.
- An array index that you work out is not checked while the program runs. One outside the array reads or changes other memory.

## Differences from BASIC V2

- Line numbers are optional. A label such as `play:` at the start of a line works with `GOTO play` and `GOSUB play`.
- Words need spaces between them, and the whole name of a variable counts. `SCORE` is a fine name.
- Capital and small letters mean the same.
- Numbers can be hexadecimal (`$D020`) or binary (`%00011000`). A comment starts with `'` or `REM`.
- After a `FOR` loop, the variable keeps the last value the loop used. The step has to be a fixed number.
- `AND` and `OR` between comparisons skip the right side when the left side decides the result.
- Empty delay loops finish much faster than in BASIC V2.

## Blocks

```
IF LIVES = 0 THEN
  GOSUB game_over
ELSE IF SCORE > 1000 THEN
  LEVEL = LEVEL + 1
ELSE
  GOSUB move
END IF

WHILE PEEK(197) = 64
WEND
```

`IF X = 5 THEN GOTO play` on one line works as in BASIC V2, and can have an `ELSE` on the same line.

## Commands

| Command | What it does |
| --- | --- |
| `PRINT`, `?` | Prints text in quotes, numbers, `CHR$(n)`, `TAB(n)` and `SPC(n)`, with `;` and `,` as in BASIC V2. Colour and cursor keys go in braces, as on the [BASIC V2](basic-v2.md) page |
| `FOR`, `NEXT`, `STEP` | A loop. With a `BYTE` it can go all the way to 255 or down to 0 |
| `GOTO`, `GOSUB`, `RETURN`, `ON` | Jumps and subroutines |
| `POKE`, `PEEK`, `WAIT` | Memory |
| `SYS address` | Calls machine code. Registers are not passed through 780 to 783 |
| `DATA`, `READ`, `RESTORE` | Fixed numbers. `RESTORE label` continues with the `DATA` after a label |
| `ABS`, `SGN`, `INT` | Functions |
| `END`, `STOP` | Ends the program and goes back to `READY` |

## Assembly code

Everything between `ASM` and `END ASM`, each on a line of its own, goes to Kick Assembler as it is:

```
DIM X AS BYTE
ASM
    lda VIC_RASTER
    sta var_x
END ASM
PRINT X
```

| In BASIC | In assembly code |
| --- | --- |
| `X` | `var_x`. A `WORD` or `INTEGER` has its low byte first |
| `D%` | `var_d_int` |
| An array `A` of bytes | `var_a` |
| An array `W` of words, up to 256 items | `var_w_lo` and `var_w_hi`, the low bytes and the high bytes |
| `CONST SPEED` | `const_speed` |
| `play:` | `lbl_play` |

The names of the hardware registers are there too, as on the [generated labels](labels.md) page. The program uses zero page $57 to $6f.

## Finding mistakes

Mistakes show while you type, on the line they are in, including those in assembly code. KickStudio also warns about comparisons that are never or always true, such as `IF X < 0` with a `BYTE`, and fixed numbers that don't fit.

Breakpoints go on BASIC lines. **Step Into** and **Step Over** run to the next BASIC line, and inside an `ASM` block to the next instruction. See [Debugging](debugging.md).

## The generated code

The build writes the converted program to `build/basic`, with each BASIC line as a comment above its code. The file is replaced on every build.

To go on in assembly, choose **Build > Export as Kick Assembler** and save a copy. Changes to the copy don't go back into the BASIC program.

The program, its variables and arrays have to end below $a000, where BASIC's ROM begins. You get an error when they don't fit.
