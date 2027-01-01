using System.Globalization;
using KickStudio.Core.Assets;
using KickStudio.Core.Projects;

namespace KickStudio.Core.Basic;

/// <summary>Where a program can load its parts from, which depends on the output type.</summary>
public enum KsbPartStorage
{
    /// <summary>Nowhere: a .prg on its own, or a cartridge without banks.</summary>
    None,
    Disk,
    MagicDesk,
    EasyFlash,
}

/// <summary>A file with something a program loads while it runs.</summary>
/// <param name="FileName">The .prg in the build folder.</param>
/// <param name="DiskName">Its name on the disk.</param>
public sealed record KsbPartFile(string FileName, string DiskName);

/// <summary>
/// The parts of a program: assets and code that take turns in memory. What the VIC-II reads has an area behind the sprites and
/// charsets that are always there, and the rest has one behind the program. Both are as big as the biggest part needs. Bitmaps
/// go to their own addresses. Each of these is a file, so nothing between them is overwritten.
/// </summary>
internal sealed class KsbParts
{
    /// <summary>The build folder's folder for the files.</summary>
    public const string Folder = "parts";

    /// <summary>Bytes for each file in the list in a cartridge's first bank: bank, page, address and length. The packager writes it.</summary>
    public const int DirectoryEntrySize = 6;

    /// <summary>One file of a part, as a segment of its own.</summary>
    /// <param name="Name">The file's name on the disk.</param>
    /// <param name="Segment">The Kick Assembler segment.</param>
    /// <param name="Place">The label or address where it starts.</param>
    /// <param name="Includes">What is in it.</param>
    /// <param name="Limit">The label or address it has to stay below, or null for a bitmap.</param>
    /// <param name="Code">The part's code, which goes after the assets, or null.</param>
    public sealed record Section(string Name, string Segment, string Place, IReadOnlyList<KsbInclude> Includes, string? Limit, KsbCode? Code)
    {
        public string FileName => Name.ToLowerInvariant() + ".prg";
    }

    private readonly KsbPartStorage _storage;
    private readonly List<(string Name, List<Section> Sections)> _parts = [];

    /// <param name="parts">Each part's name, the assets of it that the program uses, and its code if it has any.</param>
    /// <param name="storage">Where the parts are loaded from.</param>
    public KsbParts(IEnumerable<(string Name, IReadOnlyList<KsbInclude> Includes, KsbCode? Code)> parts, KsbPartStorage storage)
    {
        _storage = storage;
        foreach (var (name, includes, code) in parts)
        {
            // Charsets have to start at a multiple of 2 KB, so they go first.
            var video = includes.Where(i => i.VideoSize > 0).OrderByDescending(Alignment).ToList();
            var data = includes.Where(i => i.VideoSize == 0 && i.Reserved.Count == 0).ToList();
            var sections = new List<Section>();
            void Add(string place, IReadOnlyList<KsbInclude> content, string? limit, KsbCode? code = null)
            {
                var number = sections.Count + 1;
                sections.Add(new Section(
                    DiskName(name) + (number == 1 ? string.Empty : string.Create(CultureInfo.InvariantCulture, $".{number}")),
                    string.Create(CultureInfo.InvariantCulture, $"Part_{name.ToLowerInvariant()}_{number}"),
                    place, content, limit, code));
            }

            if (video.Count > 0)
            {
                Add("rt_part_graphics", video, "rt_part_graphics_end");
                var size = video.Aggregate(0, (at, i) => ((at + Alignment(i) - 1) / Alignment(i) * Alignment(i)) + i.Size);
                GraphicsSize = Math.Max(GraphicsSize, size);
                GraphicsAlignment = Math.Max(GraphicsAlignment, video.Max(Alignment));
            }

            if (data.Count > 0 || code is not null)
            {
                Add("rt_part_data", data, "rt_part_data_end", code);
                DataSize = Math.Max(DataSize, data.Sum(i => i.Size) + (code?.EstimatedSize ?? 0));
            }

            foreach (var bitmap in includes.Where(i => i.Reserved.Count > 0))
            {
                Add(KsbGenerator.Hex(bitmap.Reserved[0].Start), [bitmap], null);
            }

            _parts.Add((name, sections));
        }
    }

    /// <summary>The most memory that the sprites and charsets of a part take.</summary>
    public int GraphicsSize { get; }

    public int GraphicsAlignment { get; } = 64;

    /// <summary>The most memory that the maps, screens, songs and code of a part take.</summary>
    public int DataSize { get; }

    public bool Any => _parts.Count > 0;

    public IEnumerable<Section> Sections => _parts.SelectMany(p => p.Sections);

    public IEnumerable<KsbInclude> Includes => Sections.SelectMany(s => s.Includes);

    public IReadOnlyList<KsbPartFile> Files => [.. Sections.Select(s => new KsbPartFile($"{Folder}/{s.FileName}", s.Name))];

    /// <summary>A part's name as a file. The C64 has no underscore.</summary>
    public static string DiskName(string part) => part.Replace('_', '-');

    /// <summary>What a part is called in the memory map.</summary>
    public static string BlockName(string part) => "Part " + part;

