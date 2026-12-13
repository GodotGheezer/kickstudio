// Cave Runner: KickStudio's scrolling sample.
//
// A sideways scroller: fly through a cave that scrolls one pixel a frame. Up and down on the joystick (port 2) steer;
// touching the rock ends the run. The score is the distance flown, with a bonus for every lap of the cave.
//
// What it shows:
//   assets/cave.map.json         a 128x12 map of 2x2 tiles stored by COLUMNS, so each new screen column reads 12
//                                bytes in a row (cave_map + column * CAVE_MAP_H). cave_draw() draws the first screen.
//   assets/rock.charset.json     multicolour rock chars that all use colour RAM 8 + red, so colour RAM never scrolls,
//                                plus the C64 font in chars 0-63 for the score line
//   assets/ship.sprites.json     the ship and the crash animation (ship_crash_frames)
//   assets/title.screen.json     the title screen in the ROM font, shown with title_show()
//   assets/music.song.json       the in-game tune;  assets/effects.sound.json: crash and lap
//   kickstudio.json              Output: D64. The build writes build/caverunner.d64 and F5 starts it from disk.
//
// How the scrolling works: two screens, $0400 and $0800. $d016 moves the shown one left a pixel a frame (7 down to 0)
// while the other is filled with the same picture one char further on, plus the new column at the right. When the
// fine scroll wraps, the screens swap. A raster interrupt at the bottom plays the sound and starts the frame; one
// just above row 1 sets the fine scroll, so the score line on row 0 stays still.

.label tmp      = $02
.label ptr      = $04           // 2 bytes: the map column being drawn

.label SCREEN_A = $0400
.label SCREEN_B = $0800
.label COLORS   = $d800
.label JOY      = $dc00
.label SHIP_X   = 64            // ship's left edge in screen pixels (sprite x 88)
.label PLAY_COLOR = 8 | 2       // colour RAM of every playfield cell: multicolour, red
.label DUST     = 69            // the one see-through char that isn't a space (rock.charset.json)

BasicUpstart2(start)

// Code goes above the two screens ($0400-$0bff).
* = $0c00 "Main"
start:
        sei
        lda #$7f
        sta $dc0d
        lda $dc0d
        jsr sound_init
        lda #<irq_bottom
        sta $0314
        lda #>irq_bottom
        sta $0315
        lda #$fc
        sta $d012
        lda #$1b
        sta $d011
        lda #1
        sta $d01a
        lda #$08
        sta top_d016
        lda #$15
        sta top_d018
        cli

// ---------------------------------------------------------------------------------------------------------------
title:
        jsr wait_frame
        lda #0
        sta $d015
        jsr music_stop
        lda #$08                // what the top interrupt sets: no scrolling, the ROM font
        sta top_d016
        lda #TITLE_D018
        sta top_d018
        lda #$0b
        sta $d011               // blank while the title is copied; title_show turns the screen back on
        title_show()            // ROM font, text mode, VIC bank 0
        // Best distance on the title screen, row 14.
        ldx #0
        ldy #0
!:      lda best, x
        jsr bcd_digits
        sta SCREEN_A + 14 * 40 + 18, y
        lda tmp
        sta SCREEN_A + 14 * 40 + 19, y
        lda #3
        sta COLORS + 14 * 40 + 18, y
        sta COLORS + 14 * 40 + 19, y
        iny
        iny
        inx
        cpx #3
        bne !-
        jsr wait_release
!:      jsr wait_frame
        lda JOY
        and #$10
        bne !-
        jsr new_run

// ---------------------------------------------------------------------------------------------------------------
run:
        jsr wait_frame
        jsr show_ship
        lda crashed
        bne crashing
        jsr scroll
        jsr steer
        jsr check_rock
        jsr draw_hud
        jmp run
crashing:
        inc crashed
        lda crashed
        cmp #120
        bcc run
        // Best distance.
        lda dist
        cmp best
        bcc title_again
        bne new_best
        lda dist + 1
        cmp best + 1
        bcc title_again
        bne new_best
        lda dist + 2
        cmp best + 2
        bcc title_again
new_best:
        lda dist
        sta best
        lda dist + 1
        sta best + 1
        lda dist + 2
        sta best + 2
title_again:
        jmp title

// ---------------------------------------------------------------------------------------------------------------
new_run:
        jsr wait_frame
        lda #$0b
        sta $d011               // blank while drawing
        lda #$10 | ROCK_D018
        sta $d018
        sta top_d018
        lda #$10                // multicolour, 38 columns
        sta $d016
        sta top_d016
        lda #ROCK_BG
        sta $d021
        lda #0
        sta $d020
        lda #ROCK_MC1
        sta $d022
        lda #ROCK_MC2
        sta $d023
        lda #SHIP_MC1
        sta $d025
        lda #SHIP_MC2
        sta $d026
        lda #1
        sta $d01c
        lda #0
        sta $d010
        sta $d017
        sta $d01d

        // The first screen straight from the map, then one colour for the whole playfield.
        cave_draw(SCREEN_A + 40, COLORS + 40)
        ldx #0
