// Nebula Guard: KickStudio's sample game.
//
// A one-screen shooter built only from KickStudio assets and the labels the build generates for them:
//   assets/title.bitmap.json     title picture (multicolour bitmap at $6000)      title_show()
//   assets/font.charset.json     multicolour charset with the C64 font in 0-63    FONT_D018, FONT_MC1 ...
//   assets/playfield.map.json    2x2 tiles, 20x12 map: stars, a planet, a city    playfield_draw()
//   assets/sprites.sprites.json  the ship (an object of two stacked layers),      sprites_ship_*, sprites_alien_fly_frames,
//                                aliens, explosions, the shot and the bomb        sprites_boom_frames, SPRITES_SHOT_POINTER ...
//   assets/gameover.screen.json  PETSCII game over screen in the ROM font         gameover_show()
//   assets/music.song.json       three tunes (title, game, game over)            SUBTUNE_TITLE, music_start ...
//   assets/effects.sound.json    shoot, explode, death, level up                 SFX_SHOOT, sfx_play ...
//
// Joystick in port 2. Runs on PAL and NTSC machines: the music skips every 6th frame on NTSC so it keeps its PAL tempo.

// ---------------------------------------------------------------------------------------------------------------
// Zero page (defined before use so Kick Assembler uses zero-page addressing). The sound player owns $fb/$fc.
.label tmp      = $02
.label tmp2     = $03
.label ptr      = $04           // 2 bytes

// Hardware sprites
.label SPR_OUTLINE = 0          // ship, front layer (hires outline)
.label SPR_BODY    = 1          // ship, back layer (multicolour body); also the ship's explosion
.label SPR_SHOT    = 2
.label SPR_BOMB    = 3
.label SPR_ALIEN   = 4          // aliens use sprites 4-7
.label ALIENS      = 4

.label SCREEN      = $0400
.label COLORS      = $d800
.label SHIP_Y      = 196        // sprite y of the ship
.label JOY         = $dc00      // joystick port 2

// Game states
.label ST_TITLE    = 0
.label ST_PLAY     = 1
.label ST_OVER     = 2

BasicUpstart2(start)

* = $0810 "Main"
start:
        sei
        lda #$7f
        sta $dc0d               // no CIA timer interrupts: a raster interrupt drives the game
        lda $dc0d
        jsr detect_ntsc
        jsr sound_init
        lda #<irq
        sta $0314
        lda #>irq
        sta $0315
        lda #$fc                // below the 25th text row on PAL and NTSC
        sta $d012
        lda #$1b
        sta $d011
        lda #1
        sta $d01a
        lda #$2a
        sta seed
        cli

// ---------------------------------------------------------------------------------------------------------------
// Title: the bitmap and its tune. Fire starts a game.
title:
        lda #0
        sta $d015
        sta $d020
        lda #$0b
        sta $d011               // blank the screen while the picture is copied
        title_show()            // colours, VIC bank 1, bitmap mode
        lda #SUBTUNE_TITLE
        jsr music_start
        jsr wait_release
!:      jsr wait_frame
        inc seed                // the time the player takes makes the game different each time
        bne !+
        inc seed
!:      lda JOY
        and #$10
        bne !--
        jsr new_game

// ---------------------------------------------------------------------------------------------------------------
// The game loop: one pass per frame, started by the raster interrupt.
play:
        jsr wait_frame
        jsr show_sprites        // registers first, while the beam is in the border
        jsr move_ship
        jsr move_shot
        jsr move_bomb
        jsr move_aliens
        jsr draw_hud
        lda state
        cmp #ST_OVER
        bne play
        jmp game_over

// ---------------------------------------------------------------------------------------------------------------
new_game:
        lda #$0b
        sta $d011               // screen off while it is drawn
        lda $dd00
        ora #%00000011          // VIC bank 0 again (the title used bank 1)
        sta $dd00
        lda #$10 | FONT_D018    // screen at $0400, the game charset
        sta $d018
        lda #$18                // multicolour text, 40 columns
        sta $d016
        lda #0
        sta $d020
        lda #FONT_BG
        sta $d021
        lda #FONT_MC1
        sta $d022
        lda #FONT_MC2
        sta $d023
        lda #SPRITES_MC1
        sta $d025
        lda #SPRITES_MC2
        sta $d026
        lda #SPRITES_SHIP_MULTICOLOR | %11110000   // ship body and the aliens are multicolour
        sta $d01c
        lda #0
        sta $d017
        sta $d01d
        sta $d01b               // sprites in front of the playfield

        // Row 0 is the score line; the map fills rows 1-24.
        ldx #39