    private static int Alignment(KsbInclude include) => include.IsCharset ? 0x800 : 64;

    /// <summary>What has to be done at the start, before the variables are cleared.</summary>
    public string Start() => Any && _storage == KsbPartStorage.Disk ? """
                lda $ba                 // the parts are on the drive the program came from
                cmp #8
                bcs !+
                lda #8
        !:      sta rt_part_drive
        """ : string.Empty;

    /// <summary>The routines that load a part. They stay below $8000, where a cartridge shows up.</summary>
    /// <param name="game">The game commands in use, because some have to stop first.</param>
    public string Routines(KsbGame game)
    {
        if (!Any)
        {
            return string.Empty;
        }

        var first = new List<int> { 0 };
        foreach (var (_, sections) in _parts)
        {
            first.Add(first[^1] + sections.Count);
        }

        var stop = new List<string>();
        if (game.Sound && Includes.Any(i => i.IsSong))
        {
            stop.AddRange(["        sei                     // the music may be in the part that goes", "        jsr music_stop", "        cli"]);
        }

        if (game.IsShared || game.Boxes)
        {
            stop.Add("        jsr rt_sprites_off      // no sprites while their pictures change");
        }
        else if (game.Sprites)
        {
            stop.AddRange(["        lda #0                  // no sprites while their pictures change", "        sta rt_sprite_on", "        sta VIC_SPRITE_ENABLE"]);
        }

        if (game.Images)
        {
            stop.Add("        jsr rt_images_forget    // their copies are of no use then");
        }

        if (game.Scroll)
        {
            stop.Add("        jsr rt_scroll_freeze    // the map may be in the part that goes");
        }

        if (game.Tiles)
        {
            stop.AddRange(["        lda #0", "        sta rt_tile_on"]);
        }

        if (game.Flags)
        {
            stop.AddRange(["        lda #0", "        sta rt_flag_table", "        sta rt_flag_table + 1"]);
        }

        var common = $$"""
            // Loads the part with the number in A, unless it is there already.
            rt_part_load:
                    cmp rt_part
                    bne !+
                    rts
            !:      pha
                    lda #0                  // none, until it is all there
                    sta rt_part
            {{string.Join('\n', stop)}}
                    pla
                    pha
                    tax
                    lda rt_part_first - 1, x
                    sta rt_part_file
                    lda rt_part_first, x
                    sta rt_part_last
            !loop:  ldx rt_part_file
                    cpx rt_part_last
                    beq !done+
                    jsr rt_part_load_file
                    inc rt_part_file
                    bne !loop-
            !done:  pla
                    sta rt_part
                    rts
            {{(HasCode ? Call : string.Empty)}}
            rt_part_first: .byte {{string.Join(", ", first.Select(f => f.ToString(CultureInfo.InvariantCulture)))}}

            """;
        return string.Join('\n', (common + (_storage == KsbPartStorage.Disk ? FromDisk() : FromCartridge(game))).ReplaceLineEndings("\n").Split('\n').Where(l => l.Length > 0));
    }

    private bool HasCode => Sections.Any(s => s.Code is not null);

    // A subroutine that may bring in another part can't be called from a part directly: the code to go back to would be gone.
    private const string Call = """
        // Calls the routine after the address in A and X, in the part Y or in memory anyway when that is 0. Then it loads the
        // part again that was there before.
        rt_part_call:
                sta rt_a
                stx rt_a + 1
                lda rt_part
                pha
                jsr !go+
                pla
                jmp rt_part_load
        !go:    lda rt_a + 1
                pha
                lda rt_a
                pha
                tya
                beq !+
                jmp rt_part_load        // its RTS goes to the routine
        !:      rts
        """;

    private string FromDisk()
    {
        var names = Sections.Select(s => s.Name).ToList();
        var texts = string.Join('\n', names.Select((n, i) => string.Create(CultureInfo.InvariantCulture, $"rt_part_name_{i}: .byte {string.Join(", ", Images.D64Image.ToPetscii(n).Select(b => $"${b:x2}"))}")));
        string Each(string part) => string.Join(", ", names.Select((_, i) => string.Create(CultureInfo.InvariantCulture, $"{part}rt_part_name_{i}")));
        return $$"""
            rt_part_load_file:
                    lda rt_part_names_low, x
                    ldy rt_part_names_high, x
                    sta rt_ptr
                    lda rt_part_lengths, x
                    ldx rt_ptr
                    jsr KERNAL_SETNAM
                    lda #1
                    ldx rt_part_drive
                    ldy #1
                    jsr KERNAL_SETLFS
                    jsr rt_drive_load
                    bcs !error+
                    jsr KERNAL_READST
                    and #$bf
                    bne !+
                    rts
            !:      ldx #29                 // ?LOAD ERROR
                    jmp rt_error
            !error: jmp rt_file_error
            rt_part_drive: .byte 8
            rt_part_lengths: .byte {{string.Join(", ", names.Select(n => n.Length.ToString(CultureInfo.InvariantCulture)))}}
            rt_part_names_low: .byte {{Each("<")}}
            rt_part_names_high: .byte {{Each(">")}}
            {{texts}}
            """;
    }

