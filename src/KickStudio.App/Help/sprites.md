# Sprite editor

Open or create a sprite sheet with **File > New Sprite Sheet**. A sheet (`*.sprites.json`) holds any number of 24x21 sprites, their animations and their objects.

## Painting

- Pick a pen: **Erase**, **Sprite** (the sprite's own color), **MC 1** or **MC 2**. Left click paints with the pen; right click erases.
- **Hires** sprites are 24x21 pixels in one color. **Multicolor** sprites are 12x21 double-wide pixels in up to three colors: the sprite color plus the two shared colors MC 1 ($d025) and MC 2 ($d026).
- **Background** only changes how the editor shows the sprite ($d021 in your game).
- **Flip ↔**, **Flip ↕** and the four **Shift** buttons move the pixels. **Clear** empties the sprite.
- Ctrl+Z undoes, Ctrl+Y redoes.

The sprite list on the left names each sprite (type a name and press Enter). **New** adds an empty sprite, **Duplicate** copies the selected one, **Move up** and **Move down** reorder, **Delete** removes it. Animations and objects follow when sprites move or go.

## Importing a picture

**Import PNG** (under the sprite list) cuts a picture (PNG, GIF, BMP or JPG) into 24x21 pieces, left to right and top to bottom, and adds each as a sprite after the others. Draw multicolor sprites at their on-screen size (each pixel two wide).

- Transparent pixels are background. A picture without transparency uses its top-left pixel's color as the background.
- Every pixel is matched to the nearest C64 color. Each sprite becomes hires or multicolor, whichever matches the picture better, and gets its own color.
- A sheet with no multicolor sprites yet takes the two shared colors ($d025, $d026) from the picture; otherwise it keeps them.
- Empty pieces are skipped. Ctrl+Z undoes the import.

## Preview and animations

The preview shows the sprite at real size, with **Expand X** and **Expand Y** (the $d01d and $d017 doubling).

An animation is a named list of sprite numbers, such as `0 1 2 1`, with a speed in **Frames per second**. **Play** runs it in the preview.

For a figure of several sprites, turn on **Frames are objects**. The numbers are then those in the list of objects, and each frame is a whole object. In KickStudio BASIC, `SPRITE 1, HERO.WALK(T / 6), X, Y` shows it. See [SPRITE](basic-keywords.md#sprite).

## Objects: big and layered sprites

An object combines hardware sprites into one picture you paint as a whole:

- **Panels**: a grid of up to 4x4 sprites, such as 2x2 for 48x42 pixels.
- **Stacked layers**: up to 4 sprites drawn over each other at the same place, such as a hires outline over a multicolor body. Pick a kind when you make one: Hires, Multicolor, Hires over multicolor, Hires over hires, or Multicolor over multicolor.

Set **Columns**, **Rows** and the kind, then click **New** in the Objects panel. KickStudio makes new sprites for every cell of every layer.

In the layer panel:

- Click a layer to paint on it. Layer 1 is the front.
- **Add** a hires or multicolor layer (it goes behind the others), **Remove** a layer and its sprites, and move layers to the front or back.
- **Layer X offset** and **Layer Y offset** move a layer against the others, in hires pixels.
- **Show**, **Dim** or **Hide** the other layers while you paint.

Flips and shifts work on the whole object. **Copy** makes a copy of the object and its sprites, ready to be its next animation frame.

The C64 draws lower-numbered sprites in front, so put part n of an object in hardware sprite n (counting from the first sprite you use). The exported tables are in that order: front layer first, then row by row.

## In your code

For `assets/hero.sprites.json` with sprites named `stand` and `walk1`, an animation `walk` and an object `ship`:

| Label | Meaning |
| --- | --- |
| `hero` | Address of the first sprite (64-byte aligned) |
| `hero_stand`, `hero_walk1` | Address of each sprite |
| `HERO_COUNT` | Number of sprites |
| `HERO_POINTER` | Sprite pointer value of the first sprite: `(hero & $3fff) / 64` |
| `HERO_STAND_POINTER` | Pointer of each sprite (`HERO_POINTER + n`) |
| `HERO_STAND_COLOR`, `HERO_STAND_MULTICOLOR` | Each sprite's color, and 1 if it is multicolor |
| `HERO_MC1`, `HERO_MC2`, `HERO_BG` | Shared colors for $d025, $d026 and the background |
| `hero_walk_frames`, `HERO_WALK_LENGTH` | An animation's pointer values, and how many there are. When the frames are objects, the addresses of their `_pointers` tables, two bytes each |
| `HERO_SHIP_SPRITES`, `HERO_SHIP_WIDTH`, `HERO_SHIP_HEIGHT` | An object's sprite count and size in pixels |
| `HERO_SHIP_MULTICOLOR` | $d01c bits for the object when its parts use sprites 0 up |
| `hero_ship_pointers`, `hero_ship_x`, `hero_ship_y`, `hero_ship_colors` | Per part: pointer, pixel offset from the object's corner, and color |

Show a sprite:

```
        lda #HERO_STAND_POINTER
        sta $07f8           // pointer for sprite 0 (screen at $0400)
        lda #HERO_STAND_COLOR
        sta $d027
        lda #HERO_MC1
        sta $d025
        lda #HERO_MC2
        sta $d026
        lda #1
        sta $d015           // sprite 0 on
```

Show an object at (x, y), parts in sprites 0 up:

```
        ldx #0
!:      lda hero_ship_pointers,x
        sta $07f8,x
        lda hero_ship_colors,x
        sta $d027,x
        txa
        asl
        tay
        lda hero_ship_x,x
        clc
        adc #100            // x
        sta $d000,y
        lda hero_ship_y,x
        clc
        adc #120            // y
        sta $d001,y
        inx
        cpx #HERO_SHIP_SPRITES
        bne !-
        lda #HERO_SHIP_MULTICOLOR
        sta $d01c
```

The pointer values assume the sprites are in the same 16 KB VIC bank as the screen. Leave **Address** empty to place the sheet automatically, or give a 64-byte aligned address such as `$2000`.

## More than 8 sprites: the multiplexer

Every project with a sprite sheet also gets `build/gen/multiplexer.asm`: up to 24 sprites on the 8 hardware sprites. It is not in `assets.asm`, so import it where its code should go (about 680 bytes):

```
#import "multiplexer.asm"

        lda #<frame             // your routine, called once a frame (or lda #0 / ldx #0)
        ldx #>frame
        jsr mpx_start           // takes over the raster interrupt at $0314
loop:   lda mpx_frame
!:      cmp mpx_frame           // wait for the next frame
        beq !-
        // set mpx_x, mpx_xhi, mpx_y, mpx_ptr and mpx_color for sprites 0-23
        jmp loop
frame:  jsr sound_play
        rts
```

Each frame, below the text area, it sorts the sprites by y, shows the first 8, then calls your routine. Raster interrupts move each hardware sprite further down as soon as the sprite 8 places before it in y order has finished. So at most 8 sprites can share a band of 23 lines; a sprite that doesn't fit is left out for that frame. Set `mpx_y` to `MPX_HIDE` to hide a sprite, add `MPX_MULTICOLOR` to its color for multicolor, and set `mpx_screen` to the high byte of the shown screen when it isn't $0400. `examples/kick-assembler/sprite-swarm` shows 24 balls with it.

With all 24 sprites on screen the sort can take about 90 lines, so your once-a-frame routine may only start near the top of the next frame. Registers that must change in the border, such as `$d011`, `$d016` and `$d018` for a scroll or a screen switch, go in a second routine that runs first, at line `MPX_BOTTOM`, before the sort:

```
        lda #<early             // or lda #0 / ldx #0 to remove it
        ldx #>early
        jsr mpx_set_raster      // before or after mpx_start
        ...
early:  lda scroll_x            // runs with interrupts off: keep it short
        sta $d016
        rts
```

It may use A, X and Y. The sprites wait for it, so keep it to a few register writes, and keep bit 7 of `$d011` at 0 (it is bit 8 of the raster line the multiplexer sets).