!:      lda #32
        sta SCREEN, x
        lda #1
        sta COLORS, x
        dex
        bpl !-
        playfield_draw(SCREEN + 40, COLORS + 40)
        ldx #hud_text_end - hud_text - 1
!:      lda hud_text, x
        sta SCREEN + 1, x
        lda #3
        sta COLORS + 1, x
        dex
        bpl !-

        lda #0
        sta score
        sta score + 1
        sta score + 2
        sta level
        sta kills
        sta bomb_on
        sta shot_on
        lda #3
        sta lives
        lda #ST_PLAY
        sta state
        jsr new_ship
        lda #SUBTUNE_GAME
        jsr music_start
        lda #$1b
        sta $d011
        rts

// The ship (re)appears in the middle; aliens start again from the top.
new_ship:
        lda #76
        sta ship_x
        lda #0
        sta ship_dead
        sta bomb_on
        sta shot_on
        ldx #ALIENS - 1
!:      lda #0
        sta alien_state, x
        txa
        asl
        asl
        asl
        asl
        adc #20
        sta alien_timer, x      // they come in one by one
        dex
        bpl !-
        // Ship parts: pointer and colour from the object tables, front layer first.
        ldx #SPRITES_SHIP_SPRITES - 1
!:      lda sprites_ship_pointers, x
        sta SCREEN + $3f8 + SPR_OUTLINE, x
        lda sprites_ship_colors, x
        sta $d027 + SPR_OUTLINE, x
        dex
        bpl !-
        lda #SPRITES_SHOT_POINTER
        sta SCREEN + $3f8 + SPR_SHOT
        lda #SPRITES_SHOT_COLOR
        sta $d027 + SPR_SHOT
        lda #SPRITES_BOMB_POINTER
        sta SCREEN + $3f8 + SPR_BOMB
        lda #SPRITES_BOMB_COLOR
        sta $d027 + SPR_BOMB
        rts

// ---------------------------------------------------------------------------------------------------------------
// Joystick: left/right moves 2 pixels a frame, fire launches the shot when it is free.
move_ship:
        lda ship_dead
        beq !+
        jmp ship_exploding
!:      lda JOY
        sta tmp
        and #%00000100          // left
        bne !+
        lda ship_x
        cmp #4
        bcc !+
        dec ship_x
!:      lda tmp
        and #%00001000          // right
        bne !+
        lda ship_x
        cmp #152
        bcs !+
        inc ship_x
!:      lda tmp
        and #%00010000          // fire
        bne !+
        lda shot_on
        bne !+
        lda ship_x
        sta shot_x
        lda #SHIP_Y - 6
        sta shot_y
        lda #1
        sta shot_on
        lda #SFX_SHOOT
        jsr play_sfx
!:      rts

ship_exploding:
        inc ship_dead
        lda ship_dead
        cmp #90
        bcc !+
        dec lives
        beq !++
        jmp new_ship
!:      rts
!:      lda #ST_OVER
        sta state
        rts

// The shot flies up 6 pixels a frame and hits aliens on the way.
move_shot:
        lda shot_on
        beq !+++
        lda shot_y
        sec
        sbc #6
        sta shot_y
        cmp #36
        bcs !+
        lda #0
        sta shot_on
        rts
!:      ldx #ALIENS - 1
!:      lda alien_state, x
        cmp #1
        bne next_alien
        lda shot_x
        sec
        sbc alien_xs, x
        jsr absolute
        cmp #6
        bcs next_alien
        lda shot_y
        sec
        sbc alien_y, x
        jsr absolute
        cmp #12
        bcs next_alien
        // Hit.
        lda #0
        sta shot_on
        jsr explode_alien
        jsr add_score
        rts
next_alien:
        dex
        bpl !-
!:      rts

// The bomb falls 3 pixels a frame and destroys the ship if it touches it.
move_bomb:
        lda bomb_on
        beq !+
        lda bomb_y
        clc
        adc #3
        sta bomb_y
        cmp #236
        bcc hit_ship
        lda #0
        sta bomb_on
!:      rts
hit_ship:
        lda ship_dead
        bne !-
        lda bomb_x
        sec
        sbc ship_x
        jsr absolute
        cmp #5
        bcs !-
        lda bomb_y
        sec
        sbc #SHIP_Y
        jsr absolute
        cmp #10
        bcs !-
        lda #0
        sta bomb_on
        jmp kill_ship

kill_ship:
        lda #1
        sta ship_dead
        lda #SFX_DEATH
        jmp play_sfx

// ---------------------------------------------------------------------------------------------------------------
// Aliens: 0 = waiting (timer), 1 = flying, 2 = exploding.
move_aliens:
        inc anim
        ldx #ALIENS - 1