    // The cartridge only shows while CPU_PORT is $37. What is written then still goes to the RAM below it, and the interrupt
    // brings that RAM back for itself. That isn't enough for the second half of an EasyFlash bank, so the interrupt turns that
    // cartridge off, and rt_cartridge tells it to turn it on again.
    private string FromCartridge(KsbGame game) => $$"""
        rt_part_load_file:
                lda #$37                // the cartridge is at $8000
                sta CPU_PORT
        {{(IsEasyFlash ? game.HasInterrupt ? "        lda #$87\n        sta rt_cartridge\n        sta $de02" : "        lda #$87\n        sta $de02" : "")}}
                lda #0
                sta $de00    // its first bank has the list of files
                lda #<PART_DIRECTORY
                sta rt_ptr
                lda #>PART_DIRECTORY
                sta rt_ptr + 1
        !next:  dex
                bmi !+
                clc
                lda rt_ptr
                adc #6
                sta rt_ptr
                bcc !next-
                inc rt_ptr + 1
                bne !next-
        !:      ldy #5                  // a file: its bank, page, address and length
                lda (rt_ptr), y
                sta rt_b + 1
                dey
                lda (rt_ptr), y
                sta rt_b
                dey
                lda (rt_ptr), y
                sta rt_a + 1
                dey
                lda (rt_ptr), y
                sta rt_a
                dey
                lda (rt_ptr), y
                tax
                dey
                lda (rt_ptr), y
                sta rt_t
                stx rt_ptr + 1
                sta $de00
                sty rt_ptr
        !page:  lda rt_b + 1
                beq !rest+
        !:      lda (rt_ptr), y
                sta (rt_a), y
                iny
                bne !-
                inc rt_a + 1
                dec rt_b + 1
                inc rt_ptr + 1
                lda rt_ptr + 1
                cmp #${{(IsEasyFlash ? "c0" : "a0")}}
                bne !page-
                lda #$80                // the next bank
                sta rt_ptr + 1
                inc rt_t
                lda rt_t
                sta $de00
                jmp !page-
        !rest:  cpy rt_b
                beq !+
                lda (rt_ptr), y
                sta (rt_a), y
                iny
                bne !rest-
        !:
        {{(!IsEasyFlash ? "        lda #$80                // the cartridge is off\n        sta $de00"
            : (game.HasInterrupt ? "        lda #0\n        sta rt_cartridge\n" : "") + "        lda #$04                // the cartridge is off\n        sta $de02")}}
                lda #$36
                sta CPU_PORT
                rts
        """.Replace("PART_DIRECTORY", KsbGenerator.Hex(0x8000 + KsbCartridge.DirectoryOffset(IsEasyFlash ? CartridgeType.EasyFlash : CartridgeType.MagicDesk)), StringComparison.Ordinal);

    private bool IsEasyFlash => _storage == KsbPartStorage.EasyFlash;

    /// <summary>True when the interrupt has to turn the cartridge off while a part loads.</summary>
    public bool CanInterruptCartridge => Any && IsEasyFlash;

    /// <summary>Writes the segments with what is in the parts, for the end of the program.</summary>
    public void Write(KsbCode output)
    {
        foreach (var (name, sections) in _parts)
        {
            foreach (var section in sections)
            {
                output.Text(string.Empty);
                output.Text($"// Part {name}");
                output.Text($".segment {section.Segment} [outPrg=\"{Folder}/{section.FileName}\"]");
                output.Text($"* = {section.Place} \"{BlockName(name)}\"");
                foreach (var include in section.Includes)
                {
                    output.Source(include.Import);
                }

                if (section.Code is { } code)
                {
                    output.Gap();
                    output.Append(code);
                    output.Gap();
                }

                if (section.Limit is not null)
                {
                    output.Text($".errorif * > {section.Limit}, \"The part {name} ends at $\" + toHexString(* - 1) + \", but its place in memory ends before $\" + toHexString({section.Limit}) + \".{(section.Code?.HasPassedThrough == true ? " KickStudio doesn't know the size of macros and imports in an ASM block, so put those outside the part." : string.Empty)}\"");
                }
            }
        }

        if (Any)
        {
            output.Text(".segment Default");
        }
    }

    /// <summary>Two bitmaps of a part that are at the same place, or null.</summary>
    public static (KsbInclude First, KsbInclude Second)? Overlap(IEnumerable<KsbInclude> together)
    {
        // The first range is the picture. The second is only its screen, which bitmaps can share.
        var bitmaps = together.Where(i => i.Reserved.Count > 0).ToList();
        for (var i = 0; i < bitmaps.Count; i++)
        {
            for (var j = i + 1; j < bitmaps.Count; j++)
            {
                if (bitmaps[i].Reserved[0].Start <= bitmaps[j].Reserved[0].End && bitmaps[j].Reserved[0].Start <= bitmaps[i].Reserved[0].End)
                {
                    return (bitmaps[i], bitmaps[j]);
                }
            }
        }

        return null;
    }
}
