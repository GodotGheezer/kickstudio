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

    public const string Open = "rt_drive_open";

    public const string Close = "rt_drive_close";

    public const string Put = "rt_drive_put";

    /// <summary>
    /// The routine that the others call before they turn interrupts off, or let the KERNAL do it. The drive waits for the C64
    /// as long as it takes, so nothing has to start right before a line where the picture changes.
    /// </summary>
    /// <param name="hasLines">True when raster interrupts change the picture. rt_line has the next one while rt_between is 1.</param>
    public static string Calm(bool hasLines) => !hasLines ? """

        // Nothing in the picture has to be on time.
        rt_drive_calm:
                rts
        """ : """

        // Waits until the next raster interrupt is at least A lines away. It gives up after two frames, when it never is.
        // X and Y stay.
        rt_drive_calm:
                sta rt_calm_lines
                lda rt_frame
                clc
                adc #3
                sta rt_calm_end
        !loop:  lda rt_frame
                cmp rt_calm_end
                beq !done+
                lda VIC_CONTROL1
                asl
                lda #0                  // near the end of the frame, count from the start of the next one
                bcs !+
                lda VIC_RASTER
        !:      sta rt_calm_at
                lda rt_between
                beq !+
                lda rt_line
                bne !next+
        !:      lda #$fc
        !next:  cmp rt_calm_at
                bcc !+                  // it is in the next frame
                sbc rt_calm_at
        !:      cmp rt_calm_lines
                bcc !loop-
        !done:  rts
        rt_calm_lines: .byte 0
        rt_calm_end: .byte 0
        rt_calm_at: .byte 0
        """;

    // Reading a byte takes the KERNAL up to 30 raster lines with interrupts off, sending one up to 32, and a command such as
    // LISTEN with its channel up to 100. The numbers in the calls of rt_drive_calm are a bit higher.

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
                    cli
                    jsr rt_drive_pause
                    sei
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
            !wait:  lda #36
                    jsr rt_drive_calm
                    sei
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
                    lda #36
                    jsr rt_drive_calm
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
                    lda #45                 // the last byte takes longer, and these files are short
                    jsr rt_drive_calm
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
                    lda #34
                    jmp rt_drive_calm
            """),
        ("rt_drive_load", ["rt_drive_ready", "rt_drive_byte", "rt_drive_open", "rt_drive_close"], """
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
                    lda #$f0
                    jsr rt_drive_open
                    bcs !gone+
                    lda #130
                    jsr rt_drive_calm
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
            !gone:  lda #5                  // ?DEVICE NOT PRESENT
                    sec
                    rts
            !close: lda #130
                    jsr rt_drive_calm
                    jsr KERNAL_UNTLK
                    lda #$e0
                    jmp rt_drive_close
            """),
        ("rt_drive_close", ["rt_drive_ready"], """
            // Closes the channel in the low half of A. The high half is $e.
            rt_drive_close:
                    pha
                    lda #130
                    jsr rt_drive_calm
                    lda $ba
                    jsr KERNAL_LISTEN
                    pla
                    jsr KERNAL_SECOND
                    jmp rt_drive_ready      // tells it that this was all, and waits until it is done
            """),
        ("rt_drive_open", ["rt_drive_ready"], """
            // Opens the file with the name from KERNAL_SETNAM on the channel in the low half of A. The high half is $f. Carry
            // set: there is no such device.
            rt_drive_open:
                    pha
                    lda #130
                    jsr rt_drive_calm
                    lda $ba
                    jsr KERNAL_LISTEN
                    pla
                    jsr KERNAL_SECOND
                    lda $90
                    bmi !gone+
                    ldy #0
            !:      lda #36
                    jsr rt_drive_calm
                    lda ($bb), y
                    jsr KERNAL_CIOUT
                    iny
                    cpy $b7
                    bne !-
                    lda #130
                    jsr rt_drive_calm
                    jsr KERNAL_UNLSN
                    jsr rt_drive_ready      // it looks for the file
                    clc
                    rts
            !gone:  jsr KERNAL_UNLSN
                    sec
                    rts
            """),
    ];
}