alien_loop:
        lda alien_state, x
        beq alien_wait
        cmp #1
        beq alien_fly
        // Exploding: four frames of the boom animation, 4 frames each.
        inc alien_timer, x
        lda alien_timer, x
        cmp #SPRITES_BOOM_LENGTH * 4
        bcc alien_next
        lda #0
        sta alien_state, x
        jsr rnd
        and #31
        adc #20
        sta alien_timer, x
        jmp alien_next
alien_wait:
        dec alien_timer, x
        bne alien_next
        jsr spawn_alien
        jmp alien_next
alien_fly:
        // Down by the level's speed (in quarter pixels), and side to side along a sine wave.
        ldy level
        lda alien_frac, x
        clc
        adc speeds, y
        tay
        and #3
        sta alien_frac, x
        tya
        lsr
        lsr
        clc
        adc alien_y, x
        sta alien_y, x
        cmp #238
        bcc !+
        lda #0                  // gone past the city: try again from the top
        sta alien_state, x
        lda #10
        sta alien_timer, x
        jmp alien_next
!:      inc alien_phase, x
        lda alien_phase, x
        and #63
        tay
        lda alien_base, x
        clc
        adc sine, y
        sta alien_xs, x
        jsr alien_vs_ship
        jsr maybe_bomb
alien_next:
        dex
        bpl alien_loop
        rts

spawn_alien:
        jsr rnd
        and #127
        cmp #109
        bcc !+
        sbc #64
!:      adc #24                 // base x 24-132: the sine wave adds -20 to 20
        sta alien_base, x
        jsr rnd
        sta alien_phase, x
        lda #30                 // just above the top of the playfield
        sta alien_y, x
        lda #0
        sta alien_frac, x
        lda #1
        sta alien_state, x
        lda alien_colors, x
        sta $d027 + SPR_ALIEN, x
        rts

alien_vs_ship:
        lda ship_dead
        bne !+
        lda alien_xs, x
        sec
        sbc ship_x
        jsr absolute
        cmp #8
        bcs !+
        lda alien_y, x
        sec
        sbc #SHIP_Y
        jsr absolute
        cmp #14
        bcs !+
        jsr explode_alien
        jmp kill_ship
!:      rts

// One bomb at a time, from an alien in the upper part of the screen, more often on later levels.
maybe_bomb:
        lda bomb_on
        bne !+
        lda ship_dead
        bne !+
        lda alien_y, x
        cmp #60
        bcc !+
        cmp #170
        bcs !+
        jsr rnd
        and #63
        ldy level
        cmp bomb_odds, y
        bcs !+
        lda alien_xs, x
        sta bomb_x
        lda alien_y, x
        adc #6
        sta bomb_y
        lda #1
        sta bomb_on
!:      rts

explode_alien:
        lda #2
        sta alien_state, x
        lda #0
        sta alien_timer, x
        lda #SPRITES_BOOM0_COLOR
        sta $d027 + SPR_ALIEN, x
        lda #SFX_EXPLODE
        jmp play_sfx

// 50 points an alien, a level every 10 aliens.
add_score:
        sed
        lda score + 2
        clc
        adc #$50
        sta score + 2
        lda score + 1
        adc #0
        sta score + 1
        lda score
        adc #0
        sta score
        cld
        inc kills
        lda kills
        cmp #10
        bcc !+
        lda #0
        sta kills
        lda level
        cmp #MAX_LEVEL
        bcs !+
        inc level
        lda #SFX_LEVELUP
        jsr play_sfx
!:      rts

// ---------------------------------------------------------------------------------------------------------------
// Writes every sprite's pointer, colour and position from the game state.
show_sprites:
        lda #0
        sta msb
        sta enable
        // Ship: both layers at the same place (the object's part offsets are added, in 2-pixel units).
        lda ship_dead
        bne ship_boom
        ldx #SPRITES_SHIP_SPRITES - 1
!:      lda sprites_ship_x, x
        lsr
        clc
        adc ship_x
        jsr set_x
        lda sprites_ship_y, x
        clc
        adc #SHIP_Y
        jsr set_y
        lda sprites_ship_pointers, x
        sta SCREEN + $3f8 + SPR_OUTLINE, x
        lda sprites_ship_colors, x
        sta $d027 + SPR_OUTLINE, x
        lda bits, x
        ora enable
        sta enable
        dex
        bpl !-
        jmp shot_sprite
