using System.Globalization;

namespace KickStudio.Core.Projects;

/// <summary>What a build produces.</summary>
public enum OutputFormat
{
    /// <summary>The .prg Kick Assembler writes.</summary>
    Prg,

    /// <summary>A 1541 disk image with the program first, so VICE autostarts it from disk.</summary>
    D64,

    /// <summary>A cartridge image.</summary>
    Crt,
}

/// <summary>Cartridge hardware for <see cref="OutputFormat.Crt"/>.</summary>
public enum CartridgeType
{
    /// <summary>8K at $8000 (ROML), the classic game cartridge.</summary>
    Normal8K,

    /// <summary>16K at $8000-$bfff (ROML and ROMH).</summary>
    Normal16K,

    /// <summary>Ultimax: 8K at $e000 (with an optional 8K at $8000). The cartridge owns the vectors.</summary>
    Ultimax,

    /// <summary>Ocean type 1: 8K banks at $8000, bank number written to $de00.</summary>
    Ocean,

    /// <summary>Magic Desk: 8K banks at $8000, bank number written to $de00 (bit 7 turns the cartridge off).</summary>
    MagicDesk,

    /// <summary>EasyFlash: 16K banks (ROML $8000 and ROMH $a000/$e000), bank number written to $de00.</summary>
    EasyFlash,
}

/// <summary>A C64 model VICE can emulate.</summary>
public sealed record MachineModel(string Id, string Name, string ViceModel);

/// <summary>Output and machine settings of a project.</summary>
public sealed class TargetSettings
{
    public static readonly IReadOnlyList<MachineModel> Machines =
    [
        new("pal", "C64 PAL (6581 SID)", "c64"),
        new("pal-c64c", "C64C PAL (8580 SID)", "c64c"),
        new("pal-old", "Old C64 PAL", "c64old"),
        new("ntsc", "C64 NTSC (6581 SID)", "c64ntsc"),
        new("ntsc-c64c", "C64C NTSC (8580 SID)", "c64cntsc"),
        new("ntsc-old", "Old C64 NTSC (64 cycles a line)", "c64oldntsc"),
        new("drean", "Drean (PAL-N)", "drean"),
    ];

    /// <summary>REU sizes VICE supports, in KB (0 = no REU).</summary>
    public static readonly IReadOnlyList<int> ReuSizes = [0, 128, 256, 512, 1024, 2048, 4096, 8192, 16384];

    public OutputFormat Format { get; set; } = OutputFormat.Prg;

    /// <summary>Disk name in the directory header (up to 16 characters). Empty uses the project name.</summary>
    public string DiskName { get; set; } = string.Empty;

    /// <summary>Two-character disk ID.</summary>
    public string DiskId { get; set; } = "ks";

    /// <summary>Extra files (relative to the project folder) written to the disk after the program, as PRG files.</summary>
    public List<string> DiskFiles { get; set; } = [];

    public CartridgeType Cartridge { get; set; } = CartridgeType.Normal8K;

    /// <summary>Name stored in the cartridge header. Empty uses the project name.</summary>
    public string CartridgeName { get; set; } = string.Empty;

    /// <summary>One of <see cref="Machines"/>' ids. Empty leaves VICE's own setting alone.</summary>
    public string Machine { get; set; } = string.Empty;

    /// <summary>"6581", "8580", or empty for the machine's own SID.</summary>
    public string Sid { get; set; } = string.Empty;

    /// <summary>RAM Expansion Unit size in KB, 0 for none.</summary>
    public int ReuSizeKb { get; set; }

    public void Normalize()
    {
        DiskName ??= string.Empty;
        DiskId = string.IsNullOrEmpty(DiskId) ? "ks" : DiskId;
        DiskFiles ??= [];
        CartridgeName ??= string.Empty;
        Machine = Machines.Any(m => m.Id == Machine) ? Machine : string.Empty;
        Sid = Sid is "6581" or "8580" ? Sid : string.Empty;
        ReuSizeKb = ReuSizes.Contains(ReuSizeKb) ? ReuSizeKb : 0;
    }

    /// <summary>VICE arguments for the machine, SID and REU (profile arguments come after and can override them).</summary>
    public IReadOnlyList<string> ViceArguments()
    {
        var args = new List<string>();
        if (Machines.FirstOrDefault(m => m.Id == Machine) is { } machine)
        {
            args.Add("-model");
            args.Add(machine.ViceModel);
        }

        if (Sid.Length > 0)
        {
            // reSID engine (1) with the model in the low byte: 0 = 6581, 1 = 8580.
            args.Add("-sidenginemodel");
            args.Add(Sid == "8580" ? "257" : "256");
        }

        if (ReuSizeKb > 0)
        {
            args.Add("-reu");
            args.Add("-reusize");
            args.Add(ReuSizeKb.ToString(CultureInfo.InvariantCulture));
        }

        return args;
    }
}
