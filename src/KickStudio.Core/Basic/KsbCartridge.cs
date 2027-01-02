using System.Globalization;
using System.Runtime.InteropServices;
using KickStudio.Core.Images;
using KickStudio.Core.Projects;

namespace KickStudio.Core.Basic;

/// <summary>
/// Puts a converted program in a cartridge. The cartridge starts the C64 as usual, copies the program to where it runs in
/// memory and starts it, so the program is the same as on a disk.
/// </summary>
public static class KsbCartridge
{
    // Where the numbers that depend on the program are in the loader: its pages, its place in both halves of a page, and its end.
    private const int Pages = 0x5b, From = 0x5f, FromHalf = 0x65, EndLow = 0x97, EndHigh = 0x9b;

    /// <summary>Where the list of the parts' files begins, for a program that has parts.</summary>
    public static int DirectoryOffset(CartridgeType type) => type == CartridgeType.EasyFlash ? 0 : Loader.Length;

    /// <summary>Machine code for $8000. From "ldx #the number of pages" on it runs at $0334, because the banks change below it.</summary>
    private static readonly byte[] Loader =
    [
        0x09, 0x80,                     // where it starts
        0x5e, 0xfe,                     // RESTORE does what it does without a cartridge
        0xc3, 0xc2, 0xcd, 0x38, 0x30,   // CBM80
        0xa2, 0x00,                     // ldx #0
        0x8e, 0x16, 0xd0,               // stx $d016
        0x20, 0x84, 0xff,               // jsr $ff84: IOINIT
        0xa9, 0x00,                     // lda #0: what the KERNAL's RAMTAS ($ff87) does, without its test of all memory, which takes over a second
        0xa8,                           // tay
        0x99, 0x02, 0x00,               // sta $0002,y
        0x99, 0x00, 0x02,               // sta $0200,y
        0x99, 0x00, 0x03,               // sta $0300,y
        0xc8,                           // iny
        0xd0, 0xf4,                     // bne -
        0xa9, 0x3c,                     // lda #$3c: the tape buffer is at $033c
        0x85, 0xb2,                     // sta $b2
        0xa9, 0x03,                     // lda #$03
        0x85, 0xb3,                     // sta $b3
        0xa9, 0x08,                     // lda #$08: BASIC's memory begins at $0800
        0x8d, 0x82, 0x02,               // sta $0282
        0xa9, 0x80,                     // lda #$80: and ends before $8000
        0x8d, 0x84, 0x02,               // sta $0284
        0xa9, 0x04,                     // lda #$04: the screen is at $0400
        0x8d, 0x88, 0x02,               // sta $0288
        0x20, 0x8a, 0xff,               // jsr $ff8a: RESTOR
        0x20, 0x81, 0xff,               // jsr $ff81: CINT
        0x20, 0x53, 0xe4,               // jsr $e453: BASIC's vectors
        0x20, 0xbf, 0xe3,               // jsr $e3bf: BASIC's zero page
        0x58,                           // cli
        0xa9, 0x00,                     // lda #0: no messages from the KERNAL
        0x20, 0x90, 0xff,               // jsr $ff90
        0xa2, 0xfb,                     // ldx #$fb
        0x9a,                           // txs
        0xa2, 0x54,                     // ldx #the length of the rest - 1: the rest runs in RAM, because the banks change below it
        0xbd, 0x5a, 0x80,               // lda the rest,x
        0x9d, 0x34, 0x03,               // sta $0334,x
        0xca,                           // dex
        0x10, 0xf7,                     // bpl -
        0x4c, 0x34, 0x03,               // jmp $0334
        0xa2, 0xff,                     // ldx #the number of pages
        0xa0, 0x00,                     // ldy #0
        0xb9, 0x00, 0x80,               // lda the program - 1,y: both halves of a page in one go
        0x99, 0x00, 0x08,               // sta $0800,y
        0xb9, 0x80, 0x80,               // lda the program + 127,y
        0x99, 0x80, 0x08,               // sta $0880,y
        0xc8,                           // iny
        0x10, 0xf1,                     // bpl move
        0xee, 0x3d, 0x03,               // inc the page of each address
        0xee, 0x43, 0x03,               // inc
        0xee, 0x40, 0x03,               // inc
        0xee, 0x3a, 0x03,               // inc
        0xad, 0x3a, 0x03,               // lda the page it reads
        0xc9, 0xa0,                     // cmp #$a0
        0xd0, 0x10,                     // bne same
        0xee, 0x5e, 0x03,               // inc the bank
        0xa9, 0x00,                     // lda #the bank
        0x8d, 0x00, 0xde,               // sta $de00
        0xa9, 0x80,                     // lda #$80
        0x8d, 0x3a, 0x03,               // sta the page it reads
        0x8d, 0x40, 0x03,               // sta
        0xca,                           // dex
        0xd0, 0xc9,                     // bne page
        0x8e, 0x00, 0x08,               // stx $0800
        0xa9, 0xff,                     // lda #the end, low
        0x85, 0x2d,                     // sta $2d
        0xa9, 0xff,                     // lda #and high
        0x85, 0x2e,                     // sta $2e
        0xa9, 0x80,                     // lda #$80: a Magic Desk cartridge goes away
        0x8d, 0x00, 0xde,               // sta $de00
        0x20, 0x59, 0xa6,               // jsr $a659: CLR
        0xa9, 0xe3,                     // lda #$e3: the end of the program leads to BASIC's cold start
        0x48,                           // pha
        0xa9, 0x93,                     // lda #$93
        0x48,                           // pha
        0x4c, 0x10, 0x08,               // jmp $0810
    ];

