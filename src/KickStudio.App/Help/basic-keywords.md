# KickStudio BASIC keywords

Every word of KickStudio BASIC, with what goes behind it, what it does exactly, and an example. For the rules of the language, such as types, blocks and parts, see [KickStudio BASIC](kickstudio-basic.md).

In the descriptions, small words such as `number` stand for something you fill in. Square brackets mean that you can leave a piece out: `DRAW map [, row]`. Wherever a number goes, a calculation can go too, unless the description says that it has to be fixed. A fixed number is one that KickStudio knows when it builds the program, such as `40`, a `CONST`, `SIZE * 2`, or a [name of the C64's hardware](kickstudio-basic.md#names-for-the-c64s-hardware) such as `VIC_BORDER_COLOR`.

The keywords are in groups: [variables](#variables-and-values), [decisions and loops](#decisions-and-loops), [jumps](#jumps-and-subroutines), [the screen and the keyboard](#screen-and-keyboard), [data](#fixed-data), [numbers](#functions-for-numbers), [text](#functions-for-text), [memory](#memory-and-machine-code), [files](#files), [saved games](#saved-games), [graphics](#graphics), [sprites](#sprites), [sound](#sound), [time and controls](#time-and-controls), [parts](#parts) and [programs of several files](#several-files).

## Variables and values

### DIM

`DIM name [(size, ...)] [AS type], ...`

Makes variables and arrays before the program starts, so it doesn't matter where the line stands. The type is `BYTE`, `WORD` or `INTEGER`. A type counts for all names in front of it that have none: in `DIM X, Y AS BYTE, S AS WORD`, both `X` and `Y` are a `BYTE`. Without a type, a variable is a decimal number.

The size of an array is its highest index and has to be fixed. The first item has the index 0, so `DIM A(4)` has five items. An array can have several dimensions, such as `DIM ROOM(9, 9) AS BYTE`.

```
DIM X, Y AS BYTE, SCORE AS WORD
DIM ENEMY_X(7) AS BYTE, NAMES$(3)
ENEMY_X(0) = 120 : NAMES$(3) = "ANNA"
```

`DIM SPRITE(23)` is something else: it gives the program more than 8 sprites. See [SPRITE](#sprite).

### BYTE, WORD, INTEGER and AS

The types for `DIM`. A `BYTE` holds 0 to 255, a `WORD` 0 to 65535 and an `INTEGER` -32768 to 32767. A `BYTE` is the fastest and takes one byte of memory. The other two take two bytes, and a decimal number five.

A number that is too big starts again from the other end: 255 plus 1 in a `BYTE` is 0. KickStudio warns when a fixed number doesn't fit.

### CONST

`CONST name = value, ...`

Gives a fixed number or text a name. The program can't change it, and it takes no memory of its own, so it is as fast as writing the number. A later constant can use one from above.

```
CONST WIDTH = 40, ROWS = 25, SIZE = WIDTH * ROWS
CONST TITLE$ = "MY GAME"
PRINT TITLE$; SIZE
```

### ENUM

`ENUM [first,] name, name, ...`

Numbers a list of names: the first is 0, the next 1, and so on. Each name is a `CONST`, so it takes no memory and works wherever a fixed number does. A number in front of the names is the one that the list begins with.

```
ENUM LOOK, TAKE, USE, TALK
ENUM 32, STICK, BUTTON, SOAP_BAR
PRINT TALK; SOAP_BAR
```

This prints 3 and 34. `ENUM SOAP_BAR + 1, ROPE, LAMP` goes on behind another list. A single name has no number in front of it, so `ENUM 5, ROPE` makes `ROPE` 5, and `ENUM ROPE, LAMP` makes `ROPE` 0 and `LAMP` 1.

### LET

`[LET] variable = value`

Puts a value in a variable or an item of an array. The word `LET` changes nothing, so most programs leave it out. A decimal number that goes into a `BYTE`, `WORD` or `INTEGER` is rounded down, and text only goes into a name that ends with `$`.

### CLR

Sets all numbers to zero and all texts to empty, closes all files, and begins again with the first `DATA`. It also forgets every `GOSUB` that is still open, so don't use it in a subroutine that has to come back.

### AND, OR and NOT

Between comparisons, they mean what they say:

```
X = 15 : LIVES = 3 : TIME = 60
IF X > 10 AND X < 20 THEN PRINT "INSIDE"
IF NOT (LIVES = 0 OR TIME = 0) THEN GOSUB play
END
play:
  RETURN
```

The right side is skipped when the left side decides the result. Between numbers, they work on each bit, as in BASIC V2: `12 AND 10` is 8, `12 OR 10` is 14 and `NOT 0` is -1. That is handy for registers: `POKE $D015, PEEK($D015) OR 4` turns bit 2 on.

`AND` comes before `OR`, and both come after comparisons. Use parentheses when you aren't sure.

### Comparisons and calculations

`=`, `<>`, `<`, `>`, `<=` and `>=` compare two numbers or two texts. The result is a number too: -1 for true and 0 for false. So `X = X - (KEY$ = "D")` adds one while `KEY$` is a D.

`^` or `↑` is a power and comes first, then the minus sign of a number, then `*` and `/`, then `+` and `-`, then comparisons. See [Whole numbers](kickstudio-basic.md#whole-numbers) for how division and big numbers work without decimals.

## Decisions and loops

### IF, THEN, ELSE, END IF and ENDIF

`IF condition THEN statements [ELSE statements]`

On one line, everything up to the end of the line belongs to the `IF`, also what comes behind a colon. `IF X = 5 THEN play` doesn't work: write `THEN GOTO play`.

With nothing behind `THEN`, the lines up to `END IF` belong to it. `ELSE IF` tests something else when the conditions before it were false. `ENDIF` is the same as `END IF`.

```
DIM KEYS AS BYTE
IF KEYS = 0 THEN
  PRINT "THE DOOR IS LOCKED."
ELSE IF KEYS = 1 THEN
  PRINT "THE DOOR OPENS."
ELSE
  PRINT "WHICH KEY?"
END IF
```

The condition can also be a number. Zero is false, and everything else is true.

### SELECT CASE, CASE and END SELECT

`SELECT CASE value` ... `CASE item [, item ...]` ... `[CASE ELSE]` ... `END SELECT`

Runs the lines of the first `CASE` that fits the value, and then goes on behind `END SELECT`. An item is a value, or a range such as `3 TO 7`, which has both its ends in it. `CASE ELSE` comes last and takes everything that no other `CASE` did. Without one, nothing happens then.

```
ENUM LOOK, TAKE, USE, TALK
ENUM BRAKE, MILLER
DIM THING AS BYTE, VERB AS BYTE
SELECT CASE THING
  CASE BRAKE
    SELECT CASE VERB
      CASE LOOK : PRINT "THE BRAKE OF THE MILL."
      CASE TAKE, USE : PRINT "IT IS STUCK."
    END SELECT
  CASE MILLER : PRINT "HE SLEEPS."
  CASE ELSE : PRINT "NOTHING HAPPENS."
END SELECT
```

The value can be a number or a text, and the items have to be of the same kind. It is worked out once, before the first comparison. The items can be calculations too. What comes behind a colon on the `CASE` line belongs to that `CASE`. One `SELECT CASE` can stand inside another.

### FOR, TO, STEP and NEXT

`FOR variable = first TO last [STEP step]` ... `NEXT [variable]`

Runs the lines up to `NEXT` once for each value from the first to the last. `STEP` says how much is added each time. It is 1 when you leave it out, and can be below zero to count down. As in BASIC V2, the lines run at least once, even when the first value is past the last.

The last value and the step are worked out once, when the loop begins. With a `BYTE`, `WORD` or `INTEGER` the step has to be a fixed whole number. A decimal variable can use any step, but is much slower.

```
DIM I AS BYTE
FOR I = 0 TO 255 : POKE 1024 + I, I : NEXT
FOR I = 10 TO 0 STEP -2 : PRINT I; : NEXT
```

After the loop, a variable with a type keeps the last value the loop used, here 0. A decimal one is a step further, as in BASIC V2. To leave a loop early, use `GOTO` to a label behind it.

### WHILE and WEND

`WHILE condition` ... `WEND`

Runs the lines between them again and again, as long as the condition is true. It is tested before each time, so the lines may not run at all.

```
DIM X AS BYTE
WHILE X < 5
  X = X + 1
WEND
```

## Jumps and subroutines

A label is a name with a colon at the start of a line, such as `play:`. A line number works too.

### GOTO

`GOTO label`

Goes on at a label. Use it for the main loop of a game, and to leave a loop.

### GOSUB and RETURN

`GOSUB label` ... `RETURN`

Goes to a label, and `RETURN` comes back to what follows the `GOSUB`. A subroutine can call others, about 100 deep. All variables belong to the whole program, so pass values in variables.

```
DIM PLACE AS BYTE
PLACE = 5 : GOSUB star
PLACE = 9 : GOSUB star
END

star:
  PRINT TAB(PLACE); "*"
  RETURN
```

Put `END` or a `GOTO` before the subroutines, or the program runs into them.

### SUB and END SUB

`SUB name[(parameter [AS type], ...)]` ... `END SUB`

Makes a command of your own. Its name then works like any other command, with a value for each parameter behind it:

```
SAY 2, "AGAIN! AGAIN!"
SAY 7, "NOT NOW."
LINE
END

SUB SAY(COLOR_NUMBER AS BYTE, TEXT$)
  POKE 646, COLOR_NUMBER
  PRINT TEXT$
END SUB

SUB LINE
  PRINT "----------"
END SUB
```

`SAY(2, "NO")` with parentheses works too. A `SUB` can stand anywhere in the program, also below the lines that call it. The program passes over it, so it needs no `END` in front.

- The types are those of `DIM`, and one counts for the names in front of it that have none, as there. Without a type, a parameter is a decimal number, which is slow. A name with `$` is text.
- A parameter belongs to its `SUB`. A variable or constant of the same name outside stays as it is. All other variables belong to the whole program, also those that a `SUB` uses first. So to give something back, put it in a variable.
- An array can't be a parameter.
- `RETURN` leaves a `SUB` early. `GOTO` and `GOSUB` can go to labels in the same `SUB`, and `GOSUB` also to labels outside of all of them.
- A `SUB` can call others, but not itself, also not by way of another one. Its parameters have one place in memory, which is what makes it fast.
- `SUB` has to be at the start of a line, and not inside an `IF` or a loop. It can be in the [code of a part](kickstudio-basic.md#code-in-parts). Calling it then loads that part.
- A subroutine of `ON RASTER` can't call one, because it might come while the same `SUB` runs.

In assembly code, the `SUB` above is `sub_say`, and its parameters are `arg_say_color_number` and `arg_say_text_text`.

### ON

`ON number GOTO label, ...` or `ON number GOSUB label, ...`

Goes to the first label when the number is 1, to the second when it is 2, and so on. When the number is 0, or there aren't that many labels, the program goes on with the next statement.

```
DIM CHOICE AS BYTE
CHOICE = 2
ON CHOICE GOSUB start, options
END
start: PRINT "START" : RETURN
options: PRINT "OPTIONS" : RETURN
```

### ON RASTER

`ON RASTER line GOSUB label`, `ON RASTER OFF [label]`

Runs a subroutine each time the picture gets to a line, 16 to 249, while the rest of the program goes on. `OFF` stops one of them, or all without a label. What the subroutine can do and what to look out for is under [Raster lines](kickstudio-basic.md#raster-lines).

### END and STOP

Both end the program. The normal screen and memory come back, and the C64 is at `READY`. A program that gets to its last line ends too. `END` also closes blocks: `END IF`, `END PART` and `END ASM`.

### RUN

Starts the program again from the beginning, with all variables empty. Unlike in BASIC V2, no line number can follow.

## Screen and keyboard

### PRINT

`PRINT [item [; or ,] item ...]`

Writes texts and numbers at the cursor. `?` is short for it.

- A semicolon puts the next item right behind the one before. A comma moves to the next of the four columns, which are 10 characters wide.
- At the end of the line, `PRINT` goes to the next row, unless the statement ends with a semicolon or a comma.
- A number gets a space or a minus sign in front and a space behind it. `STR$` and `MID$` can take the first space away.
- When the bottom of the screen is full, everything moves up.

Colors, cursor keys and `{clr}`, which clears the screen, go in braces inside a text. The [BASIC V2](basic-v2.md#keys-a-pc-doesnt-have) page has the list.

```
DIM LIVES AS BYTE
LIVES = 3
PRINT "{clr}{yellow}LIVES:"; LIVES
PRINT "NAME", "SCORE"
PRINT "NO NEW LINE";
```

### PRINT AT

`PRINT AT column, row; item ...`

Puts the cursor at a place first. The column goes from 0 to 39 and the row from 0 to 24. End with a semicolon when you print in the last row, or the screen moves up.

With nothing behind the semicolon, `PRINT AT 5, 10;` only moves the cursor there. The next `PRINT` or `INPUT` goes on from that place.

### PRINT WRAP

`PRINT WRAP column, row, width [, CENTER]; item [; item ...]`

Prints text in a box. Words that don't fit in a row go to the next one. `CENTER` puts each row in the middle of the box.

```
S$ = "THE BRAKE OF THE MILL. IT HAS NOT MOVED IN YEARS."
PRINT "{clr}";
PRINT WRAP 1, 2, 20; S$
PRINT WRAP 0, 12, 40, CENTER; "{yellow}YOU HAVE"; 12; "COINS"
```

- The column goes from 0 to 39, the row from 0 to 24 and the width from 1 to 40. The box ends at the right edge of the screen at the latest.
- It has as many rows as the text needs. Nothing shows below the last row of the screen, and the screen never moves up, so the box can also use row 24 and column 39.
- It only prints the words. What was in the box before stays around them, so clear it first when a shorter text follows a longer one.
- `CHR$(13)` in the text begins a new row. A word that is longer than a row is cut.
- Colors and `{rvs on}` in braces work. Cursor keys don't belong here, and neither do `TAB`, `SPC` and commas between the items.
- Afterwards the cursor is at the left edge of the box, in the row below the text. With a semicolon at the end, it is right behind the text.

It writes to the normal screen at $0400. While `SHOW` has a bitmap on all of the screen, the text doesn't show. Below a picture from `SHOW bitmap, rows` it does, so give the box a row of the text there: after `SHOW TITLE, 17`, 17 or more.

### CHARSET

`CHARSET name`, `CHARSET OFF`

Shows the characters of a charset from the project, so `PRINT` uses that font from then on. What is on the screen already changes too. `CHARSET OFF` goes back to the C64's own characters.

```
CHARSET FONT
PRINT "{clr}IN OUR OWN LETTERS"
```

The letters have to be at their usual places in the charset: A is character 1, and a space is 32. In the charset editor, **ROM font (upper)** puts the C64's characters there, so you can draw over those.

- In a multicolor charset, `PRINT` in the first eight colors shows normal letters, and in the other eight multicolor ones. `CHARSET` sets the colors that the characters of a multicolor or ECM charset share, and leaves the background as it is.
- It ends a bitmap that `SHOW` has on all of the screen, and stops a map that scrolls. What the screen then shows is what was in its memory, so begin with a `{clr}`.
- With `SHOW bitmap, rows`, the picture stays, and only the text below it gets the new font.
- `DRAW`, and `SHOW` with a PETSCII screen, set the charset of the map or screen, so use `CHARSET` after them.
- A charset in a part loads by itself.

### TAB and SPC

`TAB(column)` and `SPC(count)` only work inside `PRINT`. `TAB` moves to a column, 0 to 39, unless the cursor is past it already. `SPC` moves a number of characters to the right. Neither wipes out what is there.

### INPUT

`INPUT ["question";] variable, ...`

Shows the question and a question mark, and waits until the player types something and presses RETURN. With several variables, commas separate the answers. If some are missing, `??` asks for the rest, and `?EXTRA IGNORED` tells when there were too many.

Letters where a number has to be give `?REDO FROM START`, and the question comes again. When the player only presses RETURN, the variables keep what they had, so you can put a value in first that counts then.

```
NAME$ = "PLAYER"
INPUT "YOUR NAME"; NAME$
PRINT "HELLO, "; NAME$
```

The game stops while `INPUT` waits. Use `GET` to go on meanwhile.

### GET

`GET variable, ...`

Takes one key from the keyboard, without waiting. A text variable is empty when no key was pressed. A number variable is 0 then, and also for every key that isn't a digit.

```
again:
  GET K$ : IF K$ = "" THEN GOTO again
PRINT "YOU PRESSED "; K$
```

### KEY

`KEY("W")`

True while a key is held. It sees several keys at once, so W and D together can go across:

```
DIM X AS WORD, Y AS BYTE
X = 172 : Y = 140
walk:
  VSYNC
  IF KEY("W") THEN Y = Y - 1
  IF KEY("S") THEN Y = Y + 1
  IF KEY("A") THEN X = X - 1
  IF KEY("D") THEN X = X + 1
  IF KEY("{space}") THEN BORDER 1 ELSE BORDER 0
  SPRITE 0, SPRITES.SHIP_BODY, X, Y
  GOTO walk
```

The key has to be fixed: a character in quotes, or a `CONST` with one. Write what the key gives without SHIFT, such as `"1"` and not `"!"`. The others have names in braces: `{space}`, `{return}`, `{shift}`, `{ctrl}`, `{c=}`, `{stop}`, `{del}`, `{inst}`, `{home}`, `{clr}`, `{up}`, `{down}`, `{left}`, `{right}` and `{f1}` to `{f8}`.

- `{shift}` is either of the two SHIFT keys. RESTORE isn't a key that a program can look at.
- Some keys are two in one: `{f2}` is F1 with SHIFT, and `{up}` is the key for down with SHIFT. So `KEY("{f1}")` is only true without SHIFT. For a letter, SHIFT makes no difference.
- The keyboard of the C64 can't tell some groups of three or more keys apart, and then another one seems to be held too. SHIFT, CTRL and C= with one letter are always fine.
- A joystick in port 1 uses the same wires. While it is held in a direction, keys on those wires don't count.

`GET` tells what was typed, one key at a time. It still works in a program with `KEY`, and gets the same keys.

### POS

`POS(0)` is the column of the cursor, 0 to 39. The number in the parentheses doesn't matter.

### BORDER and BACKGROUND

`BORDER color`, `BACKGROUND color [, second [, third [, fourth]]]`

Set the color of the border and of the screen behind the characters. The colors are 0 black, 1 white, 2 red, 3 cyan, 4 purple, 5 green, 6 blue, 7 yellow, 8 orange, 9 brown, 10 pink, 11 dark gray, 12 gray, 13 light green, 14 light blue and 15 light gray.

`BACKGROUND` can set up to three more colors, which all characters on the screen share:

| Value | Register | Used for |
| --- | --- | --- |
| `color` | `VIC_BG_COLOR0`, $d021 | The screen behind the characters |
| `second` | `VIC_BG_COLOR1`, $d022 | **MC 1** in the charset editor, in multicolor characters |
| `third` | `VIC_BG_COLOR2`, $d023 | **MC 2** in the charset editor, in multicolor characters |
| `fourth` | `VIC_BG_COLOR3`, $d024 | The fourth background of ECM charsets, which use the second and third as backgrounds too |

The ones you leave out stay as they are. `DRAW` sets all four to the colors of the map's charset, so change them after it. This makes a cave of the same tiles:

```
DRAW PLAYFIELD
BACKGROUND 0, 11, 12
```

On a screen with neither multicolor nor ECM characters, only the first color shows. Below a picture from `SHOW` with rows, `BACKGROUND` sets the color behind the text.

## Fixed data

### DATA, READ and RESTORE

`DATA item, ...`, `READ variable, ...`, `RESTORE [label]`

`DATA` has numbers and texts that belong to the program. `READ` puts the next ones in variables, in the order in which they stand in the program, whatever lines are between them. A text needs quotes only if it has a comma, a colon or spaces at its ends. A word that is also the name of a `CONST` or of the C64's hardware stands for its value, so put it in quotes when you mean the word. `DATA` lines do nothing by themselves, so they can stand anywhere.

`RESTORE` begins with the first `DATA` again, or with the first one after a label. Reading past the last item ends the program with `?OUT OF DATA`.

```
DIM I AS BYTE, SPEED AS BYTE
RESTORE level_2
FOR I = 1 TO 3 : READ SPEED, NAME$ : PRINT NAME$; SPEED : NEXT
END
level_1: DATA 1, SNAIL, 2, MOUSE, 2, CAT
level_2: DATA 3, DOG, 4, HORSE, 6, FALCON
```

When all items are whole numbers, they take one or two bytes each. One decimal number or text makes all of them bigger and `READ` slower.

## Functions for numbers

| Function | Gives |
| --- | --- |
| `ABS(n)` | The number without its sign: `ABS(-5)` is 5 |
| `SGN(n)` | 1 for a number above zero, 0 for zero and -1 for one below |
| `INT(n)` | The number rounded down: `INT(2.9)` is 2 and `INT(-2.1)` is -3 |
| `SQR(n)` | The square root. A number below zero ends the program with `?ILLEGAL QUANTITY` |
| `SIN(n)`, `COS(n)`, `TAN(n)` | Sine, cosine and tangent. The angle is in radians: multiply degrees by `π / 180` |
| `ATN(n)` | The angle that has this tangent, in radians |
| `EXP(n)`, `LOG(n)` | e to the power of `n`, and the natural logarithm |

`ABS`, `SGN` and `INT` of a whole number are fast. The others use the C64's decimal numbers, and each takes about as long as in BASIC V2, up to 1/50 of a second. For a wave in a game, work the values out once and put them in an array:

```
DIM I AS BYTE, WAVE(63) AS BYTE
FOR I = 0 TO 63 : WAVE(I) = 100 + 40 * SIN(I * π / 32) : NEXT
```

### RANDOM

`RANDOM(n)` is a random whole number from 0 to `n` - 1. `RANDOM(6) + 1` rolls a die. It is fast, so it is the one for games.

### RND

`RND(1)` is a random decimal number from 0 up to, but not including, 1. `RND(0)` takes it from the C64's clocks, and a number below zero begins a series that is the same every time.

### DEF FN

`DEF FNname(parameter) = calculation`

Gives a calculation a name. The parameter stands for the number in the parentheses, and doesn't change a variable of the same name. The function works in the whole program and can use other functions, but not itself. It works with numbers only.

```
DEF FNHALF(X) = X / 2
PRINT FNHALF(9)
```

## Functions for text

A text has up to 255 characters. `+` joins texts, and comparing them goes by the alphabet: `"ANNA" < "BEN"` is true.

| Function | Gives |
| --- | --- |
| `LEN(text)` | The number of characters |
| `LEFT$(text, count)` | The first characters |
| `RIGHT$(text, count)` | The last characters |
| `MID$(text, first [, count])` | Characters from the middle. The first character of a text is number 1. Without a count, all up to the end |
| `CHR$(code)` | The character with a PETSCII code, 0 to 255. `CHR$(13)` is a new line |
| `ASC(text)` | The code of the first character, or 0 for an empty text |
| `STR$(number)` | The number as text, with a space in front when it isn't below zero |
| `VAL(text)` | The number that the text begins with, or 0 |

```
A$ = "COMMODORE 64"
PRINT LEFT$(A$, 9), RIGHT$(A$, 2), MID$(A$, 5, 3)
S$ = STR$(1200) : PRINT "SCORE:" + MID$(S$, 2)
```

When you ask for more characters than there are, you get those that are there.

### FRE

`FRE(0)` is the memory that is free for text, in bytes. Texts that nothing uses any more are cleared away by themselves when the memory is full, which can take a moment.

## Memory and machine code

### PEEK

`PEEK(address)` is the byte at an address, 0 to 65535. BASIC's ROM is switched off while the program runs, so $a000 to $bfff is memory of the program.

### POKE

`POKE address, value`

Puts a byte, 0 to 255, at an address. A fixed address is as fast as in assembly code. For a bigger number, the lowest 8 bits count. The C64's registers have [names](kickstudio-basic.md#names-for-the-c64s-hardware), so `VIC_BORDER_COLOR` is the same as 53280 or `$D020`.

```
POKE VIC_BORDER_COLOR, 0 : POKE $D021, 0
POKE 1024, PEEK(1024) + 1
```

### WAIT

`WAIT address, mask [, flip]`

Stops the program until `PEEK(address) AND mask` isn't zero. With `flip`, a fixed number, those bits wait for 0 instead of 1. `WAIT 53265, 128` waits until the picture is below the screen, and `WAIT 198, 1` for a key.

### SYS

`SYS address`

Calls machine code, which comes back with an `RTS`. The Kernal's routines have names, such as `SYS KERNAL_CINT`. The registers aren't passed in 780 to 783, as in BASIC V2. Use variables, which have names in assembly code, or an `ASM` block.

### ASM and END ASM

Everything between them goes to Kick Assembler. Each needs a line of its own. [Assembly code](kickstudio-basic.md#assembly-code) has the names of the variables.

```
DIM LINE AS BYTE
ASM
    lda VIC_RASTER
    sta var_line
END ASM
```

## Files

A file has a number from 1 to 127 that you choose, and all commands use that number. Device 8 is the disk drive, 4 the printer.

### OPEN and CLOSE

`OPEN file, device, channel, name`, `CLOSE file`

`OPEN` begins to use a file. For a disk file, take 2 to 14 as the channel. Behind the name goes `,S,W` to write a new file of texts and numbers, or nothing to read one. `@0:` in front of the name replaces a file that is there. `OPEN 15, 8, 15` opens the drive's command channel, which also tells what went wrong.

Always `CLOSE` a file that you write, or its end is lost. Hide all sprites with `SPRITE OFF` and wait for a `VSYNC` before you use the disk drive: sprites take time that the C64 needs to talk to it, and the program can stop there for good. `SAVE GAME`, `LOAD GAME` and `LOAD PART` hide them by themselves.

```
OPEN 1, 8, 2, "@0:SCORES,S,W"
FOR I = 1 TO 3 : PRINT#1, I * 100 : NEXT
CLOSE 1

OPEN 15, 8, 15 : INPUT#15, CODE, MESSAGE$ : CLOSE 15
IF CODE > 1 THEN PRINT MESSAGE$
```

### PRINT#, INPUT# and GET#

`PRINT#file, item ...` writes what `PRINT` would show. Write each value with a `PRINT#` of its own, so that `INPUT#` can read them one by one. `INPUT#file, variable, ...` reads a line, or values that commas separate. `GET#file, variable` reads one character, which is the way to read any kind of file.

### CMD

`CMD file` sends what `PRINT` writes to a file, such as the printer. The next `PRINT#` to that file ends it.

### ST

`ST` tells how the last command with a file went: 0 is fine, 64 is the end of the file, and 128 means that the device isn't there. Test it after each `GET#` or `INPUT#`. After [SAVE GAME and LOAD GAME](#save-game-and-load-game), it tells whether they worked.

### LOAD

- `LOAD name, 8, 1` loads a file with data to the address it was saved from, such as a charset, and goes on with the next statement.
- `LOAD name, 8` loads another program in place of this one and runs it. Its variables begin empty.

`LOAD PART` and `LOAD GAME` are commands of their own.

### SAVE

`SAVE name, device, first, last`

Writes the memory from one address up to and including another to a file, for `LOAD name, 8, 1`. It doesn't save the program, as BASIC V2 does.

## Saved games

### SAVE GAME and LOAD GAME

`SAVE GAME variable, ...`, `LOAD GAME variable, ...`

Keep a few variables for high scores, or for a game to go on with later. With an **EasyFlash** cartridge as the project's output, they are in the cartridge itself. With every other output type, they are in a file on the disk. The variables can be numbers of every type. `SCORES()` with empty parentheses is a whole array.

```
DIM LEVEL AS BYTE, SCORES(9) AS WORD
LEVEL = 1
LOAD GAME LEVEL, SCORES()
IF ST = 0 THEN PRINT "WELCOME BACK TO LEVEL"; LEVEL

LEVEL = LEVEL + 1
SAVE GAME LEVEL, SCORES()
IF ST <> 0 THEN PRINT "NOT SAVED"
```

- `ST` is 0 when it worked. After `LOAD GAME`, 64 means that there is no saved game yet, and the variables keep what they had. After `SAVE GAME`, 128 means that it couldn't be written: the disk is full or write-protected, there is no disk, or the cartridge doesn't work. After `LOAD GAME`, 128 means that there is no drive or no disk, or that the disk is damaged. When the damage is inside the file, some variables may have changed.
- There is one saved game. To have several, save arrays with one item for each.
- Every `SAVE GAME` and `LOAD GAME` in the program needs the same variables in the same order. When a new version of your program has others, or other sizes, it doesn't load the old ones. Neither does it when the project's output name changes.
- Text can't be saved. Put its characters in an array of `BYTE` with `ASC`, and make a text from them again with `CHR$`.
- Up to 8,186 bytes can be saved. A `BYTE` takes 1, a `WORD` or `INTEGER` 2 and a decimal number 5.

See [Saved games](kickstudio-basic.md#saved-games) for when to save, on a [disk](kickstudio-basic.md#saving-on-a-disk) and on an [EasyFlash](kickstudio-basic.md#saving-on-an-easyflash).

## Graphics

### SHOW

`SHOW name`, `SHOW bitmap, rows`

Shows a PETSCII screen or a bitmap from the project, with its colors. The screen is dark for a moment until the picture is complete. After a PETSCII screen, `PRINT` can write on it.

Sprites stay where they are, in front of the new picture. Use `SPRITE OFF` first if they don't belong to it.

With a number of rows, 1 to 24, only the top of the bitmap shows, and the rest of the screen is for text. An adventure game with a picture above and its story below begins like this:

```
SHOW TITLE, 17
BACKGROUND 6
PRINT AT 1, 19; "LOOK AT";
PRINT AT 1, 21; "You are in a dark hall.";
```

- The rows count from the top, and each is 8 lines high. After `SHOW TITLE, 17`, the picture has rows 0 to 16, and the text has rows 17 to 24. The cursor goes to the first row of text.
- `PRINT`, `PRINT AT` and `INPUT` work in the rows of text. When they are full, only the text moves up. `CHR$(147)` empties only the text, and `CHR$(19)` goes to its first row. The last row is not a good place for `INPUT`, because a long answer would move the picture's colors. Don't `PRINT AT` a row of the picture: the characters don't show there, and their colors spoil the picture.
- The text has the font that `PRINT` had before the picture, also one from `CHARSET`. `CHARSET` can change it while the picture is there, too. The text has the background color of the picture until `BACKGROUND` changes it.
- Another `SHOW` with the same number of rows changes only the picture, and the text stays. With a different number, or after anything else was on the screen, the rows of text begin empty.
- The last line of the picture is black. The C64 needs that time to go from the picture to the text.
- The number of rows is fixed, so it can be a number or a `CONST`, but not a variable.
- While a picture has text below it, timer B of CIA 2 counts the time that a line takes. Don't use this timer in an `ASM` block then.

`SHOW name` without rows, or `DRAW`, uses all of the screen again.

### PATCH

`PATCH bitmap, column, row, width, height`

Copies a part of another bitmap to the same place of the picture on the screen. This is how a door opens, a lamp goes on or a face talks, without a whole new picture in memory:

```
SHOW TITLE
GET A$ : IF A$ <> "" THEN PATCH TITLE, 30, 9, 3, 2
```

Draw a second version of the picture, such as `mill_talk.bitmap.json` for `mill.bitmap.json`. `PATCH MILL_TALK, 30, 9, 3, 2` then takes the cells from there: 3 cells wide and 2 high, with the corner at column 30 and row 9. A cell is 8 by 8 pixels, and the columns are 0 to 39 and the rows 0 to 24, as for `PRINT AT`. The **bitmap editor** shows the cell below the pointer.

- Only these cells go into the program, 10 bytes for each. The rest of the second picture takes no memory, so you can have many patches. Because of that, the four numbers have to be fixed.
- A patch in the code of a `PART` loads with that part.
- To go back, patch the same cells from the first picture: `PATCH MILL, 30, 9, 3, 2`.
- The patch stays when the same picture is shown again. When its part loads again, the picture is as you drew it.
- Both pictures need the same mode, multicolor or hires, and the same background color, because a patch doesn't change those.
- `PATCH` does nothing while no bitmap shows.

`PATCH` is not a reserved word, so you can still have a variable with that name.

### DRAW

`DRAW map [, row]`

Clears the screen and draws a tile map. The row, 0 to 24, says where it begins. It is 0 when you leave it out. From then on the screen uses the map's charset.

### SCROLL

`SCROLL x [, y]`

Moves the map from the last `DRAW`, so that its pixel `x`, `y` is in the top left corner. The numbers are the camera's place in the map, not a distance, so the same numbers again change nothing. See [Maps that scroll](kickstudio-basic.md#maps-that-scroll).

### TILE

`TILE(column, row)` is the number of the tile at a place, and `TILE(column, row) = number` puts another one there. The column and row count characters, not tiles or pixels: a place on the screen, or in the whole map if it scrolls. See [Changing a map](kickstudio-basic.md#changing-a-map).

### FLAGS

`FLAGS(column, row)` gives the flags that the tile at a place has in the [tile map editor](tilemaps.md), as the number 0 to 255. Test one of them with `AND`:

```
CONST WALL = 1
DIM X AS WORD, Y AS WORD
DRAW PLAYFIELD
X = 100 : Y = 80
IF FLAGS((X - 24) / 8, (Y - 50) / 8) AND WALL THEN BORDER 2
```

A sprite's place counts from 24 and 50, so `X` and `Y` lose those first.

On a map that doesn't scroll, `FLAGS` goes by the character at the place. Tiles that share a character, such as an empty one, then also share their flags. Give a tile with flags characters of its own, or ask for its number with `TILE`, which is always exact.

## Sprites

### SPRITE

`SPRITE number, picture, x, y`, `SPRITE number, animation(frame), x, y`, `SPRITE number, object, x, y`, `SPRITE number OFF`, `SPRITE OFF`

Shows a sprite from a sprite sheet, or moves it there. The number is 0 to 7, and where two overlap, the one with the lower number is in front. With `DIM SPRITE(23)` it goes up to 23, as [More than 8 sprites](kickstudio-basic.md#more-than-8-sprites) explains. The color and multicolor come from the sheet.

The place is that of the top left corner. At `x` 24 and `y` 50, the sprite is in the corner of the screen. An `x` of 344 or a `y` of 250 is out of sight.

An animation needs a frame. Frames begin at 0, and after the last one it goes on with the first, so a number that keeps growing plays the animation again and again. Divide it to slow it down:

```
DIM X AS WORD, T AS BYTE
walk:
  VSYNC
  T = T + 1 : X = 24 + T
  SPRITE 0, SPRITES.ALIEN_FLY(T / 8), X, 150
  GOTO walk
```

`OFF` hides one sprite, or all without a number. The next `SPRITE` shows it again.

**Objects.** A figure that is bigger than one sprite is an [object](sprites.md#objects-big-and-layered-sprites) in the sprite editor. `SPRITE 1, DARWYN.STAND, X, Y` shows all of it with its top left corner at `X` and `Y`. It takes as many numbers as the object has sprites: with 7 sprites, `SPRITE 1` uses the numbers 1 to 7. They all move in the same frame, so the figure never comes apart.

For an animation of objects, turn on **Frames are objects** in the sprite editor. `SPRITE 1, DARWYN.WALK(T / 6), X, Y` then works like an animation of single sprites. When one frame has fewer sprites than another, the numbers it doesn't need are hidden. To hide an object, hide each of its numbers:

```
DIM I AS BYTE
FOR I = 1 TO 7 : SPRITE I OFF : NEXT
```

`COLOR`, `SIZE` and `BEHIND` work on single numbers too. A bigger `SIZE` doesn't move the parts of an object away from each other.

**Over a bitmap.** Sprites show over every picture from `SHOW`. The C64 only sees 16 KB of memory at a time, and the sprite sheets are usually in other 16 KB than the bitmap. `SPRITE` then copies a picture to where the C64 sees it, the first time it needs it, which takes about a tenth of a frame for each sprite. You don't have to do anything for it. See [Memory](kickstudio-basic.md#memory).

The commands below change how sprites look. They work before and after a sprite is shown, and what they set stays until you change it, also when the sprite gets another picture or is hidden for a while. It belongs to the number, so when a number goes from a boss to a small enemy, set its size back. With more than 8 sprites, the changes show at the next `VSYNC`.

### SPRITE COLOR

`SPRITE number COLOR color`, `SPRITE number COLOR OFF`

Gives one sprite a color of its own, 0 to 15, in place of the one from the sheet. `OFF` goes back to the color from the sheet. In a multicolor sprite, this is the color that each sprite has for itself; the other two are those of `SPRITE COLORS`. A ship that flashes white for 10 frames when something hits it:

```
DIM X AS WORD, FLASH AS BYTE
X = 100
play:
  VSYNC
  SPRITE 0, SPRITES.SHIP_BODY, X, 200
  IF HIT(0) THEN FLASH = 10
  IF FLASH > 0 THEN
    FLASH = FLASH - 1
    SPRITE 0 COLOR 1
  ELSE
    SPRITE 0 COLOR OFF
  END IF
  GOTO play
```

### SPRITE COLORS

`SPRITE COLORS first, second`

Sets the two colors that all multicolor sprites share, **MC 1** and **MC 2** in the sprite editor (`VIC_SPRITE_MC1` and `VIC_SPRITE_MC2`, $d025 and $d026). Without this command, each `SPRITE` with a sheet that has multicolor sprites sets them to the colors of that sheet, so a `POKE` to them doesn't last. After it, they are yours: they stay until the next `SPRITE COLORS`.

```
SPRITE 0, SPRITES.SHIP_BODY, 100, 100
SPRITE COLORS 2, 7
```

### SPRITE SIZE

`SPRITE number SIZE width, height`

Each of the two is 1 for normal or 2 for double. `SIZE 2, 2` makes a sprite of 48 by 42 pixels out of the same picture, with dots twice as big. The top left corner stays where it is, so to grow around its middle, move the sprite 12 to the left and 10 up.

```
SPRITE 0, SPRITES.SHIP_BODY, 100, 100
SPRITE 0 SIZE 2, 1
```

`HIT` goes by the new size. With more than 8 sprites, one of double height is in the way of others for 42 lines instead of 21, so fewer of them fit near each other.

### SPRITE BEHIND

`SPRITE number BEHIND ON`, `SPRITE number BEHIND OFF`

`ON` puts a sprite behind the picture: it shows where the background color is, and letters and tiles cover it. `OFF` puts it in front again, where sprites are at the start. In multicolor characters, **MC 1** counts as background too, so a sprite behind the picture still covers it. Which sprite is in front of another only depends on their numbers.

```
SPRITE 0, SPRITES.SHIP_BODY, 100, 100
SPRITE 0 BEHIND ON
```

### STREAM

`STREAM sheet, ...`

Leaves a sprite sheet in the cartridge instead of memory. `SPRITE` then copies a picture to memory whenever a sprite gets a new one, so a figure can have hundreds of pictures. Write it on a line of its own, usually at the top of the program:

```
STREAM SPRITES
DIM T AS WORD
walk:
  VSYNC
  T = T + 1
  SPRITE 1, SPRITES.ALIEN_FLY(T / 6), 100, 150
  GOTO walk
```

All of `SPRITE` works as before, with single sprites, animations and objects.

- It needs the output type **CRT** with the type **Magic Desk** or **EasyFlash**. Both have room for thousands of sprites.
- The sheet takes none of the 8 KB for sprites and charsets, except for two pictures for each sprite number that shows it. With numbers 1 to 7, that is 1 KB.
- Copying a picture takes about a tenth of a frame, and nothing is copied while a sprite only moves. A figure of 7 sprites needs about three quarters of a frame for a new picture. Change it every few frames, and leave the other big work of your game to the frames between.
- Over a bitmap with text below it, sprites from the cartridge only show in front of the picture. The part that is in front of the text is cut off.
- A sheet can't be in a `STREAM` and in a `PART`.

`STREAM` is not a reserved word, so you can still have a variable with that name.

### HIT

`HIT(number)` is true when a sprite touches any other one, dot by dot. It tells what happened between the last two `VSYNC`s. `HIT(a, b)` is true when two of them touch, and goes by the boxes around their pictures.

### HITBG

`HITBG(number)` is true when a sprite touches the picture behind it. In multicolor pictures, the first of the three extra colors doesn't count, which is how the C64 does it. It doesn't work with more than 8 sprites.

## Sound

### MUSIC

`MUSIC tune`, `MUSIC OFF`

Starts a tune from its beginning. It plays by itself while the program goes on. `OFF` stops it. Held sounds go on.

### SOUND

`SOUND effect`, `SOUND effect ON`, `SOUND effect OFF`

Plays a sound effect. The music gives up a voice for it meanwhile. `ON` keeps the effect sounding until `OFF`, for an engine or an alarm. See [Sounds that last](kickstudio-basic.md#sounds-that-last).

## Time and controls

### VSYNC

Waits until the picture is done and a new one begins, 50 times a second on PAL and 60 on NTSC. One `VSYNC` in the main loop makes a game run at the same speed all the time, and its movements smooth. To wait for longer, use [PAUSE](#pause).

### PAUSE

`PAUSE frames`

Waits for a number of frames, as that many `VSYNC`s would. 50 are a second on PAL, and 60 on NTSC. Music, `ON RASTER` and the mouse go on meanwhile. With 0 or less, it doesn't wait.

```
PRINT "GET READY" : PAUSE 50
FOR I = 3 TO 1 STEP -1 : PRINT I : PAUSE 25 : NEXT
```

### JOY

`JOY(port, direction)`

True while the joystick is held in a direction: `UP`, `DOWN`, `LEFT`, `RIGHT` or `FIRE`. The port is 1 or 2 and has to be fixed. Most games use port 2, because port 1 shares its wires with the keyboard. Two directions can be true at once, for a move across.

```
DIM X AS WORD
X = 100
move:
  VSYNC
  IF JOY(2, LEFT) THEN X = X - 1
  IF JOY(2, RIGHT) THEN X = X + 1
  IF JOY(2, FIRE) THEN BORDER 1 ELSE BORDER 0
  SPRITE 0, SPRITES.SHIP_BODY, X, 200
  GOTO move
```

### PRESSED

`PRESSED(port, direction)`

True once for each press. `JOY` stays true as long as the button is held, so a menu would run on. `PRESSED` is true the first time the program asks after a press, and then false until the button was let go and pressed again. The port and the directions are those of `JOY`, and it works for the buttons of a mouse too: `FIRE` is the left one and `UP` the right one.

```
DIM CHOICE AS BYTE
menu:
  VSYNC
  IF PRESSED(2, DOWN) AND CHOICE < 3 THEN CHOICE = CHOICE + 1
  IF PRESSED(2, UP) AND CHOICE > 0 THEN CHOICE = CHOICE - 1
  PRINT AT 0, 0; CHOICE;
  IF NOT PRESSED(2, FIRE) THEN GOTO menu
```

- It looks at the joystick once a frame by itself, so a short press between two `VSYNC`s isn't lost.
- Asking uses the press up. To look at it twice, put it in a variable: `P = PRESSED(2, FIRE)`.
- A press that nothing asks for is forgotten after five `VSYNC`s, so a click during a pause doesn't do something much later.
- A button that is held when the program starts doesn't count.

### MOUSE

`MOUSE ON port`, `MOUSE OFF`

`MOUSE ON` follows a Commodore 1351 mouse, or one that works like it, in port 1 or 2. The port has to be fixed. From then on the pointer moves by itself, once a frame, while the program does something else. It begins in the middle of the screen. `MOUSE OFF` stops it where it is, and `MOUSE ON` goes on from there. The mouse has to be in its normal mode: a 1351 that is turned on with its right button held acts as a joystick, and the pointer stays still.

The pointer is only a place, so the program decides what shows there:

```
MOUSE ON 1
point:
  VSYNC
  SPRITE 0, SPRITES.SHIP_BODY, MOUSEX, MOUSEY
  IF JOY(1, FIRE) THEN BORDER 1 ELSE BORDER 0
  IF JOY(1, UP) THEN BACKGROUND 2 ELSE BACKGROUND 6
  GOTO point
```

The buttons arrive as a joystick in the same port. The left one is `JOY(port, FIRE)`, and the right one is `JOY(port, UP)`.

Port 1 shares its wires with the keyboard, so there a button can also look like a key to `GET` and `INPUT`. In a program that uses both the mouse and the keyboard, take port 2. In VICE, choose **Mouse (1351)** for the control port in the settings, and turn on mouse grab.

### MOUSEX and MOUSEY

`MOUSEX`, `MOUSEY`

Where the pointer is, in the same numbers that `SPRITE` takes: `MOUSEX` is 24 at the left edge of the screen and 343 at the right, and `MOUSEY` is 50 at the top and 249 at the bottom. A sprite there has its top left corner at the pointer, so draw an arrow with its tip in that corner. The character below the pointer is at column `(MOUSEX - 24) / 8` and row `(MOUSEY - 50) / 8`.

They only change with the mouse and with `MOUSE AT`. Both belong to the mouse in programs that use `MOUSE`, unless the program has a `DIM` or `CONST` of the same name. In other programs they are normal variables.

```
DIM C AS BYTE, R AS BYTE
MOUSE ON 1
paint:
  VSYNC
  SPRITE 0, SPRITES.SHIP_BODY, MOUSEX, MOUSEY
  C = (MOUSEX - 24) / 8 : R = (MOUSEY - 50) / 8
  IF JOY(1, FIRE) THEN PRINT AT C, R; "*";
  GOTO paint
```

### MOUSE AT

`MOUSE AT x, y`

Puts the pointer somewhere, in the same numbers that `MOUSEX` and `MOUSEY` give. A mouse goes on from there. A place outside the limits becomes the nearest one inside them, so the pointer can't get lost. It also works without `MOUSE ON`, so a joystick can move the same pointer, and the rest of the program doesn't have to know which of them did:

```
MOUSE ON 1
MOUSE AT 172, 120
pointer:
  VSYNC
  IF JOY(2, LEFT) THEN MOUSE AT MOUSEX - 2, MOUSEY
  IF JOY(2, RIGHT) THEN MOUSE AT MOUSEX + 2, MOUSEY
  IF JOY(2, UP) THEN MOUSE AT MOUSEX, MOUSEY - 2
  IF JOY(2, DOWN) THEN MOUSE AT MOUSEX, MOUSEY + 2
  SPRITE 0, SPRITES.SHIP_BODY, MOUSEX, MOUSEY
  GOTO pointer
```

### MOUSE LIMIT

`MOUSE LIMIT left, top, right, bottom`

Keeps the pointer inside an area, such as a menu or the field of a game. The four numbers are places of the pointer, and it can still go to all of them. If it is outside, it moves to the nearest edge at once. Without this command, the limits are the edges of the screen: 24, 50, 343 and 249. The limits stay until the next `MOUSE LIMIT`. The x goes from 0 to 511 and the y from 0 to 255, so an area can also be bigger than the screen.

To keep a whole sprite on the screen instead of its corner, take its size off the right and bottom. A normal sprite is 24 wide and 21 high:

```
MOUSE ON 1
MOUSE LIMIT 24, 50, 320, 229
```

### ZONE

`ZONE number, left, top, right, bottom`, `ZONE number OFF`, `ZONE OFF`, `ZONE(x, y)`

`ZONE` as a command makes an area on the screen. `ZONE(x, y)` tells which one a place is in, or 0 when there is none. That answers what is below the pointer:

```
ENUM 1, DOOR, WINDOW
ZONE DOOR, 156, 58, 218, 122
ZONE WINDOW, 250, 70, 300, 110
MOUSE ON 2
look:
  VSYNC
  SPRITE 0, SPRITES.SHIP_BODY, MOUSEX, MOUSEY
  IF PRESSED(2, FIRE) THEN GOSUB click
  GOTO look

click:
  SELECT CASE ZONE(MOUSEX, MOUSEY)
    CASE DOOR : PRINT "THE DOOR IS LOCKED."
    CASE WINDOW : PRINT "IT RAINS."
  END SELECT
  RETURN
```

- The numbers go from 1 to 64. The program keeps room for the highest one it uses, nine bytes each. When the number isn't fixed, it keeps room for all 64.
- All four edges belong to the zone. Use the same numbers as `SPRITE` and `MOUSEX`, or any others from 0 to 65535, such as places in a big map.
- Where two overlap, the lower number counts, as with sprites.
- `ZONE` with a number that is in use moves that zone. `ZONE 2 OFF` takes one away, and `ZONE OFF` all of them, such as before the next room.
- Nothing shows on the screen, and sprites don't touch zones by themselves. `ZONE(X + 12, Y + 10)` looks at the middle of a sprite at `X`, `Y`.

### TI and TI$

`TI` is the time since the C64 was turned on, in sixtieths of a second. `TI$` is the same time as six digits: hours, minutes and seconds. `TI$ = "000000"` sets the clock back to zero, and `TI` with it.

```
TI$ = "000000"
PRINT "PRESS FIRE"
WHILE NOT JOY(2, FIRE) : WEND
PRINT "THAT TOOK"; TI / 60; "SECONDS."
```

## Parts

### PART

`PART name = asset, ...`

Puts assets in a file of their own that loads when the program needs it. `WOLF_*` stands for all assets whose names begin with `WOLF_`. `PART name` on a line of its own begins code that loads with the part, up to `END PART`. See [Parts that load while the program runs](kickstudio-basic.md#parts-that-load-while-the-program-runs).

### LOAD PART

`LOAD PART name`

Loads a part in place of the one before it. Nothing happens when it is in memory already.

## Several files

### INCLUDE

`INCLUDE "file.ksb"`

Puts another .ksb file in the program, as if its text were written at this line. A game can then have a file for the player, one for the enemies and one for the sounds:

```
play:
  VSYNC
  GOSUB move_player
  GOSUB move_enemies
  GOTO play

INCLUDE "player.ksb"
INCLUDE "enemies.ksb"
```

The file `player.ksb` then has the subroutine, with the names it needs:

```
CONST SPEED = 2
DIM PLAYER_X AS WORD

move_player:
  IF JOY(2, RIGHT) THEN PLAYER_X = PLAYER_X + SPEED
  RETURN
```

- The line can only have the `INCLUDE`, with a line number before it or a comment after it. It can't be in an `IF` line, because the files are put together before the program runs.
- All files share their variables, arrays, constants, labels, functions and parts. Two files can't have a label with the same name.
- The program runs from the top to the bottom, also through included files. Put files with subroutines after an `END`, or after a `GOTO` that goes back to the main loop as above, so that the program doesn't run into them. A file with only `CONST` and `DIM` lines can be at the top.
- `DATA` lines are read in the order the files are included.
- A file can include others. Each file is in the program once: another `INCLUDE` of the same file does nothing, so every file can include what it needs.
- KickStudio looks in the folder of the file with the `INCLUDE`, then in the project folder and the library folders of **Build > Project Options**. A name can have a folder, such as `"lib/enemies.ksb"`.
- For Kick Assembler source, use `#import "file.asm"` in an `ASM` block.

`examples/kickstudio-basic/moon-cargo` is a game in six files.

## Notes in the program

### REM

`REM text` or `' text`

Everything up to the end of the line is for people who read the program. It takes no memory and no time.

## Words that can also be names

`SUB`, `SELECT`, `CASE`, `ENUM`, `WRAP`, `CENTER`, `CHARSET`, `ZONE`, `PRESSED`, `KEY` and `PAUSE` aren't reserved, and neither are the words for the mouse. A program can have a variable or constant `KEY` or `PAUSE`, and programs from before these commands work as they did. An array called `KEY`, `ZONE` or `PRESSED` takes the place of the function.

## Words that don't work

`LIST`, `NEW` and `CONT` need the program to be there as BASIC while it runs. `VERIFY` and `USR` aren't there either: an `ASM` block can do what `USR` did. None of them can be the name of a variable.
