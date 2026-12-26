namespace KickStudio.Core.Basic;

/// <summary>
/// The disk drive without the long waits of the KERNAL, which turns interrupts off until the drive has something to say. That
/// takes up to two seconds while the drive looks for a file or writes one, and the music would hold its note for all of it.
/// These routines wait with interrupts on. They only leave the KERNAL what the drive answers at once.
/// </summary>
internal static class KsbDrive
{
    public const string Load = "rt_drive_load";

    public const string Ready = "rt_drive_ready";

    public const string Get = "rt_drive_get";

    public const string Put = "rt_drive_put";

    // $dd00: bits 3, 4 and 5 pull the lines ATN, CLK and DATA down. Bits 6 and 7 are 1 when CLK and DATA are up.
    public static readonly (string Name, string[] Needs, string Code)[] Routines =
    [
        ("rt_drive_ready", ["rt_drive_send"], """
            // Waits until the drive has done what it was told last, while interrupts go on. For that it sends UNLISTEN, which
            // the drive only takes when it has time, and which changes nothing.
            rt_drive_ready:
                    lda #$08                // ATN: this is for all devices
                    sta rt_drive_atn
                    sei
                    lda #$10
                    jsr rt_drive_lines
                    cli
                    ldy #20                 // they have a millisecond to answer
            !:      jsr rt_drive_pause
                    dey
                    bne !-
                    bit $dd00
                    bmi !+                  // there is none
                    lda #$3f
                    jsr rt_drive_send
            !:      sei
                    lda #0
                    sta rt_drive_atn
                    lda #$10
                    jsr rt_drive_lines
                    jsr rt_drive_pause
                    lda #0
                    jsr rt_drive_lines
                    cli
                    rts
            """),
        ("rt_drive_send", [], """
            // Sends the byte in A, as the KERNAL does. Carry set: nobody took it. CLK is down before and after. When it goes up
            // and the drive is ready, the byte has to follow within 200 microseconds, or the drive takes it for the last one. So
            // it goes up for a moment only, again and again, and interrupts come in between.
            rt_drive_send:
                    sta rt_drive_out
            !wait:  sei
                    lda #0
                    jsr rt_drive_lines
                    ldx #12
            !:      bit $dd00
                    bmi rt_drive_bits
                    dex
                    bne !-
                    lda #$10
                    jsr rt_drive_lines
                    jsr rt_drive_pause      // the drive may just have seen it
                    jsr rt_drive_pause
                    bit $dd00
                    bmi rt_drive_bits
                    cli
                    nop
                    jmp !wait-
            // Sends the byte in A as the last one: the drive answers when nothing comes for a while.
            rt_drive_send_last:
                    sta rt_drive_out
                    sei
                    lda #0
                    jsr rt_drive_lines
                    cli
            !:      bit $dd00
                    bpl !-
                    ldy #10
            !:      jsr rt_drive_pause
                    dey
                    bne !-
            !:      bit $dd00
                    bpl !-
                    sei
            rt_drive_bits:
                    ldy #8
            !loop:  lda #$10
                    lsr rt_drive_out
                    bcs !+
                    ora #$20
            !:      sta rt_drive_bit
                    jsr rt_drive_lines
                    jsr rt_drive_pause
                    lda rt_drive_bit
                    and #$20
                    jsr rt_drive_lines      // CLK up: the bit is there
                    jsr rt_drive_pause
                    dey
                    bne !loop-
                    lda #$10
                    jsr rt_drive_lines
                    cli
                    ldx #0
            !:      bit $dd00
                    bpl !+
                    dex
                    bne !-
                    sec
                    rts
            !:      clc
                    rts
            // Pulls down the lines in A, and lets go of the others. Call it with interrupts off.
            rt_drive_lines:
                    ora rt_drive_atn
                    sta rt_drive_set
                    lda $dd00
                    and #$07
                    ora rt_drive_set
                    sta $dd00
                    rts
            // About 70 microseconds.
            rt_drive_pause:
                    ldx #11
            !:      dex
                    bne !-
                    rts
            rt_drive_atn: .byte 0
            rt_drive_set: .byte 0
            rt_drive_out: .byte 0
            rt_drive_bit: .byte 0
            """),
        ("rt_drive_put", ["rt_drive_send"], """
            // CHROUT for a file on the drive. Between two bytes, the drive holds DATA down. If nothing does, the file is on
            // something else that the KERNAL knows, such as a drive that an emulator makes up.
            rt_drive_put:
                    bit $dd00
                    bpl !+
                    jmp KERNAL_CHROUT
            !:      jsr rt_drive_send
                    jmp rt_drive_took
            // The same for the last byte.
            rt_drive_put_last:
                    bit $dd00
                    bpl !+
                    jmp KERNAL_CHROUT
            !:      jsr rt_drive_send_last
            rt_drive_took:
                    bcc !+
                    lda $90
                    ora #3                  // what the KERNAL sets then
                    sta $90
            !:      rts
            """),
        ("rt_drive_get", ["rt_drive_byte"], """
            // CHRIN for a file on the drive.
            rt_drive_get:
                    lda $90                 // nothing comes after the end
                    bne !+
                    jsr rt_drive_wait
            !:      jmp KERNAL_CHRIN
            """),
        ("rt_drive_byte", [], """
            // Reads a byte from the drive that talks. It lets CLK go up when it has one, and then waits for the C64.
            rt_drive_byte:
                    jsr rt_drive_wait
                    jmp KERNAL_ACPTR
            rt_drive_wait:
                    bit $dd00
                    bvc rt_drive_wait
                    rts
            """),
        ("rt_drive_load", ["rt_drive_ready", "rt_drive_byte"], """
            // KERNAL_LOAD, to the address in the file.
            rt_drive_load:
                    lda $b7                 // no name
                    beq !kernal+
                    lda $ba                 // not on the serial bus
                    cmp #4
                    bcc !kernal+
                    lda $0330               // a cartridge has a loader of its own
                    cmp #$a5
                    bne !kernal+
                    lda $0331
                    cmp #$f4
                    beq !+
            !kernal:
                    lda #0
                    jmp KERNAL_LOAD
            !:      lda #0
                    sta $90
                    jsr rt_drive_ready
                    lda $ba
                    jsr KERNAL_LISTEN
                    lda #$f0                // OPEN
                    jsr KERNAL_SECOND
                    lda $90
                    bmi !gone+
                    ldy #0
            !:      lda ($bb), y
                    jsr KERNAL_CIOUT
                    iny
                    cpy $b7
                    bne !-
                    jsr KERNAL_UNLSN
                    jsr rt_drive_ready      // it looks for the file
                    lda $ba
                    jsr KERNAL_TALK
                    lda #$60
                    jsr KERNAL_TKSA
                    jsr rt_drive_byte
                    sta $ae
                    lda $90
                    and #2
                    bne !none+
                    jsr rt_drive_byte
                    sta $af
                    ldy #0
            !loop:  jsr rt_drive_byte
                    tax
                    lda $90
                    and #$bf
                    bne !done+              // the drive stopped in the middle
                    txa
                    sta ($ae), y
                    inc $ae
                    bne !+
                    inc $af
            !:      bit $90
                    bvc !loop-
            !done:  jsr !close+
                    ldx $ae
                    ldy $af
                    clc
                    rts
            !none:  jsr !close+
                    lda #4                  // ?FILE NOT FOUND
                    sec
                    rts
            !gone:  jsr KERNAL_UNLSN
                    lda #5                  // ?DEVICE NOT PRESENT
                    sec
                    rts
            !close: jsr KERNAL_UNTLK
                    lda $ba
                    jsr KERNAL_LISTEN
                    lda #$e0                // CLOSE
                    jsr KERNAL_SECOND
                    jmp KERNAL_UNLSN
            """),
    ];
}
