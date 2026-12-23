namespace KickStudio.Core.Sound;

/// <summary>The KickStudio sound player in Kick Assembler syntax. <see cref="SoundPlayer"/> is its C# twin.</summary>
internal static class PlayerSource
{
    /// <summary>Per-slot variables, 6 bytes each (slots 0-2 music, 3-5 sound effects). The order is the clear order.</summary>
    public static readonly string[] SlotVariables =
    [
        "active", "ins", "note", "trans", "gate", "wave", "cmd", "param", "slidelo", "slidehi", "viblo", "vibhi", "vibdelay",
        "vibcount", "vibdir", "pwlo", "pwhi", "pwspd", "trig", "rowwait", "ordpos", "filt", "gatet", "lent", "prio",
        "freqlo", "freqhi", "ctrl", "ad", "sr", "patlo", "pathi", "ordlo", "ordhi",
    ];

    public const string Code = """
        // ---- sound_init: silence the SID and reset the player (call once, with interrupts in any state).
        sound_init:
                php
                sei
                lda #0
                ldx #kp_vars_end - kp_vars - 1
        kp_init_clear:
                sta kp_vars,x
                dex
                cpx #$ff
                bne kp_init_clear
                lda #15
                sta kp_volume
        DETECT
                plp
                rts

        // ---- music_stop: stop the music's notes, with the shortest release so long ones don't ring on. Sound effects carry on.
        music_stop:
                lda #0
                sta kp_playing
                ldx #2
        kp_stop_loop:
                sta kp_gate,x
                lda kp_ctrl,x
                and #$fe
                sta kp_ctrl,x
                lda #0
                sta kp_sr,x
                dex
                bpl kp_stop_loop
                rts

        // ---- sfx_play: A = sound effect number. The next sound_play gates its voice off, and the one after starts the effect.
        sfx_play:
                tay
                ldx kp_sfx_voice,y
                iny
                tya
                sta kp_pend,x
                rts

        // ---- sfx_hold: A = sound effect number. Keeps the effect sounding until sfx_release, and brings it back after
        // another effect has used its voice. Calling it again while the effect is held changes nothing.
        sfx_hold:
                tay
                ldx kp_sfx_voice,y
                iny
                tya
                cmp kp_hold,x
                bne kp_sethold
                rts

        // ---- sfx_release: A = sound effect number. Lets a held effect go: it plays its release and ends.
        sfx_release:
                tay
                ldx kp_sfx_voice,y
                iny
                tya
                cmp kp_hold,x
                bne kp_sethold_done
                lda #0
        kp_sethold:
                // Sets voice X's held effect. The old one is dropped if it was still waiting to start.
                php
                sei
                tay
                lda kp_hold,x
                cmp kp_pend,x
                bne kp_sethold_store
                lda #0
                sta kp_pend,x
                sta kp_gateoff,x
        kp_sethold_store:
                tya
                sta kp_hold,x
                plp
        kp_sethold_done:
                rts

        MUSICSTART

        // ---- sound_play: call once per frame, from the raster interrupt.
        sound_play:
        TEMPO
                lda kp_cutspd
                beq kp_nosweep
                bmi kp_sweepdown
                clc
                adc kp_cutoff
                bcc kp_sweepset
                lda #$ff
                bne kp_sweepset
        kp_sweepdown:
                clc
                adc kp_cutoff
                bcs kp_sweepset
                lda #0
        kp_sweepset:
                sta kp_cutoff
        kp_nosweep:
                lda kp_playing
                beq kp_sfxstart
                inc kp_tick
                lda kp_tick
                cmp kp_speed
                bcc kp_notrow
                lda #0
                sta kp_tick
                ldx #2
        kp_rowloop:
                lda kp_active,x
                beq kp_rownext
                jsr kp_row
        kp_rownext:
                dex
                bpl kp_rowloop
                jmp kp_sfxstart
        kp_notrow:
                clc
                adc #1
                cmp kp_speed
                bne kp_sfxstart
                ldx #2
        kp_hrloop:
                lda kp_active,x
                beq kp_hrnext
                lda kp_rowwait,x
                bne kp_hrnext
                jsr kp_hrcheck
        kp_hrnext:
                dex
                bpl kp_hrloop

        kp_sfxstart:
                ldx #5
        kp_sfxloop:
                lda kp_hold-3,x
                cmp kp_held-3,x
                beq kp_sfxpend
                jsr kp_holdstep
        kp_sfxpend:
                ldy kp_pend-3,x
                beq kp_sfxnext
                dey
                lda kp_active,x
                beq kp_sfxok
                lda kp_sfx_prio,y
                cmp kp_prio,x
                bcc kp_sfxdrop
        kp_sfxok:
                // A taken voice gets one frame of gate off (and a zero envelope) before the effect starts.
                lda kp_gateoff-3,x
                bne kp_sfxgo
                inc kp_gateoff-3,x
                bne kp_sfxnext
        kp_sfxdrop:
                lda #0
                sta kp_pend-3,x
                sta kp_gateoff-3,x
                beq kp_sfxnext
        kp_sfxgo:
                lda #0
                sta kp_pend-3,x
                sta kp_gateoff-3,x
                lda kp_sfx_ins,y
                sta kp_ins,x
                lda kp_sfx_note,y
                sta kp_note,x
                lda kp_sfx_cmd,y
                sta kp_cmd,x
                lda kp_sfx_param,y
                sta kp_param,x
                lda kp_sfx_gate,y
                sta kp_gatet,x
                lda kp_sfx_len,y
                sta kp_lent,x
                lda kp_sfx_prio,y
                sta kp_prio,x
                lda #1
                sta kp_active,x
                iny
                tya
                sta kp_cur-3,x
                cmp kp_hold-3,x
                beq kp_sfxheld
                lda #0
        kp_sfxheld:
                sta kp_held-3,x
                jsr kp_trigger
        kp_sfxnext:
                dex
                cpx #3
                bcc kp_sfxdone
                jmp kp_sfxloop
        kp_sfxdone:

                ldx #5
        kp_slotloop:
                cpx #3
                bcc kp_slotmusic
                lda kp_active,x
                jmp kp_slotcheck
        kp_slotmusic:
                lda kp_playing
        kp_slotcheck:
                beq kp_slotnext
                jsr kp_slot
        kp_slotnext:
                dex
                bpl kp_slotloop

                ldx #5
        kp_timerloop:
                lda kp_active,x
                beq kp_timernext
                lda kp_held-3,x
                bne kp_timernext
                lda kp_gatet,x
                beq kp_timerlen
                dec kp_gatet,x
                bne kp_timerlen
                lda #0
                sta kp_gate,x
        kp_timerlen:
                dec kp_lent,x
                bne kp_timernext
                lda #0
                sta kp_active,x
        kp_timernext:
                dex
                cpx #3
                bcs kp_timerloop

                lda #0
                sta kp_route
                lda #2
                sta kp_v
        kp_writeloop:
                ldx kp_v
                ldy kp_voff,x
                lda kp_gateoff,x
                ora kp_wait,x
                sta kp_tmp
                lda kp_active+3,x
                beq kp_writemusic
                sta kp_wait,x        // the music stays silent here until its next note
                lda kp_gateoff,x
                sta kp_tmp
                inx
                inx
                inx
        kp_writemusic:
                lda kp_freqlo,x
                sta $d400,y
                lda kp_freqhi,x
                sta $d401,y
                lda kp_pwlo,x
                sta $d402,y
                lda kp_pwhi,x
                sta $d403,y
                lda kp_tmp
                beq kp_writeenv
                lda #0
                sta $d405,y
                sta $d406,y
                lda kp_ctrl,x
                and #$fe
                jmp kp_writectrl
        kp_writeenv:
                lda kp_ad,x
                sta $d405,y
                lda kp_sr,x
                sta $d406,y
                lda kp_ctrl,x
        kp_writectrl:
                sta $d404,y
                lda kp_filt,x
                beq kp_writenext
                ldx kp_v
                lda kp_vbit,x
                ora kp_route
                sta kp_route
        kp_writenext:
                dec kp_v
                bpl kp_writeloop
                lda #0
                sta $d415
                lda kp_cutoff
                sta $d416
                lda kp_route
                ora kp_fres
                sta $d417
                lda kp_fmode
                ora kp_volume
                sta $d418
                rts

        // Effect slot X: the effect to hold (kp_hold) isn't the one being held (kp_held). Lets the old one go, then starts
        // the new one if its voice is free or has a lower priority effect; otherwise it tries again next frame.
        kp_holdstep:
                ldy kp_held-3,x
                beq kp_holdnew
                lda #0
                sta kp_held-3,x
                sta kp_gate,x
                sta kp_gatet,x
                lda kp_sfx_len-1,y
                sec
                sbc kp_sfx_gate-1,y
                beq kp_holdmin
                bcs kp_holdlen
        kp_holdmin:
                lda #1
        kp_holdlen:
                sta kp_lent,x
                ldy kp_pend-3,x
                bne kp_holddone
                lda kp_hold-3,x
                sta kp_pend-3,x
                rts
        kp_holdnew:
                ldy kp_pend-3,x
                bne kp_holddone
                tay
                lda kp_active,x
                beq kp_holdqueue
                tya
                cmp kp_cur-3,x
                beq kp_holdresume
                lda kp_prio,x
                cmp kp_sfx_prio-1,y
                bcs kp_holddone
        kp_holdqueue:
                tya
                sta kp_pend-3,x
                rts
        kp_holdresume:
                // Still fading out: open the gate again, so the attack carries on from the level it has reached.
                sta kp_held-3,x
                lda #1
                sta kp_gate,x
        kp_holddone:
                rts

        // Reads the order list of slot X until it reaches a pattern.
        kp_nextpat:
                lda kp_ordlo,x
                sta kp_ptr
                lda kp_ordhi,x
                sta kp_ptr+1
                ldy kp_ordpos,x
                lda (kp_ptr),y
                cmp #$fe
                bcc kp_np_entry
                bne kp_np_loop
                lda #0
                sta kp_active,x
                sta kp_gate,x
                rts
        kp_np_loop:
                iny
                lda (kp_ptr),y
                sta kp_ordpos,x
                jmp kp_nextpat
        kp_np_entry:
                inc kp_ordpos,x
                cmp #$80
                bcc kp_np_pattern
                sbc #$a0
                sta kp_trans,x
                jmp kp_nextpat
        kp_np_pattern:
                tay
        PATTERNPTR
                rts

        // Reads one row for music slot X.
        kp_row:
                lda kp_rowwait,x
                beq kp_rowread
                dec kp_rowwait,x
                rts
        kp_rowread:
                lda kp_patlo,x
                sta kp_ptr
                lda kp_pathi,x
                sta kp_ptr+1
                ldy #0
                sty kp_rowcmd
        kp_rowbyte:
                lda (kp_ptr),y
                iny
                cmp #$60
                bcc kp_rownote
                bne kp_rownotempty
                jmp kp_rowend
        kp_rownotempty:
                cmp #$61
                beq kp_rowoff
                cmp #$c0
                bcc kp_rowrun
                cmp #$f0
                bcs kp_rowcmdbyte
                sbc #$bf
                sta kp_ins,x
                jmp kp_rowbyte
        kp_rowcmdbyte:
                and #$0f
                sta kp_cmd,x
                lda (kp_ptr),y
                iny
                sta kp_param,x
                lda #1
                sta kp_rowcmd
                jmp kp_rowbyte
        kp_rowrun:
                and #$3f
                sta kp_rowwait,x
                jmp kp_rowend
        kp_rowoff:
                lda #0
                sta kp_gate,x
                jmp kp_rowend
        kp_rownote:
                clc
                adc kp_trans,x
                cmp #96
                bcc kp_rownoteok
                lda #95
        kp_rownoteok:
                sta kp_tmp
                lda kp_rowcmd
                bne kp_rowkeepcmd
                sta kp_cmd,x
        kp_rowkeepcmd:
                lda kp_cmd,x
                cmp #3
                beq kp_rowporta
                lda kp_tmp
                sta kp_note,x
                sty kp_ysave
                jsr kp_trigger
                ldy kp_ysave
                jmp kp_rowend
        kp_rowporta:
                sty kp_ysave
                lda kp_note,x
                clc
                adc kp_ftoff
                tay
                lda kp_freq_lo,y
                clc
                adc kp_slidelo,x
                sta kp_slidelo,x
                lda kp_freq_hi,y
                adc kp_slidehi,x
                sta kp_slidehi,x
                lda kp_tmp
                sta kp_note,x
                clc
                adc kp_ftoff
                tay
                lda kp_slidelo,x
                sec
                sbc kp_freq_lo,y
                sta kp_slidelo,x
                lda kp_slidehi,x
                sbc kp_freq_hi,y
                sta kp_slidehi,x
                ldy kp_ysave
        kp_rowend:
                lda kp_rowcmd
                beq kp_rowadvance
                lda kp_param,x
                pha
                lda kp_cmd,x
                cmp #$0a
                bne kp_rownota
                pla
                sta kp_ad,x
                jmp kp_rowimm
        kp_rownota:
                cmp #$0b
                bne kp_rownotb
                pla
                sta kp_sr,x
                jmp kp_rowimm
        kp_rownotb:
                cmp #$0c
                bne kp_rownotc
                pla
                and #$0f
                sta kp_volume
                jmp kp_rowimm
        kp_rownotc:
                cmp #$0e
                bne kp_rownote2
                pla
                bne kp_rowspeed
                lda #1
        kp_rowspeed:
                sta kp_speed
        kp_rowimm:
                lda #0
                sta kp_cmd,x
                jmp kp_rowadvance
        kp_rownote2:
                pla
        kp_rowadvance:
                tya
                clc
                adc kp_ptr
                sta kp_patlo,x
                lda kp_ptr+1
                adc #0
                sta kp_pathi,x
                lda (kp_ptr),y
                cmp #$ff
                bne kp_rowdone
                jmp kp_nextpat
        kp_rowdone:
                rts

        // Hard restart: if the next row of slot X starts a note, clear the gate and envelope a frame early.
        kp_hrcheck:
                lda kp_patlo,x
                sta kp_ptr
                lda kp_pathi,x
                sta kp_ptr+1
                ldy #0
        kp_hrbyte:
                lda (kp_ptr),y
                iny
                cmp #$60
                bcc kp_hrdo
                cmp #$c0
                bcc kp_hrdone
                cmp #$f0
                bcc kp_hrbyte
                cmp #$f3
                beq kp_hrdone
                iny
                jmp kp_hrbyte
        kp_hrdo:
                lda #0
                sta kp_gate,x
                sta kp_ad,x
                sta kp_sr,x
        kp_hrdone:
                rts

        // Starts slot X's instrument (kp_ins) on its note (kp_note).
        kp_trigger:
                lda #1
                sta kp_trig,x
                sta kp_gate,x
                lda #0
                sta kp_wait,x
                sta kp_slidelo,x
                sta kp_slidehi,x
                sta kp_viblo,x
                sta kp_vibhi,x
                sta kp_vibdir,x
                ldy kp_ins,x
                lda kp_i_ad,y
                sta kp_ad,x
                lda kp_i_sr,y
                sta kp_sr,x
                lda kp_i_wave,y
                sta kp_wave,x
                lda kp_i_pwlo,y
                sta kp_pwlo,x
                lda kp_i_pwhi,y
                sta kp_pwhi,x
                lda kp_i_pwspd,y
                sta kp_pwspd,x
                lda kp_i_vdelay,y
                sta kp_vibdelay,x
                lda kp_i_vspeed,y
                lsr
                bne kp_trigvib
                lda #1
        kp_trigvib:
                sta kp_vibcount,x
                lda kp_i_filter,y
                beq kp_trigfilt
                sta kp_fmode
                lda kp_i_res,y
                sta kp_fres
                lda kp_i_cutoff,y
                sta kp_cutoff
                lda kp_i_cutspd,y
                sta kp_cutspd
                lda #1
        kp_trigfilt:
                sta kp_filt,x
                rts

        // One frame of slot X: vibrato, slides, pulse sweep, then the wave program and the frequency.
        kp_slot:
                ldy kp_ins,x
                lda kp_trig,x
                beq kp_slotfx
                lda #0
                sta kp_trig,x
                jmp kp_wavestep
        kp_slotfx:
                lda kp_i_vdepth,y
                beq kp_novib
                lda kp_vibdelay,x
                beq kp_dovib
                dec kp_vibdelay,x
                jmp kp_novib
        kp_dovib:
                lda kp_vibdir,x
                bne kp_vibdown
                lda kp_viblo,x
                clc
                adc kp_i_vdepth,y
                sta kp_viblo,x
                bcc kp_vibcnt
                inc kp_vibhi,x
                jmp kp_vibcnt
        kp_vibdown:
                lda kp_viblo,x
                sec
                sbc kp_i_vdepth,y
                sta kp_viblo,x
                bcs kp_vibcnt
                dec kp_vibhi,x
        kp_vibcnt:
                dec kp_vibcount,x
                bne kp_novib
                lda kp_i_vspeed,y
                bne kp_vibset
                lda #1
        kp_vibset:
                sta kp_vibcount,x
                lda kp_vibdir,x
                eor #1
                sta kp_vibdir,x
        kp_novib:
                lda kp_cmd,x
                cmp #1
                bne kp_notup
                lda kp_slidelo,x
                clc
                adc kp_param,x
                sta kp_slidelo,x
                bcc kp_pulse
                inc kp_slidehi,x
                jmp kp_pulse
        kp_notup:
                cmp #2
                bne kp_notdown
                lda kp_slidelo,x
                sec
                sbc kp_param,x
                sta kp_slidelo,x
                bcs kp_pulse
                dec kp_slidehi,x
                jmp kp_pulse
        kp_notdown:
                cmp #3
                bne kp_pulse
                lda kp_slidehi,x
                bmi kp_tpneg
                ora kp_slidelo,x
                beq kp_pulse
                lda kp_slidelo,x
                sec
                sbc kp_param,x
                sta kp_slidelo,x
                lda kp_slidehi,x
                sbc #0
                sta kp_slidehi,x
                bpl kp_pulse
                jmp kp_tpzero
        kp_tpneg:
                lda kp_slidelo,x
                clc
                adc kp_param,x
                sta kp_slidelo,x
                lda kp_slidehi,x
                adc #0
                sta kp_slidehi,x
                bmi kp_pulse
        kp_tpzero:
                lda #0
                sta kp_slidelo,x
                sta kp_slidehi,x
        kp_pulse:
                lda kp_pwspd,x
                beq kp_wavestep
                bmi kp_pwdown
                clc
                adc kp_pwlo,x
                sta kp_pwlo,x
                bcc kp_pwupchk
                inc kp_pwhi,x
        kp_pwupchk:
                lda kp_pwlo,x
                cmp kp_i_pwmaxlo,y
                lda kp_pwhi,x
                sbc kp_i_pwmaxhi,y
                bcc kp_wavestep
                lda kp_i_pwmaxlo,y
                sta kp_pwlo,x
                lda kp_i_pwmaxhi,y
                sta kp_pwhi,x
                jmp kp_pwneg
        kp_pwdown:
                clc
                adc kp_pwlo,x
                sta kp_pwlo,x
                bcs kp_pwdnchk
                dec kp_pwhi,x
        kp_pwdnchk:
                lda kp_i_pwminlo,y
                cmp kp_pwlo,x
                lda kp_i_pwminhi,y
                sbc kp_pwhi,x
                bcc kp_wavestep
                lda kp_i_pwminlo,y
                sta kp_pwlo,x
                lda kp_i_pwminhi,y
                sta kp_pwhi,x
        kp_pwneg:
                lda kp_pwspd,x
                eor #$ff
                clc
                adc #1
                sta kp_pwspd,x
        kp_wavestep:
                ldy kp_wave,x
                lda kp_wt_wave,y
                and #$fe
                ora kp_gate,x
                sta kp_ctrl,x
                lda kp_wt_next,y
                sta kp_wave,x
                lda kp_wt_note,y
                bmi kp_absnote
                clc
                adc kp_note,x
                sec
                sbc #$40
                jmp kp_havenote
        kp_absnote:
                and #$7f
        kp_havenote:
                cmp #96
                bcc kp_noteok
                lda #95
        kp_noteok:
                clc
                adc kp_ftoff
                tay
                lda kp_freq_lo,y
                clc
                adc kp_slidelo,x
                sta kp_tmp
                lda kp_freq_hi,y
                adc kp_slidehi,x
                sta kp_tmp+1
                lda kp_tmp
                clc
                adc kp_viblo,x
                sta kp_freqlo,x
                lda kp_tmp+1
                adc kp_vibhi,x
                sta kp_freqhi,x
                rts

        kp_voff:  .byte 0, 7, 14
        kp_vbit:  .byte 1, 2, 4
        """;