    private const int EasyFlashBank = 0x4000;

    /// <summary>
    /// Machine code for $ff00 in bank 0 of an EasyFlash, which shows up there when the C64 starts. All but its beginning runs
    /// at $0100. The bank also has the list of the parts' files, at $8000. The program and those files begin in bank 1.
    /// </summary>
    private static readonly byte[] EasyFlashLoader =
    [
        0x78,                           // sei
        0xa2, 0xff,                     // ldx #$ff
        0x9a,                           // txs
        0xd8,                           // cld
        0xa9, 0x08,                     // lda #$08
        0x8d, 0x16, 0xd0,               // sta $d016
        0x9d, 0x00, 0x01,               // sta $0100,x: writes to all of a page, so the memory is awake
        0xca,                           // dex
        0xd0, 0xfa,                     // bne -
        0xa9, 0x00,                     // lda #0: what the KERNAL's RAMTAS ($ff87) does, without its test of all memory, which takes over a second
        0xa8,                           // tay
        0x99, 0x02, 0x00,               // sta $0002,y
        0x99, 0x00, 0x02,               // sta $0200,y
        0x99, 0x00, 0x03,               // sta $0300,y
        0xc8,                           // iny
        0xd0, 0xf4,                     // bne -
        0xa9, 0x3c,                     // lda #$3c: the tape buffer is at $033c
        0x85, 0xb2,                     // sta $b2
        0xa9, 0x03,                     // lda #$03
        0x85, 0xb3,                     // sta $b3
        0xa9, 0x08,                     // lda #$08: BASIC's memory begins at $0800
        0x8d, 0x82, 0x02,               // sta $0282
        0xa9, 0xa0,                     // lda #$a0: and ends before $a000
        0x8d, 0x84, 0x02,               // sta $0284
        0xa9, 0x04,                     // lda #$04: the screen is at $0400
        0x8d, 0x88, 0x02,               // sta $0288
        0xa2, 0x9f,                     // ldx #the length of the rest: the rest runs in RAM, at $0100
        0xbd, 0x44, 0xff,               // lda the rest - 1,x
        0x9d, 0xff, 0x00,               // sta $00ff,x
        0xca,                           // dex
        0xd0, 0xf7,                     // bne -
        0x4c, 0x00, 0x01,               // jmp $0100
        0x40,                           // rti: RESTORE does nothing here
        0xa9, 0x04,                     // lda #$04: the cartridge is off
        0x8d, 0x02, 0xde,               // sta $de02
        0xa9, 0x7f,                     // lda #$7f: with RUN/STOP, Q or C= down
        0x8d, 0x00, 0xdc,               // sta $dc00
        0xa2, 0xff,                     // ldx #$ff
        0x8e, 0x02, 0xdc,               // stx $dc02
        0xe8,                           // inx
        0x8e, 0x03, 0xdc,               // stx $dc03
        0xad, 0x01, 0xdc,               // lda $dc01
        0x8e, 0x02, 0xdc,               // stx $dc02
        0x8e, 0x00, 0xdc,               // stx $dc00
        0x29, 0xe0,                     // and #$e0
        0xc9, 0xe0,                     // cmp #$e0
        0xf0, 0x03,                     // beq go
        0x6c, 0xfc, 0xff,               // jmp ($fffc): the C64 starts without the cartridge
        0x8e, 0x16, 0xd0,               // stx $d016
        0x20, 0x84, 0xff,               // jsr $ff84: IOINIT
        0x20, 0x8a, 0xff,               // jsr $ff8a: RESTOR
        0x20, 0x81, 0xff,               // jsr $ff81: CINT
        0x20, 0x53, 0xe4,               // jsr $e453: BASIC's vectors
        0x20, 0xbf, 0xe3,               // jsr $e3bf: BASIC's zero page
        0x58,                           // cli
        0xa9, 0x00,                     // lda #0: no messages from the KERNAL
        0x20, 0x90, 0xff,               // jsr $ff90
        0xa2, 0xfb,                     // ldx #$fb
        0x9a,                           // txs
        0xa9, 0x01,                     // lda #1: the program begins in bank 1
        0x8d, 0x00, 0xde,               // sta $de00
        0xa9, 0x87,                     // lda #$87: 16K at $8000
        0x8d, 0x02, 0xde,               // sta $de02
        0xa2, 0xff,                     // ldx #the number of pages
        0xa0, 0x00,                     // ldy #0
        0xb9, 0x00, 0x80,               // lda the program - 1,y: both halves of a page in one go
        0x99, 0x00, 0x08,               // sta $0800,y
        0xb9, 0x80, 0x80,               // lda the program + 127,y
        0x99, 0x80, 0x08,               // sta $0880,y
        0xc8,                           // iny
        0x10, 0xf1,                     // bpl move
        0xee, 0x53, 0x01,               // inc the page of each address
        0xee, 0x59, 0x01,               // inc
        0xee, 0x56, 0x01,               // inc
        0xee, 0x50, 0x01,               // inc
        0xad, 0x50, 0x01,               // lda the page it reads
        0xc9, 0xc0,                     // cmp #$c0
        0xd0, 0x10,                     // bne same
        0xee, 0x74, 0x01,               // inc the bank
        0xa9, 0x01,                     // lda #the bank
        0x8d, 0x00, 0xde,               // sta $de00
        0xa9, 0x80,                     // lda #$80
        0x8d, 0x50, 0x01,               // sta the page it reads
        0x8d, 0x56, 0x01,               // sta
        0xca,                           // dex
        0xd0, 0xc9,                     // bne page
        0x8e, 0x00, 0x08,               // stx $0800
        0xa9, 0xff,                     // lda #the end, low
        0x85, 0x2d,                     // sta $2d
        0xa9, 0xff,                     // lda #and high
        0x85, 0x2e,                     // sta $2e
        0xa9, 0x04,                     // lda #$04: the cartridge is off again
        0x8d, 0x02, 0xde,               // sta $de02
        0x20, 0x59, 0xa6,               // jsr $a659: CLR
        0xa9, 0xe3,                     // lda #$e3: the end of the program leads to BASIC's cold start
        0x48,                           // pha
        0xa9, 0x93,                     // lda #$93
        0x48,                           // pha
        0x4c, 0x10, 0x08,               // jmp $0810
    ];