ship_boom:
        // The body sprite shows the explosion; the outline is hidden. After the explosion nothing shows.
        lda ship_dead
        lsr
        lsr
        cmp #SPRITES_BOOM_LENGTH
        bcs shot_sprite
        tay
        lda sprites_boom_frames, y
        sta SCREEN + $3f8 + SPR_BODY
        lda #SPRITES_BOOM0_COLOR
        sta $d027 + SPR_BODY
        ldx #SPR_BODY
        lda ship_x
        jsr set_x
        lda #SHIP_Y
        jsr set_y
        lda #1 << SPR_BODY
        sta enable
shot_sprite:
        lda shot_on
        beq !+
        ldx #SPR_SHOT
        lda shot_x
        jsr set_x
        lda shot_y
        jsr set_y
        lda enable
        ora #1 << SPR_SHOT
        sta enable
!:      lda bomb_on
        beq !+
        ldx #SPR_BOMB
        lda bomb_x
        jsr set_x
        lda bomb_y
        jsr set_y
        lda enable
        ora #1 << SPR_BOMB
        sta enable
!:      ldx #ALIENS - 1
alien_sprite:
        lda alien_state, x
        beq alien_hidden
        cmp #1
        bne !+
        lda anim
        lsr
        lsr
        lsr
        and #SPRITES_ALIEN_FLY_LENGTH - 1
        tay
        lda sprites_alien_fly_frames, y
        jmp !++
!:      lda alien_timer, x
        lsr
        lsr
        tay
        lda sprites_boom_frames, y
!:      sta SCREEN + $3f8 + SPR_ALIEN, x
        txa
        pha
        clc
        adc #SPR_ALIEN
        tax
        pla
        tay
        lda alien_xs, y
        jsr set_x
        lda alien_y, y
        jsr set_y
        lda enable
        ora bits, x
        sta enable
        tya
        tax
alien_hidden:
        dex
        bpl alien_sprite
        lda msb
        sta $d010
        lda enable
        sta $d015
        rts

// A = x in 2-pixel steps (0-159, 0 is the left edge of the screen), X = sprite. Keeps X and Y.
set_x:
        clc
        adc #12                 // the screen starts at sprite x 24
        asl                     // carry = bit 8 of the sprite x
        sta tmp
        lda bits, x
        bcc !+
        ora msb
        sta msb
        jmp !++
!:      eor #$ff
        and msb
        sta msb
!:      txa
        asl
        sta tmp2
        tya
        pha
        ldy tmp2
        lda tmp
        sta $d000, y
        pla
        tay
        rts

// A = sprite y, X = sprite. Keeps X and Y.
set_y:
        sta tmp
        txa
        asl
        sta tmp2
        tya
        pha
        ldy tmp2
        lda tmp
        sta $d001, y
        pla
        tay
        rts

// ---------------------------------------------------------------------------------------------------------------
// Score and lives in row 0.
draw_hud:
        ldx #0
        ldy #0
!:      lda score, x
        lsr
        lsr
        lsr
        lsr
        ora #$30                // screen code of "0"
        sta SCREEN + 7, y
        lda score, x
        and #$0f
        ora #$30
        sta SCREEN + 8, y
        lda #1
        sta COLORS + 7, y
        sta COLORS + 8, y
        iny
        iny
        inx
        cpx #3
        bne !-
        ldx #0
        ldy #0
!:      lda best, x
        lsr
        lsr
        lsr
        lsr
        ora #$30
        sta SCREEN + 21, y
        lda best, x
        and #$0f
        ora #$30
        sta SCREEN + 22, y
        lda #7
        sta COLORS + 21, y
        sta COLORS + 22, y
        iny
        iny
        inx
        cpx #3
        bne !-
        // Lives as ship icons in columns 35-37.
        ldx #0
!:      lda #32
        cpx lives
        bcs !+
        lda #LIFE_CHAR
!:      sta SCREEN + 35, x
        lda #3
        sta COLORS + 35, x
        inx
        cpx #3
        bne !--
        rts

// ---------------------------------------------------------------------------------------------------------------
// Game over: the PETSCII screen, the jingle, the score and the best score.
game_over:
        jsr wait_frame
        lda #0
        sta $d015
        // Best score.
        lda score
        cmp best
        bcc not_best
        bne new_best
        lda score + 1
        cmp best + 1
        bcc not_best
        bne new_best
        lda score + 2
        cmp best + 2
        bcc not_best
new_best:
        lda score
        sta best
        lda score + 1
        sta best + 1
        lda score + 2
        sta best + 2
not_best:
        lda #$0b
        sta $d011
        gameover_show()         // the ROM font in text mode, VIC bank 0, screen on
        lda #SUBTUNE_GAMEOVER
        jsr music_start
        // Print the scores next to SCORE (row 12) and BEST (row 14).
        ldx #0
        ldy #0
