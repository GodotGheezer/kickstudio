# BASIC V2

A project whose entry file ends in `.bas` is a normal Commodore BASIC program. KickStudio turns the listing into the same tokenized program you would get by typing it in on a C64, and the C64's own BASIC runs it. You don't need Kick Assembler for these projects.

Choose **File > New BASIC V2 Project** to start one. To switch an existing project, set **Entry source file** in **Build > Project Options** to a `.bas` file.

**F5** builds the program and runs it in VICE. The result can be a PRG or a D64 disk image. Breakpoints, cartridges and the project's assets don't work with BASIC V2 programs.

## Writing a listing

- Every line starts with a number from 0 to 63999. The program runs in number order, whatever the order in the file.
- Spaces are optional, as on the C64: `FORI=0TO7` works.
- `?` is short for `PRINT`.
- Only the first two letters of a variable's name count, so `COUNT` and `COINS` are the same variable. KickStudio warns about this.
- A name can't contain a keyword. `SCORE` doesn't work, because BASIC reads the `OR` in it.

## Upper and lower case

If the first line of the program is in capitals, all letters are the C64's normal letters.

If it is in lower case, capitals stand for shifted letters, as in listings made with petcat. In strings they show as graphics, or as capitals after `PRINT CHR$(14)`. Short forms such as `pO` for `poke` also work.

## Keys a PC doesn't have

Write colours, cursor keys and graphics in braces inside a string:

```
10 PRINT "{clr}{yellow}HELLO{3 down}{red}WORLD"
```

| Write | For |
| --- | --- |
| `{clr}`, `{home}` | Clear the screen, move to the top left |
| `{up}`, `{down}`, `{left}`, `{right}` | Move the cursor |
| `{rvs on}`, `{rvs off}` | Reversed text |
| `{black}`, `{white}`, `{red}`, `{cyan}`, `{purple}`, `{green}`, `{blue}`, `{yellow}`, `{orange}`, `{brown}`, `{pink}`, `{dark gray}`, `{gray}`, `{light green}`, `{light blue}`, `{light gray}` | Text colour |
| `{shift-a}`, `{cbm-a}` | The graphics on a key with Shift or the Commodore key |
| `{5 down}` or `{down*5}` | The same key several times |
| `{147}` or `{$93}` | Any PETSCII code |

petcat's short names, such as `{wht}`, `{rght}` and `{rvon}`, work too.

## Problems

Mistakes show while you type, on the line they are in. KickStudio finds missing or repeated line numbers, unknown keys, brackets that don't match, statements that BASIC doesn't have, and jumps to lines that don't exist. BASIC itself finds the rest when the program runs, such as `?TYPE MISMATCH`.