    private const int EasyFlashStart = 0x3f00, EasyFlashNmi = 0x44, EasyFlashPages = 0x90, EasyFlashEndLow = 0xcc, EasyFlashEndHigh = 0xd0;

    /// <summary>How many pages the loader copies, from $0800 on. The program begins one byte later.</summary>
    private static byte PagesOf(byte[] program) => (byte)((program.Length + 1 + 0xff) >> 8);

    private static byte[] ToEasyFlash(byte[] program, IReadOnlyList<byte[]> parts, bool savesGames)
    {
        List<byte> rom = [.. Enumerable.Repeat((byte)0xff, EasyFlashBank), 0, .. program];
        var end = BasicProgram.LoadAddress + program.Length;
        EasyFlashLoader.CopyTo(CollectionsMarshal.AsSpan(rom)[EasyFlashStart..]);
        rom[EasyFlashStart + EasyFlashPages] = PagesOf(program);
        rom[EasyFlashStart + EasyFlashEndLow] = (byte)end;
        rom[EasyFlashStart + EasyFlashEndHigh] = (byte)(end >> 8);

        // Where the processor goes for RESTORE, at the start and for an interrupt.
        byte[] vectors = [EasyFlashNmi, 0xff, 0x00, 0xff, EasyFlashNmi, 0xff];
        vectors.CopyTo(CollectionsMarshal.AsSpan(rom)[0x3ffa..]);
        AddParts(rom, parts, 0, EasyFlashBank);
        if (savesGames)
        {
            KsbFlashDriver.CopyTo(CollectionsMarshal.AsSpan(rom));
            var room = KsbSaves.FirstBank * EasyFlashBank;
            if (rom.Count > room)
            {
                throw new InvalidDataException(string.Create(CultureInfo.InvariantCulture, $"The program and its parts take {rom.Count:N0} bytes of the cartridge. With SAVE GAME, an EasyFlash has room for {room:N0}."));
            }
        }

        return [.. rom];
    }