!:      lda score, x
        jsr hex_digits
        sta SCREEN + 12 * 40 + 20, y
        lda tmp
        sta SCREEN + 12 * 40 + 21, y
        lda best, x
        jsr hex_digits
        sta SCREEN + 14 * 40 + 20, y
        lda tmp
        sta SCREEN + 14 * 40 + 21, y
        lda #7
        sta COLORS + 12 * 40 + 20, y
        sta COLORS + 12 * 40 + 21, y
        sta COLORS + 14 * 40 + 20, y
        sta COLORS + 14 * 40 + 21, y
        iny
        iny
        inx
        cpx #3
        bne !-
        // Wait two seconds, then for fire.
        ldx #100
!:      jsr wait_frame
        dex
        bne !-
        jsr wait_release
!:      jsr wait_frame
        lda JOY
        and #$10
        bne !-
        jmp title

// A = BCD byte: A = screen code of the high digit, tmp = the low digit.
hex_digits:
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

// ---------------------------------------------------------------------------------------------------------------
// Helpers

// sfx_play changes X and Y; the game keeps its loop counters in them.
play_sfx:
        stx save_x
        sty save_y
        jsr sfx_play
        ldx save_x
        ldy save_y
        rts

// A = |A| for a signed difference.
absolute:
        bpl !+
        eor #$ff
        clc
        adc #1
!:      rts

// 8-bit Galois LFSR: A = the next number (1-255).
rnd:
        lda seed
        asl
        bcc !+
        eor #$1d
!:      sta seed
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

// PAL has 312 raster lines, NTSC 263: the last line's low byte tells them apart.
detect_ntsc:
!:      lda $d012
!:      cmp $d012
        beq !-
        bmi !--
        ldx #0
        cmp #$20
        bcs !+
        inx
!:      stx ntsc
        rts

// The raster interrupt: once a frame, below the text area.
irq:
        asl $d019               // acknowledge
        inc frame
        lda ntsc
        beq !+
        inc ntsc_count          // NTSC: skip every 6th frame so the music keeps its PAL tempo
        lda ntsc_count
        cmp #6
        bcc !+
        lda #0
        sta ntsc_count
        jmp $ea81
!:      jsr sound_play
        jmp $ea81

// ---------------------------------------------------------------------------------------------------------------
// Data

.label MAX_LEVEL = 7
.label LIFE_CHAR = 87           // the ship icon in font.charset.json

speeds: .byte 3, 4, 5, 6, 7, 8, 9, 10   // alien fall speed per level, in quarter pixels a frame
bomb_odds: .byte 2, 3, 4, 5, 6, 8, 10, 12   // chance in 64, per alien and frame, that it drops the bomb
bits:   .byte 1, 2, 4, 8, 16, 32, 64, 128
alien_colors: .byte 5, 10, 13, 14
sine:   .byte 0, 2, 4, 6, 8, 9, 11, 13, 14, 15, 17, 18, 18, 19, 20, 20, 20, 20, 20, 19, 18, 18, 17, 15, 14, 13, 11, 9, 8, 6, 4, 2
        .byte 0, 254, 252, 250, 248, 247, 245, 243, 242, 241, 239, 238, 238, 237, 236, 236, 236, 236, 236, 237, 238, 238, 239, 241, 242, 243, 245, 247, 248, 250, 252, 254

.encoding "screencode_upper"
hud_text: .text "SCORE"
        .fill 9, 32
        .text "BEST"
hud_text_end:

// Variables
frame:      .byte 0
ntsc:       .byte 0
ntsc_count: .byte 0
seed:       .byte 0
save_x:     .byte 0
save_y:     .byte 0
state:      .byte 0
score:      .byte 0, 0, 0       // BCD, high byte first
best:       .byte 0, 0, 0
lives:      .byte 0
level:      .byte 0
kills:      .byte 0
anim:       .byte 0
msb:        .byte 0
enable:     .byte 0
ship_x:     .byte 0
ship_dead:  .byte 0             // 0 = alive, else frames since it was hit
shot_on:    .byte 0
shot_x:     .byte 0
shot_y:     .byte 0
bomb_on:    .byte 0
bomb_x:     .byte 0
bomb_y:     .byte 0
alien_state: .fill ALIENS, 0
alien_timer: .fill ALIENS, 0
alien_base:  .fill ALIENS, 0
alien_phase: .fill ALIENS, 0
alien_xs:    .fill ALIENS, 0
alien_y:     .fill ALIENS, 0
alien_frac:  .fill ALIENS, 0

// Every asset in the project: sprites, charset, map, screen, bitmap and the sound player.
#import "assets.asm"