    /// <summary>
    /// Keeps the PAL tempo on NTSC: every sixth sound_play returns at once, so the player runs 50 times a second on a
    /// 60 Hz machine. kp_ntsc is set by sound_init (detected, or 1 for NTSC-only timing).
    /// </summary>
    public const string Tempo = """
                lda kp_ntsc
                beq kp_tempo_ok
                dec kp_skip
                bpl kp_tempo_ok
                lda #5
                sta kp_skip
                rts
        kp_tempo_ok:
        """;

    /// <summary>Checks PAL or NTSC once in sound_init by finding the last raster line (PAL has 312 lines, NTSC 263).</summary>
    public const string Detect = """
        kp_detect1:
                lda $d012
        kp_detect2:
                cmp $d012
                beq kp_detect2
                bmi kp_detect1
                and #3
                cmp #3
                beq kp_detect_pal
                lda #96
                sta kp_ftoff
        NTSCFLAG
        kp_detect_pal:
        """;

    /// <summary>Marks the machine as NTSC for <see cref="Tempo"/>.</summary>
    public const string NtscFlag = """
                lda #1
                sta kp_ntsc
        """;

    /// <summary>music_start for a project with one song, whose tables are assembled with the player.</summary>
    public const string MusicStart = """
        // ---- music_start: A = subtune number. Starts the tune from the top.
        music_start:
                php
                sei
                pha
                ldx #2
        kp_ms_clear:
                txa
        kp_ms_clear2:
                tay
                lda #0
                sta kp_slotvars,y
                tya
                clc
                adc #6
                cmp #kp_slotvars_end - kp_slotvars
                bcc kp_ms_clear2
                dex
                bpl kp_ms_clear
                pla
                tay
                lda kp_sub_speed,y
                sta kp_speed
                sec
                sbc #1
                sta kp_tick
                tya
                sta kp_tmp
                asl
                adc kp_tmp
                tay
                ldx #0
        kp_ms_voice:
                lda kp_sub_lo,y
                sta kp_ordlo,x
                lda kp_sub_hi,y
                sta kp_ordhi,x
                lda #1
                sta kp_active,x
                tya
                pha
                jsr kp_nextpat
                pla
                tay
                iny
                inx
                cpx #3
                bne kp_ms_voice
                lda #1
                sta kp_playing
                plp
                rts
        """;