    /// <summary>Adds the files of the parts, and fills in their list.</summary>
    private static void AddParts(List<byte> rom, IReadOnlyList<byte[]> parts, int list, int bank)
    {
        for (var i = 0; i < parts.Count; i++)
        {
            // Each file starts at a page, so the program can copy whole pages.
            var file = parts[i];
            rom.AddRange(new byte[-rom.Count & 0xff]);
            var length = file.Length - 2;
            byte[] entry = [(byte)(rom.Count / bank), (byte)(0x80 + (rom.Count % bank >> 8)), file[0], file[1], (byte)length, (byte)(length >> 8)];
            for (var b = 0; b < entry.Length; b++)
            {
                rom[list + (i * entry.Length) + b] = entry[b];
            }

            rom.AddRange(file[2..]);
        }
    }

    /// <summary>The cartridge's ROM: the loader, the list of the parts' files, the program, and those files.</summary>
    /// <param name="type">The type of cartridge.</param>
    /// <param name="prg">The program, as a .prg file.</param>
    /// <param name="parts">The files of the program's parts, which are .prg files too.</param>
    /// <param name="savesGames">True when the program needs the last banks of an EasyFlash for saved games.</param>
    /// <param name="sprites">The sprites that stay in the cartridge. They go behind the parts, as the last file in the list.</param>
    /// <exception cref="InvalidDataException">The program can't be a cartridge of this type.</exception>
    public static byte[] ToRom(CartridgeType type, byte[] prg, IReadOnlyList<byte[]>? parts = null, bool savesGames = false, byte[]? sprites = null)
    {
        if (type is not (CartridgeType.Normal8K or CartridgeType.MagicDesk or CartridgeType.EasyFlash))
        {
            throw new InvalidDataException($"A KickStudio BASIC program can't be a cartridge of the type {CartridgeImage.Describe(type)}. In Build > Project Options, choose normal 8K for a small program, or Magic Desk or EasyFlash for one of any size.");
        }

        if (sprites is { Length: > 0 })
        {
            // A file begins with an address, which these don't need.
            parts = [.. parts ?? [], [0, 0, .. sprites]];
        }

        var program = prg[2..];
        if (type == CartridgeType.EasyFlash)
        {
            return ToEasyFlash(program, parts ?? [], savesGames);
        }

        var room = 0x2000 - Loader.Length;
        if (type == CartridgeType.Normal8K && program.Length > room)
        {
            throw new InvalidDataException(string.Create(CultureInfo.InvariantCulture, $"The program takes {program.Length:N0} bytes, and a normal 8K cartridge has room for {room:N0}. Choose Magic Desk or EasyFlash in Build > Project Options."));
        }

        var end = BasicProgram.LoadAddress + program.Length;
        var from = Loader.Length + ((parts?.Count ?? 0) * KsbParts.DirectoryEntrySize);
        if (type == CartridgeType.MagicDesk)
        {
            // The loader copies whole pages, from $0800 on, and a page has to be in one bank.
            from = ((from + 0xff) & ~0xff) + 1;
        }

        List<byte> rom = [.. Loader, .. new byte[from - Loader.Length], .. program];
        rom[Pages] = PagesOf(program);
        foreach (var (place, address) in new[] { (From, 0x8000 + from - 1), (FromHalf, 0x8000 + from + 127) })
        {
            rom[place] = (byte)address;
            rom[place + 1] = (byte)(address >> 8);
        }

        rom[EndLow] = (byte)end;
        rom[EndHigh] = (byte)(end >> 8);
        AddParts(rom, parts ?? [], Loader.Length, 0x2000);
        return [.. rom];
    }
}
