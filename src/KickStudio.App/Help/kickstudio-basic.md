# KickStudio BASIC

A project whose entry file ends in `.ksb` is written in KickStudio BASIC. It looks like Commodore BASIC, but KickStudio converts it to Kick Assembler source, so it runs as machine code.

Choose **File > New KickStudio BASIC Project** to start one. **F5** builds the program and debugs it in VICE. For programs that the C64's own BASIC runs, see [BASIC V2](basic-v2.md).

The sample `examples/alien-dodge` is a complete game with sprites, a map, music and sound effects in about 60 lines. This is the first version. Decimal numbers, text variables, `INPUT` and files don't work yet, and neither do cartridges.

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

## Games

These commands use the pictures, maps, sprites, tunes and sounds you make in KickStudio's own editors. KickStudio puts the ones your program uses into memory by itself.

```
DIM X AS WORD, T AS BYTE
X = 172
SHOW TITLE
MUSIC THEME
WHILE NOT JOY(2, FIRE) : VSYNC : WEND
DRAW LEVEL, 1

play:
  VSYNC
  T = T + 1
  SPRITE 0, SPRITES.SHIP, X, 210
  SPRITE 1, SPRITES.ALIEN(T / 8), 100, T
  IF JOY(2, LEFT) AND X > 24 THEN X = X - 2
  IF JOY(2, RIGHT) AND X < 320 THEN X = X + 2
  IF HIT(0) THEN SOUND BOOM
  GOTO play
```

| Command | What it does |
| --- | --- |
| `SPRITE n, name, x, y` | Shows hardware sprite 0 to 7. An `x` of 24 to 343 and a `y` of 50 to 249 is on the screen |
| `SPRITE n, name(frame), x, y` | Shows a frame of an animation. Frames start at 0 and begin again after the last |
| `SPRITE n OFF`, `SPRITE OFF` | Hides one sprite, or all |
| `HIT(n)` | True when sprite `n` touches another sprite |
| `HITBG(n)` | True when sprite `n` touches the picture behind it |
| `SHOW name` | Shows a PETSCII screen or a bitmap |
| `DRAW name, row` | Clears the screen and draws a tile map, from the top row if you leave out `row` |
| `FLAGS(column, row)` | The flags of the tile drawn at a place on the screen |
| `MUSIC name`, `MUSIC OFF` | Starts a tune, or stops the music |
| `SOUND name` | Plays a sound effect |
| `JOY(port, direction)` | True while the joystick is held. The direction is `UP`, `DOWN`, `LEFT`, `RIGHT` or `FIRE` |
| `VSYNC` | Waits for the next frame, 50 a second on PAL and 60 on NTSC. A game loop with it runs at a steady speed |
| `RANDOM(n)` | A random whole number from 0 to `n` - 1 |
| `BORDER c`, `BACKGROUND c` | Sets a colour, 0 to 15 |
| `PRINT AT column, row; ...` | Prints at a place on the screen, counted from 0. End with `;` to stay on that line |

### Names of assets

An asset has its file name: `assets/title.bitmap.json` is `TITLE`. The sprites and animations of a sheet follow a dot, as in `SPRITES.SHIP`. With more than one song, write `SONG.TUNE` if two songs have a tune with the same name. The names show up while you type.

### Limits

- There are 8 sprites. Objects with several sprites don't work yet.
- Sprites are hidden while a bitmap shows.
- `HIT` and `HITBG` tell what happened between the last two `VSYNC`s.
- `DRAW` can't scroll, and `SHOW` can't show FLI pictures.
- After `DRAW`, `PRINT` uses the characters of the map's charset, so the letters have to be in it.
- Sprites and charsets share 8 KB. That is room for 96 sprites and a full charset.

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

The program, its assets, variables and arrays have to end below $d000. BASIC's ROM is switched off while the program runs, so code in an `ASM` block can't call it. You get an error when something doesn't fit.