    /// <summary>Points slot X at pattern Y of the only song.</summary>
    public const string PatternPointer = """
                lda kp_pat_lo,y
                sta kp_patlo,x
                lda kp_pat_hi,y
                sta kp_pathi,x
        """;

    /// <summary>
    /// music_select and music_start for a project with several songs. The song is a block of data that can be anywhere in
    /// memory (<see cref="SongData"/>): music_start copies its instruments and wave programs in front of the sound
    /// effects' ones, and leaves its patterns and order lists where they are. The copy runs with interrupts on, so a big
    /// song does not hold up raster interrupts; sound_play leaves kp_ptr and the music's instruments alone while kp_playing is 0.
    /// </summary>
    public const string MusicStartSelected = """
        // ---- music_select: A = low byte, X = high byte of a song's address. The next music_start plays from there.
        // Starts nothing, and sound_init keeps the choice. Songs loaded to the same address need it only once.
        music_select:
                sta kp_song
                stx kp_song+1
                rts

        // ---- music_start: A = subtune number. Starts that tune of the selected song from the top.
        // Reads the song's data afresh, so it plays whatever was last loaded there. Does nothing before music_select.
        music_start:
                ldx kp_song+1
                bne kp_ms_selected
                rts
        kp_ms_selected:
                pha
                lda #0
                sta kp_playing
                stx kp_base+1
                stx kp_ptr+1
                lda kp_song
                sta kp_base
                sta kp_ptr
                // The header: instruments, wave steps (0 = 256), then offsets from the start of the song.
                ldy #0
                lda (kp_ptr),y
                sta kp_count
                iny
                lda (kp_ptr),y
                sta kp_steps
                iny
                lda (kp_ptr),y
                clc
                adc kp_base
                sta kp_np_lo+1
                iny
                lda (kp_ptr),y
                adc kp_base+1
                sta kp_np_lo+2
                iny
                lda (kp_ptr),y
                clc
                adc kp_base
                sta kp_np_hi+1
                iny
                lda (kp_ptr),y
                adc kp_base+1
                sta kp_np_hi+2
                iny
                lda (kp_ptr),y
                clc
                adc kp_base
                sta kp_sub
                iny
                lda (kp_ptr),y
                adc kp_base+1
                sta kp_sub+1
                // 17 instrument tables, then 3 wave tables, one after another from the end of the header.
                lda kp_ptr
                clc
                adc #8
                sta kp_ptr
                bcc kp_ms_tables
                inc kp_ptr+1
        kp_ms_tables:
                ldx #0
        kp_ms_table:
                lda kp_ms_lo,x
                sta kp_ms_put+1
                lda kp_ms_hi,x
                sta kp_ms_put+2
                ldy #0
        kp_ms_copy:
                lda (kp_ptr),y
        kp_ms_put:
                sta $ffff,y
                iny
                cpy kp_count
                bne kp_ms_copy
                tya
                bne kp_ms_advance
                inc kp_ptr+1
        kp_ms_advance:
                clc
                adc kp_ptr
                sta kp_ptr
                bcc kp_ms_nexttable
                inc kp_ptr+1
        kp_ms_nexttable:
                inx
                cpx #17
                bne kp_ms_samecount
                lda kp_steps
                sta kp_count
        kp_ms_samecount:
                cpx #20
                bne kp_ms_table

                // The tune: its speed, then the offset of each voice's order list (7 bytes a tune).
                lda kp_sub+1
                sta kp_ptr+1
                lda kp_sub
                sta kp_ptr
                pla
                tax
                beq kp_ms_found
        kp_ms_find:
                lda kp_ptr
                clc
                adc #7
                sta kp_ptr
                bcc kp_ms_findnext
                inc kp_ptr+1
        kp_ms_findnext:
                dex
                bne kp_ms_find
        kp_ms_found:
                php
                sei
                ldx #2
        kp_ms_clear:
                txa
        kp_ms_clear2:
                tay
                lda #0
                sta kp_slotvars,y
                tya
                clc
                adc #6
                cmp #kp_slotvars_end - kp_slotvars
                bcc kp_ms_clear2
                dex
                bpl kp_ms_clear
                ldy #0
                lda (kp_ptr),y
                sta kp_speed
                sec
                sbc #1
                sta kp_tick
                ldx #0
        kp_ms_voice:
                iny
                lda (kp_ptr),y
                clc
                adc kp_base
                sta kp_ordlo,x
                iny
                lda (kp_ptr),y
                adc kp_base+1
                sta kp_ordhi,x
                lda #1
                sta kp_active,x
                inx
                cpx #3
                bne kp_ms_voice
                dex
        kp_ms_first:
                jsr kp_nextpat
                dex
                bpl kp_ms_first
                lda #1
                sta kp_playing
                plp
                rts

        // Where music_start copies the song's instrument and wave tables to.
        INSTRUMENTTABLES
        kp_song: .byte 0, 0
        kp_base: .byte 0, 0
        kp_sub: .byte 0, 0
        kp_count: .byte 0
        kp_steps: .byte 0
        """;

    /// <summary>Points slot X at pattern Y of the song at kp_base. music_start sets the two table addresses.</summary>
    public const string PatternPointerSelected = """
        kp_np_lo:
                lda $ffff,y
                clc
                adc kp_base
                sta kp_patlo,x
        kp_np_hi:
                lda $ffff,y
                adc kp_base+1
                sta kp_pathi,x
        """;
}
