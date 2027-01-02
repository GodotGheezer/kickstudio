# KickStudio BASIC

A project whose entry file ends in `.ksb` is written in KickStudio BASIC. It looks like Commodore BASIC, but KickStudio converts it to Kick Assembler source, so it runs as machine code.

Choose **File > New KickStudio BASIC Project** to start one. **F5** builds the program and debugs it in VICE. For programs that the C64's own BASIC runs, see [BASIC V2](basic-v2.md).

The sample `examples/kickstudio-basic/alien-dodge` is a complete game with sprites, a map, music and sound effects in about 60 lines. A program can be a PRG, be on a disk, or be a [cartridge](#cartridges).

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
| `X` | A decimal number, as in BASIC V2. It needs no `DIM` |
| `A$` | Text of up to 255 characters. It needs no `DIM` |
| `DIM X AS BYTE` | 0 to 255. The fastest type |
| `DIM S AS WORD` | 0 to 65535 |
| `DIM D AS INTEGER` | -32768 to 32767 |
| `D%` | The same as `INTEGER`, without a `DIM` |
| `DIM A(4) AS BYTE` | An array with the items 0 to 4 |
| `DIM M(20, 10)`, `DIM N$(5)` | Arrays of decimal numbers and of text. Without a `DIM`, an array has the items 0 to 10 |

`DIM X, Y AS BYTE` gives both variables the type. Variables start at zero, or as empty text. `CONST SPEED = 2` and `CONST TITLE$ = "HI"` give fixed values a name.

Decimal math is the C64's own, with about nine digits, so it takes about as long as in BASIC V2. Give loop counters, positions and everything else that has to be fast a type.

### Whole numbers

`BYTE`, `WORD` and `INTEGER` variables, `PEEK`, `LEN`, `ASC` and the game functions are whole numbers. As long as a calculation only has those, it stays fast and follows these rules:

- It uses 16 bits and is then cut to fit. With X=200 and Y=100 as `BYTE`, `(X + Y) / 2` is 150.
- A number that is too big wraps around: a `BYTE` at 255 plus 1 becomes 0.
- Division drops the fraction. Dividing by zero gives the largest number instead of an error.

One decimal number makes it decimal math. With X=5 as `BYTE`, `X / 2` is 2 and `X / 2.0` is 2.5. Two fixed numbers such as `1 / 2` also keep their fraction. A decimal number that goes into a whole variable is rounded down.

An array index that you work out is not checked while the program runs. One outside the array reads or changes other memory.

## Differences from BASIC V2

- Line numbers are optional. A label such as `play:` at the start of a line works with `GOTO play` and `GOSUB play`.
- Words need spaces between them, and the whole name of a variable counts. `SCORE` is a fine name.
- Capital and small letters mean the same.
- Numbers can be hexadecimal (`$D020`) or binary (`%00011000`). A comment starts with `'` or `REM`.
- After a `FOR` loop with a `BYTE`, `WORD` or `INTEGER`, the variable keeps the last value the loop used, and the step has to be a fixed number. With a decimal variable, `FOR` works as in BASIC V2.
- A function made with `DEF FN` works in the whole program, also above its line, and each name can have one.
- `LOAD name, 8, 1` loads data and goes on with the next line. BASIC V2 begins the program again.
- `SAVE` saves memory, not the program: `SAVE name, 8, first, last`.
- The STOP key doesn't stop the program. STOP with RESTORE does.
- `LIST`, `NEW`, `CONT`, `VERIFY` and `USR` don't work.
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

`SELECT CASE` picks one of many cases, and `SUB` makes a command of your own, with values that it takes:

```
SELECT CASE LEVEL
  CASE 1 : SAY 7, "AN EASY ONE."
  CASE 2 TO 5, 8 : SAY 2, "BE CAREFUL."
  CASE ELSE : SAY 1, "GOOD LUCK."
END SELECT
END

SUB SAY(COLOR_NUMBER AS BYTE, TEXT$)
  POKE 646, COLOR_NUMBER
  PRINT WRAP 1, 19, 38; TEXT$
END SUB
```

See [SELECT CASE](basic-keywords.md#select-case-case-and-end-select) and [SUB](basic-keywords.md#sub-and-end-sub) for the details.

## Commands

This is an overview. [KickStudio BASIC keywords](basic-keywords.md) explains each of them in detail, with examples.

| Command | What it does |
| --- | --- |
| `PRINT`, `?` | Prints text and numbers, `TAB(n)` and `SPC(n)`, with `;` and `,` as in BASIC V2. Color and cursor keys go in braces, as on the [BASIC V2](basic-v2.md) page |
| `INPUT "NAME"; A$, X` | Asks for text or numbers, and asks again when a number is wrong |
| `GET A$` | The key that is pressed, or empty text |
| `KEY("W")` | True while a key is held, also several at once |
| `PRINT WRAP column, row, width; text` | Wraps text in a box, and centers it with `, CENTER` behind the width |
| `FOR`, `NEXT`, `STEP` | A loop. With a `BYTE` it can go all the way to 255 or down to 0 |
| `GOTO`, `GOSUB`, `RETURN`, `ON` | Jumps and subroutines |
| `SUB name(...)`, `END SUB` | Makes a command of your own |
| `SELECT CASE`, `CASE`, `END SELECT` | Picks one of many cases |
| `ENUM A, B, C` | Numbers a list of names, from 0 or from the number in front |
| `POKE`, `PEEK`, `WAIT` | Memory |
| `SYS address` | Calls machine code. Registers are not passed through 780 to 783 |
| `DATA`, `READ`, `RESTORE` | Fixed numbers and text. `RESTORE label` continues with the `DATA` after a label |
| `ABS`, `SGN`, `INT`, `SQR`, `SIN`, `COS`, `TAN`, `ATN`, `EXP`, `LOG`, `RND` | Functions for numbers, as in BASIC V2. `X ^ Y` is a power, and `π` is there too |
| `LEFT$`, `RIGHT$`, `MID$`, `LEN`, `ASC`, `CHR$`, `STR$`, `VAL` | Functions for text, as in BASIC V2. `+` joins texts, and `=`, `<` and `>` compare them |
| `DEF FNA(X) = X * X` | Makes a function for numbers |
| `TI`, `TI$`, `POS(0)`, `FRE(0)` | The clock, the cursor's column, and the memory that is free for text. `TI$ = "000000"` sets the clock |
| `CLR`, `RUN` | Empties all variables, or starts the program again |
| `END`, `STOP` | Ends the program and goes back to `READY` |

## Files

```
OPEN 1, 8, 2, "SCORES,S,W"
PRINT#1, NAME$
PRINT#1, SCORE
CLOSE 1

OPEN 1, 8, 2, "SCORES"
INPUT#1, NAME$, SCORE
CLOSE 1
```

| Command | What it does |
| --- | --- |
| `OPEN file, device, channel, name`, `CLOSE file` | Opens and closes a file. Device 8 is the disk drive and 4 the printer |
| `PRINT#file, ...` | Writes to a file, with the same rules as `PRINT` |
| `INPUT#file, ...` | Reads whole lines. A comma in the file separates two values |
| `GET#file, A$` | Reads one character |
| `ST` | 0 while there is more to read, and 64 at the end of the file |
| `CMD file` | Sends what `PRINT` writes to a file, up to the next `PRINT#` |
| `LOAD name, 8, 1` | Loads data to the address it was saved from |
| `LOAD name, 8` | Loads another program in place of this one and runs it |
| `SAVE name, 8, first, last` | Saves the memory from one address to another |
| `SAVE GAME ...`, `LOAD GAME ...` | Keep variables on a disk or in an EasyFlash cartridge. See [Saved games](#saved-games) |

To have a disk to write to, choose **D64** in **Build > Project Options**. A full build makes a new disk image, so files that the program wrote are gone after it.

## Cartridges

Choose **CRT** in **Build > Project Options** and one of these types. The cartridge copies the program to memory when the C64 starts, so everything works as it does from a disk. That takes less than a second, even for a big program.

| Type | Room |
| --- | --- |
| Normal 8K | 8,046 bytes for the program with its assets |
| Magic Desk | A program of any size |
| EasyFlash | A program of any size, and [saved games](#saving-on-an-easyflash) in the cartridge |

Real EasyFlash cartridges are written with EasyProg on the C64. Hold RUN/STOP or the Commodore key while the C64 starts to skip the cartridge and get to `READY`.

## Saved games

`SAVE GAME` and `LOAD GAME` keep high scores and saved games. They are the same for every output type: an EasyFlash has the saves in the cartridge itself, and all others write a file to the disk.

```
DIM LEVEL AS BYTE, LIVES AS BYTE, SCORES(9) AS WORD
LEVEL = 1 : LIVES = 3
LOAD GAME LEVEL, LIVES, SCORES()

next_level:
  LEVEL = LEVEL + 1
  SAVE GAME LEVEL, LIVES, SCORES()
  IF ST <> 0 THEN PRINT "NOT SAVED"
```

`LOAD GAME` changes nothing when there is no saved game, so put in what a new game begins with first. The rules for both commands are under [SAVE GAME and LOAD GAME](basic-keywords.md#save-game-and-load-game).

### Saving on a disk

- The file is on the drive that the program came from, or on drive 8. It has the name of the program with `.SAV` behind it.
- A save first goes to a file that ends in `.NEW`, and only takes the place of the one before when all of it is there. So nothing is lost when the disk is full or the C64 is switched off in between. The disk needs room for two saves.
- With a 1541, saving takes about 5 seconds, or 15 for 4,000 bytes. Loading takes less than a second, or 9 for 4,000 bytes. The program waits meanwhile, and the music goes on.
- All sprites are hidden while the drive works, and come back after it.
- `CLOSE` your own files on that drive first. Its command channel closes them all.
- A full build makes a new D64, so saves from the game before are gone after it.

### Saving on an EasyFlash

- **Save when something is worth saving**, such as at the end of a level or when the player asks for it, and never in every frame. Flash memory wears out: each of its 64 KB blocks can be erased at least 100,000 times.
- KickStudio makes that last. A save goes behind the one before, in turns in two blocks, and a block is only erased when it is full. With up to 58 bytes that is after 1,024 saves, and with 4,000 bytes after 16. Even with 4,000 bytes and a save every minute, it takes years of play without a break.
- A save takes a moment, and longer with more bytes: about half a second with 200 bytes, and five to eight seconds with 3,000. It only writes while the beam is outside the picture, because the VIC-II sees the cartridge instead of its memory for a moment with each byte. Without that, the picture would flicker. When a block is erased, everything stands still for about a second, also music and sprites. Save while nothing moves.
- The save before stays until the new one is complete, so nothing is lost when the C64 is switched off in between.
- The program and its parts have 896 KB of the cartridge's 1 MB. The rest is for the saves.
- `SAVE GAME` takes almost 2 KB of memory for its code.
- In VICE, saves stay in the cartridge file when you close VICE, and survive a reset. The next build makes a new file without them.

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
| `SPRITE n, name, x, y` | Shows sprite 0 to 7. For more, see [More than 8 sprites](#more-than-8-sprites). An `x` of 24 to 343 and a `y` of 50 to 249 is on the screen |
| `SPRITE n, name(frame), x, y` | Shows a frame of an animation. Frames start at 0 and begin again after the last |
| `SPRITE n, object, x, y` | Shows a figure of several sprites, which take the numbers from `n` on. An animation can have objects as its frames |
| `SPRITE n OFF`, `SPRITE OFF` | Hides one sprite, or all |
| `SPRITE n COLOR c`, `SPRITE n COLOR OFF` | Gives one sprite its own color, or the one from the sheet again |
| `SPRITE COLORS c, d` | Sets the two colors that all multicolor sprites share |
| `SPRITE n SIZE w, h` | Makes a sprite wider or taller: 1 is normal, 2 is double |
| `SPRITE n BEHIND ON`, `SPRITE n BEHIND OFF` | Puts a sprite behind the picture, or in front of it again |
| `HIT(n)` | True when sprite `n` touches another sprite |
| `HIT(a, b)` | True when sprites `a` and `b` touch |
| `HITBG(n)` | True when sprite `n` touches the picture behind it |
| `STREAM sheet` | Leaves a big sprite sheet in the cartridge, and copies each picture to memory when a sprite needs it |
| `SHOW name` | Shows a PETSCII screen or a bitmap |
| `SHOW name, rows` | Shows the first rows of a bitmap, with text below them |
| `PATCH name, column, row, width, height` | Copies some cells of another bitmap to the picture on the screen |
| `DRAW name, row` | Clears the screen and draws a tile map, from the top row if you leave out `row` |
| `SCROLL x, y` | Moves a map that is bigger than the screen. See [Maps that scroll](#maps-that-scroll) |
| `FLAGS(column, row)` | The flags of the tile drawn at a place on the screen |
| `TILE(column, row)` | The number of the tile there |
| `TILE(column, row) = n` | Puts another tile there. See [Changing a map](#changing-a-map) |
| `MUSIC name`, `MUSIC OFF` | Starts a tune, or stops the music |
| `SOUND name` | Plays a sound effect |
| `SOUND name ON`, `SOUND name OFF` | Holds a sound effect for as long as something happens, and lets it go. See [Sounds that last](#sounds-that-last) |
| `JOY(port, direction)` | True while the joystick is held. The direction is `UP`, `DOWN`, `LEFT`, `RIGHT` or `FIRE` |
| `PRESSED(port, direction)` | True once for each press |
| `MOUSE ON port`, `MOUSE OFF` | Follows a 1351 mouse in port 1 or 2, or stops that |
| `MOUSEX`, `MOUSEY` | Where the mouse pointer is, as `SPRITE` counts |
| `MOUSE AT x, y` | Puts the pointer somewhere |
| `MOUSE LIMIT left, top, right, bottom` | Keeps the pointer inside an area. See [MOUSE](basic-keywords.md#mouse) |
| `ZONE n, left, top, right, bottom` | Makes an area on the screen. `ZONE n OFF` takes it away, and `ZONE OFF` all |
| `ZONE(x, y)` | The number of the zone at a place, or 0. See [ZONE](basic-keywords.md#zone) |
| `PAUSE n` | Waits for a number of frames |
| `VSYNC` | Waits for the next frame, 50 a second on PAL and 60 on NTSC. A game loop with it runs at a steady speed |
| `ON RASTER line GOSUB label` | Runs a subroutine whenever the picture gets to a line. See [Raster lines](#raster-lines) |
| `ON RASTER OFF label`, `ON RASTER OFF` | Stops one of them, or all |
| `RANDOM(n)` | A random whole number from 0 to `n` - 1 |
| `BORDER c`, `BACKGROUND c` | Sets a color, 0 to 15 |
| `BACKGROUND c, d, e, f` | Also sets the colors that multicolor and ECM characters share. See [BORDER and BACKGROUND](basic-keywords.md#border-and-background) |
| `CHARSET name`, `CHARSET OFF` | `PRINT` uses a charset of the project, or the C64's own again |
| `PRINT AT column, row; ...` | Prints at a place on the screen, counted from 0. End with `;` to stay on that line |

### Names of assets

An asset has its file name: `assets/title.bitmap.json` is `TITLE`. The sprites, objects and animations of a sheet follow a dot, as in `SPRITES.SHIP`. With more than one song, write `SONG.TUNE` if two songs have a tune with the same name. The names show up while you type.

### Limits

- `HIT(n)` and `HITBG` tell what happened between the last two `VSYNC`s. `HIT(a, b)` looks at where the last `SPRITE` commands put the two. It compares the boxes around what is drawn in them, so it can be true for corners that only nearly touch.
- `SHOW` can't show FLI pictures.
- After `DRAW`, `PRINT` uses the characters of the map's charset, so the letters have to be in it.
- Sprites and charsets share 8 KB. That is room for 96 sprites and a full charset. For more, leave a sheet in the cartridge with [STREAM](basic-keywords.md#stream).

### More than 8 sprites

`DIM SPRITE(23)` gives a program sprites 0 to 23. The C64 has 8, so KickStudio uses each of them again further down the screen.

```
DIM SPRITE(23)
DIM I AS BYTE, Y(23) AS BYTE

fall:
  VSYNC
  FOR I = 0 TO 23
    Y(I) = Y(I) + 1
    SPRITE I, SPRITES.ALIEN(0), 30 + I * 12, Y(I)
  NEXT
  GOTO fall
```

- You can have fewer, such as `DIM SPRITE(11)` for 12.
- At most 8 sprites can be next to each other. When there are more at about the same height, the lowest of them are left out. Two full rows of 8 need 36 lines from one `y` to the next.
- The sprites show and move at `VSYNC`, and `COLOR`, `SIZE` and `BEHIND` work for all of them. One of double height keeps its place for 42 lines instead of 21.
- `HIT(n)` works like `HIT(a, b)` here, with boxes. `HITBG` doesn't work, but `FLAGS` tells what is on the map at a place.
- Moving 24 sprites and sorting them takes most of a frame. For smooth movement, move half of them in one frame and the other half in the next.

`examples/kickstudio-basic/helix` moves 14 sprites in every frame, with three raster bars behind them and music. That is about what fits in a frame on both PAL and NTSC.

### Maps that scroll

`DRAW` shows the top left corner of a map that is bigger than the screen. `SCROLL x, y` then moves it, so that the pixel at `x`, `y` of the map is in the corner. Leave out `y` for a map that only goes sideways.

```
DIM X AS WORD, CAMERA AS WORD
DRAW LEVEL, 1
PRINT AT 0, 0; "SCORE";

walk:
  VSYNC
  SCROLL CAMERA
  SPRITE 0, SPRITES.HERO, X - CAMERA + 31, 150
  IF JOY(2, LEFT) AND X > 0 THEN X = X - 2
  IF JOY(2, RIGHT) AND X < 1200 THEN X = X + 2
  IF X > 150 THEN CAMERA = X - 150 ELSE CAMERA = 0
  GOTO walk
```

- Call `SCROLL` once for each `VSYNC`. A place beyond the edge of the map shows the edge.
- A map that goes sideways can start at any row, and can end above the last one. The rows above and below it stay where they are, for a score or lives.
- A map with more than 25 rows of characters goes up and down too. It takes the whole screen, so put a score there with sprites.
- Pixel 0 of the picture is at sprite `x` 31. It is at sprite `y` 55 for a map that goes up and down, and at 51 + 8 times the map's first row for one that only goes sideways.
- While a map scrolls, `FLAGS(column, row)` and `TILE(column, row)` count from the corner of the map instead of the screen. The tile below the pixel at `X`, `Y` of the map is `FLAGS(X / 8, Y / 8)`.
- A map in which everything has the same color runs smoothly at up to 4 pixels a frame. With several colors it is 2, because the C64 has to move the colors too. Slow game code lowers that.
- `PRINT` only works on the rows that stay.
- The rows that stay flicker while the program uses a disk file.
- `SCROLL` takes 1 KB from the memory for sprites and charsets, which leaves 7 KB.

`examples/kickstudio-basic/coin-hills` is a game with such a map.

### Sounds that last

`SOUND name` plays an effect for its length. For an engine or a lift, `SOUND name ON` keeps it sounding until `SOUND name OFF` fades it out.

```
drive:
  VSYNC
  IF JOY(2, UP) THEN SOUND ENGINE ON ELSE SOUND ENGINE OFF
  GOTO drive
```

- You can use either in every frame. `ON` for a sound that is held already changes nothing, and neither does `OFF` for one that isn't.
- Another effect can take its voice for a moment. The held one comes back after it.
- Each of the three voices holds one effect.
- `MUSIC` leaves held sounds alone, so turn them off yourself when a scene ends.
- Any effect can be held. The [sound effects editor](sound-effects.md#held-effects) has the settings that suit one.

`examples/kickstudio-basic/moon-cargo` holds an engine, a crane, a pump and an alarm, all from one short file.

### Raster lines

The C64 draws the picture line by line, from top to bottom. `ON RASTER line GOSUB label` runs a subroutine each time the picture gets to a line, while the rest of the program goes on. What it changes counts from that line down, so the screen can have several border and background colors, or a different charset at the bottom.

```
DIM Y AS BYTE, DOWN AS BYTE
Y = 80

wave:
  VSYNC
  IF DOWN THEN Y = Y + 1 ELSE Y = Y - 1
  IF Y = 60 THEN DOWN = 1
  IF Y = 180 THEN DOWN = 0
  ON RASTER Y GOSUB sea
  ON RASTER 249 GOSUB sky
  GOTO wave

sea:
  BORDER 6 : BACKGROUND 6
  RETURN

sky:
  BORDER 14 : BACKGROUND 14
  RETURN
```

Set the color for the top of the screen at the bottom of the frame before, as `sky` does here.

- The lines go from 16 to 249. The first row of text begins at line 51, and each row has 8 lines, so row `R` begins at `51 + R * 8`. On NTSC, the lines above 40 may come too late.
- A change of line works from the next frame on. A line that you work out can also be 0, or below the picture, to skip the subroutine.
- Each label has one line. `ON RASTER` with the same label again moves it. You can use as many labels as you like, but leave about 12 lines between them.
- The subroutine can use `POKE`, `BORDER`, `BACKGROUND`, `IF`, loops, `GOTO`, `GOSUB`, `ASM` and variables with a type. Decimal numbers, text and the other commands don't work there, and it has to be outside the [parts](#parts-that-load-while-the-program-runs).
- Keep it short, and set colors first. Everything else waits until its `RETURN`, and so do the lines below it.
- A `BYTE` is the safe way to pass numbers to it. A `WORD` or `INTEGER` changes in two steps, and the subroutine can run between them.
- With sprites next to the line, the change can come up to half a line late. More than 8 sprites may flicker where a sprite is used again near the line.
- The colors can flicker while the program uses `OPEN`, `PRINT#` or `INPUT#` with the disk drive. With `SAVE GAME`, `LOAD GAME` and `LOAD PART` they stay in place, but these take a little longer when the lines are close together.
- In an `ASM` block, zero page of your own isn't kept for the rest of the program.

### Changing a map

`TILE(column, row) = n` puts tile `n` of the map's tile set in place of the tile that is there, such as a door that opens or a coin that is gone. The first tile is number 0.

```
CONST EMPTY = 0, COIN = 5
DIM X AS WORD, Y AS WORD, COINS AS BYTE

take_coin:
  IF TILE(X / 8, Y / 8) = COIN THEN TILE(X / 8, Y / 8) = EMPTY : COINS = COINS + 1
  RETURN
```

- The column and row are places of characters, as for `FLAGS`. Any place in a tile stands for the whole tile. In a map that scrolls they count from the corner of the map, and tiles that are out of sight can change too.
- Nothing happens for a place outside the map, or a tile number the map doesn't have. `TILE(column, row)` is 0 outside the map.
- `FLAGS` gives the flags of the new tile from then on.
- The change stays in memory, so the next `DRAW` of the map shows it too. To begin a level again, put the old tiles back, or put the map in a [part](#parts-that-load-while-the-program-runs): it is as you drew it each time that part loads again.
- A map that scrolls counts as one with several colors if any tile in its set has another color, because `TILE` could bring it in.

## Parts that load while the program runs

Everything a program uses is in memory from the start, unless you put it in a part. Only one part is in memory at a time, so a game can have more rooms, pictures, music and code than the C64 has room for.

```
PART WOLF = WOLF_*
PART PIGS = PIGS_ROOM, PIGS_CAST, PIGS_SONG

LOAD PART WOLF
DRAW WOLF_ROOM
MUSIC WOLF_SONG.MAIN
```

`PART` lists sprite sheets, maps, screens, bitmaps, charsets and songs. `WOLF_*` stands for every asset whose name begins with `WOLF_`. A long list can go on in another `PART` line with the same name.

`LOAD PART` loads a part in place of the one before it. When a command uses something from a part that isn't in memory, the program loads that part first, so `LOAD PART` only decides when the wait comes.

- Parts need an output type to load from: **D64**, or **CRT** with the type **Magic Desk** or **EasyFlash**. KickStudio puts the files there by itself. A cartridge loads a part in less than a second, and a real disk drive needs about 25 seconds for 10 KB.
- What two parts need, such as the sprites of the hero, stays out of both and is then always in memory. A charset goes with the maps and screens that use it.
- Loading a part hides all sprites. The music goes on, unless there are songs in parts: then it stops. A map stops scrolling until the next `DRAW`. `SHOW` and `DRAW` turn a bitmap off while they load another part. After `LOAD PART`, a picture or map from the part before breaks up on the screen, so `SHOW` something that is always in memory first.
- Songs can be in parts when the project has at least two. A sprite sheet, map or song with an address of its own can't.
- Bitmaps in different parts can have the same address, such as $e000. See [Memory](#memory).
- Sound effects, `DATA` and functions made with `DEF FN` always stay in memory. So does your code, unless you put it in a part too.

`examples/kickstudio-basic/lighthouse` has eight bitmaps in parts, for an EasyFlash and for a disk.

### Code in parts

Code between `PART WOLF` and `END PART`, each on a line of its own, is only in memory while the part `WOLF` is, with the texts it prints.

```
PART WOLF = WOLF_*
PART PIGS = PIGS_*

GOSUB wolf_story
GOSUB pigs_story
END

PART WOLF
wolf_story:
  DRAW WOLF_ROOM
  PRINT AT 2, 2; "ONCE UPON A TIME";
  GOSUB wait_for_fire
  RETURN
END PART

PART PIGS
pigs_story:
  DRAW PIGS_ROOM
  GOSUB wait_for_fire
  RETURN
END PART

wait_for_fire:
  WHILE NOT JOY(2, FIRE) : VSYNC : WEND
  RETURN
```

`GOTO`, `GOSUB`, `ON` and a call of a `SUB` load the part that it is in by themselves. Coming to a `PART` from the line above it does too. Variables are always in memory, so all parts can use them.

- A subroutine that several parts use belongs outside the parts.
- Code in a part can't use the assets of another one or load it, because it would be replaced while it runs. It can go there with `GOTO`, or call code there or outside the parts with `GOSUB`.
- When a `GOSUB` in a part ends up loading another part, `RETURN` loads the first one again. That works, but from a disk it takes a while.
- A part can have code without assets, and several blocks of code.
- KickStudio doesn't know the size of macros and imports in an `ASM` block. Put blocks with those outside the parts.

## Programs of several files

`INCLUDE "enemies.ksb"` puts another .ksb file in the program at that line. The files share all variables, constants and labels, and each is in the program once.

Choose **File > New File** to make one. The project still has one entry file, which includes the others. Mistakes show in the file they are in, breakpoints work in all of them, and renaming a file in KickStudio changes the `INCLUDE` lines too. See [INCLUDE](basic-keywords.md#include) for where to put the line.

## Names for the C64's hardware

The VIC-II, SID, CIA and Kernal addresses have names, so you don't have to remember the numbers. They work wherever a number does, in every .ksb file, without a `CONST` or an import:

```
POKE VIC_BORDER_COLOR, 0
POKE VIC_SPRITE0_X + 2 * N, 100
IF PEEK(VIC_SPRITE_COLLISION) AND 1 THEN PRINT "HIT"
SYS KERNAL_CINT
```

- A name stands for the address, not for what is stored there. Read a register with `PEEK(VIC_RASTER)` and change it with `POKE`. `VIC_BORDER_COLOR = 0` is a mistake, and KickStudio says so.
- They are fixed numbers, as fast as `$D020`, and a `CONST` can use them: `CONST VOICE2 = SID_V2_FREQ_LO`.
- All of them begin with `VIC_`, `SID_`, `CIA1_`, `CIA2_`, `CPU_` or `KERNAL_`. Type the beginning and completion lists the rest, with their addresses. The [generated labels](labels.md#c64-hardware-hardwareasm) page has them all.
- If your program has a `CONST` or `DIM` with the same name, yours counts in BASIC lines.
- The sprite commands, `SCROLL`, `MUSIC` and `SOUND` write to the same registers. When a program uses them, they can overwrite what you `POKE` there.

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
| `X` with a type | `var_x`. A `WORD` or `INTEGER` has its low byte first |
| `D%` | `var_d_int` |
| `A$` | `var_a_text`: the length, then the address of the text |
| An undeclared `X`, or `DIM X` | `var_x`: five bytes, as in BASIC V2 |
| An array `A` of bytes | `var_a` |
| An array `W` of words, up to 256 items | `var_w_lo` and `var_w_hi`, the low bytes and the high bytes |
| `CONST SPEED` | `const_speed` |
| `play:` | `lbl_play` |
| `SUB SAY(N AS BYTE)` | `sub_say` and `arg_say_n` |

The [names of the C64's hardware](#names-for-the-c64s-hardware) work there too. The program uses zero page $02 to $21, and BASIC's math and text use $22 to $2a and $57 to $72. An interrupt routine of your own has to be below $8000 and set the processor port ($01) to $36 while it runs, because decimal math turns BASIC's ROM on for moments.

## Finding mistakes

Mistakes show while you type, on the line they are in, including those in assembly code. KickStudio also warns about comparisons that are never or always true, such as `IF X < 0` with a `BYTE`, fixed numbers that don't fit, and variables that are read but never get a value, which are often spelled wrong.

Mistakes that only happen while the program runs, such as a square root of a negative number, end it with the error message of BASIC V2.

Breakpoints go on BASIC lines. **Step Into** and **Step Over** run to the next BASIC line, and inside an `ASM` block to the next instruction. See [Debugging](debugging.md).

## The generated code

The build writes the converted program to `build/basic`, with each BASIC line as a comment above its code. The file is replaced on every build.

To go on in assembly, choose **Build > Export as Kick Assembler** and save a copy. Changes to the copy don't go back into the BASIC program.

### Memory

The program, its assets, variables and arrays have to end below $d000. Text gets what is left up to there. A bitmap is the exception: set **Bitmap at** to $e000 in its editor, and 8,000 bytes of it go to memory that nothing else can use. Only its colors, 2,000 bytes, stay below $d000.

One such bitmap can always be in memory. It loads behind the program and then moves, so while the program loads there has to be room for all of it below $d000. Each part can have one too, and that goes straight to $e000.

Programs that show sprites over a bitmap also need a place where the C64 sees the bitmap and the sprites together:

| Bitmap at | Copies of sprites | Memory that takes |
| --- | --- | --- |
| $2000 | None, the C64 sees the sheets too | None, but the sheets have to fit in $2000 to $3fff with the bitmap |
| $6000 | 16, or 32 with `DIM SPRITE(8)` and more | $4000 to $47ff, or $4400 to $4fff |
| $a000 | 16, or 32 with `DIM SPRITE(8)` and more | $8000 to $87ff, or $8400 to $8fff |
| $e000 | 48 | None that anything else could use |

So $e000 is the best address for a picture with sprites in front of it. While a picture is among the copies, showing it again costs no time.

BASIC's ROM is switched off while the program runs, so code in an `ASM` block can't call it without switching it on. You get an error when something doesn't fit.
