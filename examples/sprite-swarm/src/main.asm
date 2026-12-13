// Swarm: KickStudio's sprite multiplexer sample.
//
// 24 balls on the 8 hardware sprites. build/gen/multiplexer.asm (written in every project with a sprite sheet) sorts
// them by y each frame and reuses each hardware sprite further down the screen. This file only moves them.
//
//   assets/ball.sprites.json     one multicolour ball; each copy gets its own colour through mpx_color
//   assets/swarm.screen.json     the text, shown with swarm_show()
//   assets/music.song.json       Nebula Guard's title tune, played from the multiplexer's frame routine

.label tmp = $02

BasicUpstart2(start)

* = $0810 "Main"
start:
        sei
        swarm_show()                    // the screen at $0400 in the ROM font
        lda #BALL_MC1
        sta $d025
        lda #BALL_MC2
        sta $d026
        ldx #MPX_COUNT - 1
!:      lda #BALL_BALL_POINTER
        sta mpx_ptr, x
        lda colours, x
        ora #MPX_MULTICOLOR
        sta mpx_color, x
        dex
        bpl !-
        jsr move
        jsr sound_init
        lda #SUBTUNE_TITLE
        jsr music_start
        lda #<frame
        ldx #>frame
        jsr mpx_start                   // takes over the raster interrupt and turns interrupts on

main:
        lda mpx_frame
!:      cmp mpx_frame                   // wait for the next frame
        beq !-
        jsr move
        jmp main

// Called by the multiplexer once a frame, below the text area.
frame:
        jsr sound_play
        rts

// Ball n: x on a sine wave (each ball 16 steps further on), y = 45 + 7n plus a wobble of up to 24 lines.
move:
        inc phase_x
        inc phase_y
        inc phase_y
        ldx #MPX_COUNT - 1
!:      txa
        asl
        asl
        asl
        asl
        clc
        adc phase_x
        tay
        lda x_lo, y
        sta mpx_x, x
        lda x_hi, y
        sta mpx_xhi, x
        txa
        asl
        asl
        asl
        asl
        asl
        clc
        adc phase_y
        tay
        lda wobble, y
        clc
        adc y_base, x
        sta mpx_y, x
        dex
        bpl !-
        rts

phase_x: .byte 0
phase_y: .byte 0
y_base:  .byte 45, 52, 59, 66, 73, 80, 87, 94, 101, 108, 115, 122, 129, 136, 143, 150, 157, 164, 171, 178, 185, 192, 199, 206
colours: .byte 2, 5, 7, 10, 13, 14, 3, 4, 8, 15, 12, 6, 2, 5, 7, 10, 13, 14, 3, 4, 8, 15, 12, 6

x_lo:
        .byte $ac, $b0, $b3, $b7, $bb, $be, $c2, $c5, $c9, $cc, $d0, $d3, $d7, $da, $de, $e1
        .byte $e5, $e8, $eb, $ef, $f2, $f5, $f8, $fb, $fe, $01, $04, $07, $0a, $0d, $0f, $12
        .byte $15, $17, $1a, $1c, $1e, $21, $23, $25, $27, $29, $2b, $2d, $2f, $30, $32, $33
        .byte $35, $36, $37, $39, $3a, $3b, $3c, $3c, $3d, $3e, $3e, $3f, $3f, $40, $40, $40
        .byte $40, $40, $40, $40, $3f, $3f, $3e, $3e, $3d, $3c, $3c, $3b, $3a, $39, $37, $36
        .byte $35, $33, $32, $30, $2f, $2d, $2b, $29, $27, $25, $23, $21, $1e, $1c, $1a, $17
        .byte $15, $12, $0f, $0d, $0a, $07, $04, $01, $fe, $fb, $f8, $f5, $f2, $ef, $eb, $e8
        .byte $e5, $e1, $de, $da, $d7, $d3, $d0, $cc, $c9, $c5, $c2, $be, $bb, $b7, $b3, $b0
        .byte $ac, $a8, $a5, $a1, $9d, $9a, $96, $93, $8f, $8c, $88, $85, $81, $7e, $7a, $77
        .byte $73, $70, $6d, $69, $66, $63, $60, $5d, $5a, $57, $54, $51, $4e, $4b, $49, $46
        .byte $43, $41, $3e, $3c, $3a, $37, $35, $33, $31, $2f, $2d, $2b, $29, $28, $26, $25
        .byte $23, $22, $21, $1f, $1e, $1d, $1c, $1c, $1b, $1a, $1a, $19, $19, $18, $18, $18
        .byte $18, $18, $18, $18, $19, $19, $1a, $1a, $1b, $1c, $1c, $1d, $1e, $1f, $21, $22
        .byte $23, $25, $26, $28, $29, $2b, $2d, $2f, $31, $33, $35, $37, $3a, $3c, $3e, $41
        .byte $43, $46, $49, $4b, $4e, $51, $54, $57, $5a, $5d, $60, $63, $66, $69, $6d, $70
        .byte $73, $77, $7a, $7e, $81, $85, $88, $8c, $8f, $93, $96, $9a, $9d, $a1, $a5, $a8