!:      lda #PLAY_COLOR
        sta COLORS + 40, x
        sta COLORS + 40 + 256, x
        sta COLORS + 40 + 512, x
        sta COLORS + 40 + 960 - 256, x
        inx
        bne !-
        // Score line on both screens.
        ldx #39
!:      lda hud_text, x
        sta SCREEN_A, x
        sta SCREEN_B, x
        lda #1
        sta COLORS, x
        dex
        bpl !-

        lda #0
        sta column
        sta lap
        sta crashed
        sta dist
        sta dist + 1
        sta dist + 2
        sta front
        lda #7
        sta xs
        lda #120
        sta ship_y
        lda #SHIP_SHIP_POINTER
        sta SCREEN_A + $3f8
        sta SCREEN_B + $3f8
        lda #SHIP_SHIP_COLOR
        sta $d027
        lda #SUBTUNE_RUN
        jsr music_start
        lda #$1b
        sta $d011
        rts

// ---------------------------------------------------------------------------------------------------------------
// One pixel a frame. xs counts 7 down to 0; at 4 the back screen gets the shifted copy, at 3 the new column, and when
// xs wraps the screens swap.
scroll:
        dec xs
        bpl !++
        lda #7
        sta xs
        lda front
        eor #1
        sta front
        inc column              // the world column at the screen's left edge
        bne !+
        inc lap                 // 256 columns = 128 tiles: the whole cave
        lda #SFX_LAP
        jsr sfx_play
        lda #$10
        jsr add_dist
!:      lda #1
        jsr add_dist
!:      lda front
        tax
        lda d018_of, x
        sta top_d018
        lda xs
        ora #$10
        sta top_d016
        lda xs
        cmp #4
        bne !+
        lda front
        beq copy_a_to_b
        jmp copy_b_to_a
!:      cmp #3
        bne !+
        jmp new_column
!:      rts

// The back screen = the front one, one char further on (rows 1-24, 39 columns).
copy_a_to_b:
        ldx #0
!:
.for (var r = 1; r < 25; r++) {
        lda SCREEN_A + r * 40 + 1, x
        sta SCREEN_B + r * 40, x
}
        inx
        cpx #39
        beq !+
        jmp !-
!:      rts

copy_b_to_a:
        ldx #0
!:
.for (var r = 1; r < 25; r++) {
        lda SCREEN_B + r * 40 + 1, x
        sta SCREEN_A + r * 40, x
}
        inx
        cpx #39
        beq !+
        jmp !-
!:      rts

// Cell column cx (0 left, 1 right) of each map tile in the column, into column 39 of screen.
.macro column_into(screen, cx) {
.for (var ty = 0; ty < 12; ty++) {
        ldy #ty
        lda (ptr), y
        tax
        lda cave_tiles + cx * CAVE_TILE_COUNT, x
        sta screen + (1 + ty * 2) * 40 + 39
        lda cave_tiles + (2 + cx) * CAVE_TILE_COUNT, x
        sta screen + (2 + ty * 2) * 40 + 39
}
        rts
}

// Column 39 of the back screen: world column (column + 40). The map is stored by columns, so its 12 tiles are
// together at cave_map + tile column * CAVE_MAP_H. Each tile gives two chars: its left or right cell, top and bottom.
new_column:
        lda column
        clc
        adc #40
        sta tmp                 // world char column (wraps at 256 = the cave's 128 tiles)
        lsr                     // tile column
        sta ptr
        lda #0
        sta ptr + 1
        // ptr = tile column * 12 = column * 8 + column * 4
        asl ptr
        rol ptr + 1
        asl ptr
        rol ptr + 1
        lda ptr
        ldx ptr + 1
        asl ptr
        rol ptr + 1
        clc
        adc ptr
        sta ptr
        txa
        adc ptr + 1
        sta ptr + 1
        lda ptr
        clc
        adc #<cave_map
        sta ptr
        lda ptr + 1
        adc #>cave_map
        sta ptr + 1
        // Four unrolled versions: back screen A or B, left or right cell of the tiles.
        lda tmp
        and #1
        asl
        ora front
        asl
        tax
        lda column_jobs + 1, x
        pha
        lda column_jobs, x
        pha
        rts                     // jumps to the version (address - 1 on the stack)
column_jobs:
        .word b_left - 1, a_left - 1, b_right - 1, a_right - 1
b_left:
        column_into(SCREEN_B, 0)
a_left:
        column_into(SCREEN_A, 0)
b_right:
        column_into(SCREEN_B, 1)
a_right:
        column_into(SCREEN_A, 1)

// ---------------------------------------------------------------------------------------------------------------
steer:
        lda JOY
        sta tmp
        and #%00000001          // up
        bne !+
        lda ship_y
        cmp #58
        bcc !+
        dec ship_y
        dec ship_y
!:      lda tmp
        and #%00000010          // down
        bne !+
        lda ship_y
        cmp #226
        bcs !+
        inc ship_y
        inc ship_y
!:      rts

