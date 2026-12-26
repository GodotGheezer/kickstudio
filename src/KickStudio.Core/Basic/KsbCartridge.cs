using System.Globalization;
using KickStudio.Core.Images;
using KickStudio.Core.Projects;

namespace KickStudio.Core.Basic;

/// <summary>
/// Puts a converted program in a cartridge. The cartridge starts the C64 as usual, copies the program to where it runs in
/// memory and starts it, so the program is the same as on a disk.
/// </summary>
internal static class KsbCartridge
{
    // Where the loader compares its place with the end of the program.
    private const int EndLow = 0x72;
    private const int EndHigh = 0x78;

    /// <summary>Machine code for $8000. From "lda #&lt;program" on it runs at $0334, because the banks change below it.</summary>
    private static readonly byte[] Loader =
    [
        0x09, 0x80,                     // where it starts
        0x5e, 0xfe,                     // RESTORE does what it does without a cartridge
        0xc3, 0xc2, 0xcd, 0x38, 0x30,   // CBM80
        0xa2, 0x00,                     // ldx #0
        0x8e, 0x16, 0xd0,               // stx $d016
        0x20, 0x84, 0xff,               // jsr $ff84: IOINIT
        0x20, 0x87, 0xff,               // jsr $ff87: RAMTAS
        0x20, 0x8a, 0xff,               // jsr $ff8a: RESTOR
        0x20, 0x81, 0xff,               // jsr $ff81: CINT
        0x20, 0x53, 0xe4,               // jsr $e453: BASIC's vectors
        0x20, 0xbf, 0xe3,               // jsr $e3bf: BASIC's zero page
        0x58,                           // cli
        0xa9, 0x00,                     // lda #0: no messages from the KERNAL
        0x20, 0x90, 0xff,               // jsr $ff90
        0xa2, 0xfb,                     // ldx #$fb
        0x9a,                           // txs
        0xa2, 0x5a,                     // ldx #the length of the rest: the rest runs in RAM, because the banks change below it
        0xbd, 0x37, 0x80,               // lda the rest,x
        0x9d, 0x34, 0x03,               // sta $0334,x
        0xca,                           // dex
        0x10, 0xf7,                     // bpl -
        0x4c, 0x34, 0x03,               // jmp $0334
        0xa9, 0x92,                     // lda #<program: from
        0x85, 0x22,                     // sta $22
        0xa9, 0x80,                     // lda #>program
        0x85, 0x23,                     // sta $23
        0xa9, 0x01,                     // lda #$01: to
        0x85, 0x24,                     // sta $24
        0xa9, 0x08,                     // lda #$08
        0x85, 0x25,                     // sta $25
        0xa0, 0x00,                     // ldy #0
        0x84, 0x26,                     // sty $26: the bank
        0x8c, 0x00, 0x08,               // sty $0800
        0xb1, 0x22,                     // lda ($22),y
        0x91, 0x24,                     // sta ($24),y
        0xe6, 0x24,                     // inc $24
        0xd0, 0x02,                     // bne +
        0xe6, 0x25,                     // inc $25
        0xe6, 0x22,                     // inc $22
        0xd0, 0x13,                     // bne +
        0xe6, 0x23,                     // inc $23
        0xa5, 0x23,                     // lda $23
        0xc9, 0xa0,                     // cmp #$a0
        0xd0, 0x0b,                     // bne +
        0xe6, 0x26,                     // inc $26
        0xa5, 0x26,                     // lda $26
        0x8d, 0x00, 0xde,               // sta $de00: the next bank
        0xa9, 0x80,                     // lda #$80
        0x85, 0x23,                     // sta $23
        0xa5, 0x24,                     // lda $24
        0xc9, 0xff,                     // cmp #$ff: the end, low
        0xd0, 0xd9,                     // bne move
        0xa5, 0x25,                     // lda $25
        0xc9, 0xff,                     // cmp #$ff: and high
        0xd0, 0xd3,                     // bne move
        0x85, 0x2e,                     // sta $2e
        0xa5, 0x24,                     // lda $24
        0x85, 0x2d,                     // sta $2d
        0xa9, 0x80,                     // lda #$80: a Magic Desk cartridge goes away
        0x8d, 0x00, 0xde,               // sta $de00
        0x20, 0x59, 0xa6,               // jsr $a659: CLR
        0xa9, 0xe3,                     // lda #$e3: the end of the program leads to BASIC's cold start
        0x48,                           // pha
        0xa9, 0x93,                     // lda #$93
        0x48,                           // pha
        0x4c, 0x10, 0x08,               // jmp $0810
    ];

    /// <summary>The cartridge's ROM: the loader and then the program.</summary>
    /// <exception cref="InvalidDataException">The program can't be a cartridge of this type.</exception>
    public static byte[] ToRom(CartridgeType type, byte[] prg)
    {
        if (type is not (CartridgeType.Normal8K or CartridgeType.MagicDesk))
        {
            throw new InvalidDataException($"A KickStudio BASIC program can't be a cartridge of the type {CartridgeImage.Describe(type)}. In Build > Project Options, choose normal 8K for a small program or Magic Desk for one of any size.");
        }

        var program = prg[2..];
        var room = 0x2000 - Loader.Length;
        if (type == CartridgeType.Normal8K && program.Length > room)
        {
            throw new InvalidDataException(string.Create(CultureInfo.InvariantCulture, $"The program takes {program.Length:N0} bytes, and a normal 8K cartridge has room for {room:N0}. Choose Magic Desk in Build > Project Options."));
        }

        var end = BasicProgram.LoadAddress + program.Length;
        byte[] rom = [.. Loader, .. program];
        rom[EndLow] = (byte)end;
        rom[EndHigh] = (byte)(end >> 8);
        return rom;
    }
}