x_hi:
        .byte $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00
        .byte $00, $00, $00, $00, $00, $00, $00, $00, $00, $01, $01, $01, $01, $01, $01, $01
        .byte $01, $01, $01, $01, $01, $01, $01, $01, $01, $01, $01, $01, $01, $01, $01, $01
        .byte $01, $01, $01, $01, $01, $01, $01, $01, $01, $01, $01, $01, $01, $01, $01, $01
        .byte $01, $01, $01, $01, $01, $01, $01, $01, $01, $01, $01, $01, $01, $01, $01, $01
        .byte $01, $01, $01, $01, $01, $01, $01, $01, $01, $01, $01, $01, $01, $01, $01, $01
        .byte $01, $01, $01, $01, $01, $01, $01, $01, $00, $00, $00, $00, $00, $00, $00, $00
        .byte $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00
        .byte $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00
        .byte $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00
        .byte $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00
        .byte $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00
        .byte $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00
        .byte $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00
        .byte $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00
        .byte $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00
wobble:
        .byte $0c, $0c, $0d, $0d, $0d, $0d, $0e, $0e, $0e, $0f, $0f, $0f, $0f, $10, $10, $10
        .byte $11, $11, $11, $11, $12, $12, $12, $12, $13, $13, $13, $13, $14, $14, $14, $14
        .byte $14, $15, $15, $15, $15, $15, $16, $16, $16, $16, $16, $16, $17, $17, $17, $17
        .byte $17, $17, $17, $17, $17, $18, $18, $18, $18, $18, $18, $18, $18, $18, $18, $18
        .byte $18, $18, $18, $18, $18, $18, $18, $18, $18, $18, $18, $18, $17, $17, $17, $17
        .byte $17, $17, $17, $17, $17, $16, $16, $16, $16, $16, $16, $15, $15, $15, $15, $15
        .byte $14, $14, $14, $14, $14, $13, $13, $13, $13, $12, $12, $12, $12, $11, $11, $11
        .byte $11, $10, $10, $10, $0f, $0f, $0f, $0f, $0e, $0e, $0e, $0d, $0d, $0d, $0d, $0c
        .byte $0c, $0c, $0b, $0b, $0b, $0b, $0a, $0a, $0a, $09, $09, $09, $09, $08, $08, $08
        .byte $07, $07, $07, $07, $06, $06, $06, $06, $05, $05, $05, $05, $04, $04, $04, $04
        .byte $04, $03, $03, $03, $03, $03, $02, $02, $02, $02, $02, $02, $01, $01, $01, $01
        .byte $01, $01, $01, $01, $01, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00
        .byte $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $01, $01, $01, $01
        .byte $01, $01, $01, $01, $01, $02, $02, $02, $02, $02, $02, $03, $03, $03, $03, $03
        .byte $04, $04, $04, $04, $04, $05, $05, $05, $05, $06, $06, $06, $06, $07, $07, $07
        .byte $07, $08, $08, $08, $09, $09, $09, $09, $0a, $0a, $0a, $0b, $0b, $0b, $0b, $0c

#import "assets.asm"
#import "multiplexer.asm"