// Rock under the ship's nose, top or bottom? Reads the chars on the front screen at three points of the ship.
check_rock:
        lda #SHIP_X + 21        // nose: pixel 21, line 10 of the sprite
        ldy #10
        jsr solid_at
        bcs crash
        lda #SHIP_X + 7         // top: pixel 7, line 7
        ldy #7
        jsr solid_at
        bcs crash
        lda #SHIP_X + 7         // bottom: pixel 7, line 14
        ldy #14
        jsr solid_at
        bcs crash
        rts
crash:
        lda #1
        sta crashed
        lda #SFX_CRASH
        jsr sfx_play
        jmp music_stop

// A = screen x (pixels from the left edge), Y = line in the ship sprite. Carry set if that char is rock.
solid_at:
        sec
        sbc xs                  // the fine scroll moves the chars right by xs pixels
        lsr
        lsr
        lsr
        sta tmp                 // char column
        tya
        clc
        adc ship_y
        sec
        sbc #50                 // the text area starts at raster line 50
        lsr
        lsr
        lsr
        tay                     // char row
        lda row_lo, y
        clc
        adc tmp
        sta ptr
        lda row_hi, y
        adc #0
        ldx front
        clc
        adc screen_hi, x
        sta ptr + 1
        ldy #0
        lda (ptr), y
        cmp #32
        beq !+
        cmp #DUST
        beq !+
        sec
        rts
!:      clc
        rts

show_ship:
        lda #SHIP_X + 24
        sta $d000
        lda ship_y
        sta $d001
        lda #1
        sta $d015
        lda crashed
        beq !+
        lsr
        lsr
        lsr
        cmp #SHIP_CRASH_LENGTH
        bcs hide
        tay
        lda ship_crash_frames, y
        sta SCREEN_A + $3f8
        sta SCREEN_B + $3f8
        lda #SHIP_CRASH0_COLOR
        sta $d027
!:      rts
hide:   lda #0
        sta $d015
        rts

// ---------------------------------------------------------------------------------------------------------------
// A = BCD to add to the distance (low byte).
add_dist:
        sed
        clc
        adc dist + 2
        sta dist + 2
        lda dist + 1
        adc #0
        sta dist + 1
        lda dist
        adc #0
        sta dist
        cld
        rts

// Distance and lap on row 0 of both screens.
draw_hud:
        ldx #0
        ldy #0
!:      lda dist, x
        jsr bcd_digits
        sta SCREEN_A + 6, y
        sta SCREEN_B + 6, y
        lda tmp
        sta SCREEN_A + 7, y
        sta SCREEN_B + 7, y
        iny
        iny
        inx
        cpx #3
        bne !-
        lda lap
        and #$0f
        ora #$30
        sta SCREEN_A + 37
        sta SCREEN_B + 37
        rts

// A = BCD byte: A = screen code of the high digit, tmp = the low digit.
bcd_digits:
        pha
        and #$0f
        ora #$30
        sta tmp
        pla
        lsr
        lsr
        lsr
        lsr
        ora #$30
        rts

wait_frame:
        lda #0
        sta frame
!:      lda frame
        beq !-
        rts

wait_release:
        jsr wait_frame
        lda JOY
        and #$10
        beq wait_release
        rts

// ---------------------------------------------------------------------------------------------------------------
// Bottom of the screen: the frame starts. The score line has no fine scroll.
irq_bottom:
        asl $d019
        lda top_d016
        and #%11111000
        sta $d016
        lda #<irq_top
        sta $0314
        lda #>irq_top
        sta $0315
        lda #$3a                // the last line of row 0, which is blank in the font
        sta $d012
        inc frame
        jsr sound_play
        jmp $ea81

// The last line of row 0, just above row 1: the fine scroll and the shown screen for the playfield. The writes land
// late in that line, where the font's bottom row is blank, and before row 1's characters are fetched.
irq_top:
        asl $d019
        lda top_d016
        sta $d016
        lda top_d018
        sta $d018
        lda #<irq_bottom
        sta $0314
        lda #>irq_bottom
        sta $0315
        lda #$fc
        sta $d012
        jmp $ea81

// ---------------------------------------------------------------------------------------------------------------
d018_of:   .byte $10 | ROCK_D018, $20 | ROCK_D018
screen_hi: .byte >SCREEN_A, >SCREEN_B
row_lo:
.for (var r = 0; r < 25; r++) {
        .byte <(r * 40)
}
row_hi:
.for (var r = 0; r < 25; r++) {
        .byte >(r * 40)
}

.encoding "screencode_upper"
hud_text:  .text " DIST 000000"
           .fill 21, 32
           .text "LAP 0  "

frame:     .byte 0
front:     .byte 0              // 0: SCREEN_A shows, 1: SCREEN_B
xs:        .byte 0
column:    .byte 0
lap:       .byte 0
ship_y:    .byte 0
crashed:   .byte 0              // 0 = flying, else frames since the crash
dist:      .byte 0, 0, 0        // BCD
best:      .byte 0, 0, 0
top_d016:  .byte 0
top_d018:  .byte 0

#import "assets.asm"
