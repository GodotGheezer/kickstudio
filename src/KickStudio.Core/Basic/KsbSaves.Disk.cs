using System.Globalization;
using KickStudio.Core.Images;

namespace KickStudio.Core.Basic;

/// <summary>
/// The same on a disk, where the variables are in a file. A save first goes to a second file, which takes the place of the
/// first one when the drive says that all of it is there. So the save before is safe when the disk is full or the power goes off.
/// </summary>
internal sealed partial class KsbSaves
{
    private const int LongestDiskName = 16;

    private static readonly string FileEnding = ".SAV";

    private static readonly string NewFileEnding = ".NEW";

    private string DiskFile(string ending)
    {
        var name = new string([.. program.Select(c => ",:=*?@$\"_".Contains(c, StringComparison.Ordinal) ? '-' : c)]).Trim();
        name = name.Length == 0 ? "GAME" : name;
        return name[..Math.Min(name.Length, LongestDiskName - ending.Length)] + ending;
    }

    /// <summary>What has to be done at the start, before the variables are cleared.</summary>
    public const string DiskStart = """
                lda $ba                 // saved games go to the drive the program came from
                cmp #8
                bcs !+
                lda #8
        !:      sta rt_game_drive
        """;

    /// <summary>The routines for a disk.</summary>
    /// <param name="saves">True when the program has SAVE GAME, and not only LOAD GAME.</param>
    /// <param name="hasOutput">True when the program prints to files, and has to know that it is back at the screen.</param>
    /// <param name="hidesSprites">True when there can be sprites. They would take so much time that the drive and the KERNAL lose each other.</param>
    public string DiskRoutines(bool saves, bool hasOutput, bool hidesSprites)
    {
        static string Text(string label, string text) =>
            $"{label}: .byte {string.Join(", ", D64Image.ToPetscii(text).Select(b => string.Create(CultureInfo.InvariantCulture, $"${b:x2}")))}, 0";

        var (file, newFile) = (DiskFile(FileEnding), DiskFile(NewFileEnding));
        var code = $$"""
            // Saved games are in a file. It begins with a number for this program and its variables.
            .const SAVE_ID = {{Id}}
            .const SAVE_FILE = 126
            .const SAVE_COMMANDS = 127
            rt_game_load:
                    jsr rt_game_begin
                    lda #<rt_game_file
                    ldy #>rt_game_file
                    jsr rt_game_read
                    bcc !+
                    bne !done+
                    lda #<rt_game_new_file  // the power went off between two steps of a save
                    ldy #>rt_game_new_file
                    jsr rt_game_read
                    bcc !+
                    bne !done+
                    lda #64
                    bne !done+
            !:      lda #0
            !done:
            // Closes the files. A is for ST.
            rt_game_finish:
                    pha
                    jsr rt_game_close
                    lda #$ef
                    jsr rt_drive_close
                    lda #130
                    jsr rt_drive_calm
                    lda #SAVE_COMMANDS
                    jsr KERNAL_CLOSE
            {{(hasOutput ? "        lda #0\n        sta rt_channel" : "")}}
            {{(hidesSprites ? "        lda #0\n        sta rt_sprites_hidden" : "")}}
                    pla
                    sta $90
                    rts

            // Loads the variables from the file with the name at A and Y. Carry clear: all is well. Carry set: there is no such
            // file or it is another program's when A is 0, or else something is wrong with the disk.
            rt_game_read:
                    jsr rt_game_open
                    bcs !bad+
                    cmp #$20
                    bcc !+
                    cmp #$62                // no file
                    beq !none+
                    cmp #$60                // one that was never finished
                    bne !bad+
            !none:  jsr rt_game_close
                    lda #0
                    sec
                    rts
            !:      lda #130
                    jsr rt_drive_calm
                    ldx #SAVE_FILE
                    jsr KERNAL_CHKIN
                    bcs !bad+
                    jsr rt_drive_get
                    pha
                    jsr rt_drive_get
                    tax
                    pla
                    cmp #<SAVE_ID
                    bne !none-
                    cpx #>SAVE_ID
                    bne !none-
                    jsr rt_game_first
            !loop:  jsr rt_drive_get
                    ldy #0
                    sta (rt_a), y
                    jsr KERNAL_READST
                    and #$bf
                    bne !bad+
                    jsr rt_game_next_byte
                    bcc !loop-
                    jsr rt_game_status
                    bcs !bad+
                    cmp #$20
                    bcs !bad+
                    rts
            !bad:   lda #128
                    sec
                    rts

            rt_game_begin:
            {{(hidesSprites ? "        lda #1\n        sta rt_sprites_hidden\n        lda rt_frame            // until the last one is gone\n!:      cmp rt_frame\n        beq !-" : "")}}
                    lda #0
                    jsr KERNAL_SETNAM
                    lda #SAVE_COMMANDS
                    ldx rt_game_drive
                    ldy #15
                    jsr KERNAL_SETLFS
                    jmp KERNAL_OPEN
            // Opens the file with the name at A and Y. Carry set: there is no drive. Otherwise A is the drive's answer.
            rt_game_open:
                    jsr rt_game_name
                    pha
                    lda #0                  // the KERNAL gets no name, so it doesn't call the drive
                    jsr KERNAL_SETNAM
                    lda #SAVE_FILE
                    ldx rt_game_drive
                    ldy #14
                    jsr KERNAL_SETLFS
                    jsr KERNAL_OPEN
                    pla
                    bcs rt_game_no_drive
                    ldx rt_ptr
                    ldy rt_ptr + 1
                    jsr KERNAL_SETNAM
                    jsr rt_drive_ready
                    lda #0
                    sta $90
                    lda #$fe
                    jsr rt_drive_open
                    bcs rt_game_no_drive
            // The number that the drive says, as two digits: $62 is 62.
            rt_game_status:
                    lda #130
                    jsr rt_drive_calm
                    jsr KERNAL_CLRCHN
                    jsr rt_drive_ready      // it does what it was told
                    lda #130
                    jsr rt_drive_calm
                    ldx #SAVE_COMMANDS
                    jsr KERNAL_CHKIN
                    bcs rt_game_no_drive
                    jsr rt_drive_get
                    asl
                    asl
                    asl
                    asl
                    sta rt_t
                    jsr rt_drive_get
                    and #$0f
                    ora rt_t
                    pha
            !:      jsr KERNAL_READST       // the rest of the message
                    bne !+
                    jsr rt_drive_get
                    jmp !-
            !:      asl                     // carry set: the drive is gone
                    php
                    lda #130
                    jsr rt_drive_calm
                    jsr KERNAL_CLRCHN
                    plp
                    pla
            rt_game_no_drive:
                    rts
            rt_game_close:
                    jsr rt_drive_ready
                    lda #130
                    jsr rt_drive_calm
                    jsr KERNAL_CLRCHN
                    lda rt_game_drive       // the KERNAL would wait until the drive has written the end of the file, so
                    sta $ba                 // this closes it there first
                    lda #$ee
                    jsr rt_drive_close
                    lda #130
                    jsr rt_drive_calm
                    lda #SAVE_FILE
                    jmp KERNAL_CLOSE
            // The name at A and Y goes to rt_ptr, and its length to A.
            rt_game_name:
                    sta rt_ptr
                    sty rt_ptr + 1
                    ldy #$ff
            !:      iny
                    lda (rt_ptr), y
                    bne !-
                    tya
                    rts
            {{Walk}}
            {{Tables}}
            {{Text("rt_game_file", file)}}
            {{Text("rt_game_new_file", newFile)}}
            rt_game_drive: .byte 8
            """;
        if (saves)
        {
            code += $$"""

                rt_game_save:
                        jsr rt_game_begin
                        // When only the new file is there, it is the last save, and takes the place of the old one first.
                        lda #<rt_game_rename
                        ldy #>rt_game_rename
                        jsr rt_game_command
                        bcs !bad+
                        lda #<rt_game_delete_new
                        ldy #>rt_game_delete_new
                        jsr rt_game_command
                        bcs !bad+
                        lda #<rt_game_write_new
                        ldy #>rt_game_write_new
                        jsr rt_game_open
                        bcs !bad+
                        cmp #$20
                        bcs !bad+
                        lda #130
                        jsr rt_drive_calm
                        ldx #SAVE_FILE
                        jsr KERNAL_CHKOUT
                        bcs !bad+
                        lda #<SAVE_ID
                        jsr rt_drive_put
                        lda #>SAVE_ID
                        jsr rt_drive_put
                        jsr rt_game_first
                !loop:  ldy #0
                        lda (rt_a), y
                        jsr rt_drive_put
                        jsr KERNAL_READST
                        bne !full+
                        jsr rt_game_next_byte
                        bcc !loop-
                        lda #0                  // one more, to tell the drive that it is the last
                        jsr rt_drive_put_last
                        jsr rt_game_close
                        jsr rt_game_status
                        bcs !bad+
                        cmp #$20
                        bcs !full+
                        lda #<rt_game_delete
                        ldy #>rt_game_delete
                        jsr rt_game_command
                        bcs !bad+
                        lda #<rt_game_rename
                        ldy #>rt_game_rename
                        jsr rt_game_command
                        bcs !bad+
                        cmp #$20
                        bcs !bad+
                        lda #0
                        beq !+
                !full:  jsr rt_game_close
                        lda #<rt_game_delete_new
                        ldy #>rt_game_delete_new
                        jsr rt_game_command
                !bad:   lda #128
                !:      jmp rt_game_finish

                // Sends the command at A and Y to the drive. Carry set: there is no drive. Otherwise A is its answer.
                rt_game_command:
                        sta rt_ptr
                        sty rt_ptr + 1
                        lda #130
                        jsr rt_drive_calm
                        jsr KERNAL_CLRCHN
                        lda #130
                        jsr rt_drive_calm
                        ldx #SAVE_COMMANDS
                        jsr KERNAL_CHKOUT
                        bcs !gone+
                        ldy #0
                !loop:  lda #36
                        jsr rt_drive_calm
                        lda (rt_ptr), y
                        beq !+
                        jsr KERNAL_CHROUT
                        iny
                        bne !loop-
                !:      jmp rt_game_status
                !gone:  rts
                {{Text("rt_game_delete", "S0:" + file)}}
                {{Text("rt_game_delete_new", "S0:" + newFile)}}
                {{Text("rt_game_rename", $"R0:{file}={newFile}")}}
                {{Text("rt_game_write_new", $"0:{newFile},S,W")}}
                """;
        }

        return string.Join('\n', code.ReplaceLineEndings("\n").Split('\n').Where(l => l.Length > 0));
    }
}
