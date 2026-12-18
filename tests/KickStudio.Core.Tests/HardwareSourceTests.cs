using System.Text.RegularExpressions;
using KickStudio.Core.Assets;
using KickStudio.Core.Projects;

namespace KickStudio.Core.Tests;

public sealed partial class HardwareSourceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kickstudio-hw-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Theory]
    [InlineData("VIC_SPRITE0_X", 0xd000)]
    [InlineData("VIC_SPRITE7_Y", 0xd00f)]
    [InlineData("VIC_SPRITES_X_MSB", 0xd010)]
    [InlineData("VIC_RASTER", 0xd012)]
    [InlineData("VIC_MEMORY", 0xd018)]
    [InlineData("VIC_IRQ_STATUS", 0xd019)]
    [InlineData("VIC_SPRITE_BG_COLLISION", 0xd01f)]
    [InlineData("VIC_BORDER_COLOR", 0xd020)]
    [InlineData("VIC_BG_COLOR3", 0xd024)]
    [InlineData("VIC_SPRITE_MC2", 0xd026)]
    [InlineData("VIC_SPRITE0_COLOR", 0xd027)]
    [InlineData("VIC_SPRITE7_COLOR", 0xd02e)]
    [InlineData("VIC_COLOR_RAM", 0xd800)]
    [InlineData("SID_V1_FREQ_LO", 0xd400)]
    [InlineData("SID_V1_SR", 0xd406)]
    [InlineData("SID_V2_FREQ_LO", 0xd407)]
    [InlineData("SID_V2_CONTROL", 0xd40b)]
    [InlineData("SID_V3_FREQ_LO", 0xd40e)]
    [InlineData("SID_V3_SR", 0xd414)]
    [InlineData("SID_CUTOFF_LO", 0xd415)]
    [InlineData("SID_VOLUME", 0xd418)]
    [InlineData("SID_V3_ENV", 0xd41c)]
    [InlineData("CIA1_PORT_A", 0xdc00)]
    [InlineData("CIA1_INTERRUPT", 0xdc0d)]
    [InlineData("CIA2_PORT_A", 0xdd00)]
    [InlineData("CIA2_CONTROL_B", 0xdd0f)]
    [InlineData("CPU_PORT", 0x01)]
    [InlineData("CPU_IRQ_VECTOR", 0xfffe)]
    [InlineData("KERNAL_IRQ_VECTOR", 0x0314)]
    [InlineData("KERNAL_IRQ", 0xea31)]
    [InlineData("KERNAL_IRQ_EXIT", 0xea81)]
    [InlineData("KERNAL_CINT", 0xff81)]
    [InlineData("KERNAL_SETLFS", 0xffba)]
    [InlineData("KERNAL_CHROUT", 0xffd2)]
    [InlineData("KERNAL_GETIN", 0xffe4)]
    [InlineData("KERNAL_PLOT", 0xfff0)]
    [InlineData("KERNAL_IOBASE", 0xfff3)]
    public void AddressesMatchTheC64(string name, int address)
    {
        Assert.Equal(address, HardwareSource.All.Single(l => l.Name == name).Address);
        var hex = address < 0x100 ? address.ToString("x2") : address.ToString("x4");
        Assert.Matches($@"(?m)^\.label {name} += \${hex}\b", HardwareSource.ToAssembly());
    }

    [Fact]
    public void NamesAreUniquePrefixedAndClearOfKickNames()
    {
        var names = HardwareSource.All.Select(l => l.Name).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.All(names, n => Assert.Matches("^(VIC|SID|CIA1|CIA2|CPU|KERNAL)_[A-Z0-9_]+$", n));
        Assert.Equal(16 + 23 + 8 + 1, HardwareSource.Groups[0].Labels.Count);
        Assert.Equal(29, HardwareSource.Groups[1].Labels.Count);
    }

    [Fact]
    public void EveryLineIsALabelCommentOrDirective()
    {
        var lines = HardwareSource.ToAssembly().Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToList();
        Assert.Contains("#importonce", lines);
        Assert.All(lines, l => Assert.True(l.StartsWith("//", StringComparison.Ordinal) || l == "#importonce" || LabelLine().IsMatch(l), l));
        Assert.Equal(HardwareSource.All.Count(), lines.Count(l => LabelLine().IsMatch(l)));
    }

    [Fact]
    public void BuildWritesHardwareAsmAndTheStarterImportsIt()
    {
        var project = KickProject.Create(_dir, "hw");

        AssetPipeline.Run(project);

        var path = Path.Combine(project.GeneratedDirectory, HardwareSource.FileName);
        Assert.Equal(HardwareSource.ToAssembly(), File.ReadAllText(path));
        Assert.DoesNotContain(HardwareSource.FileName, File.ReadAllText(Path.Combine(project.GeneratedDirectory, AssetPipeline.AssetsInclude)));
        var starter = File.ReadAllText(project.EntryPath);
        Assert.True(starter.IndexOf("#import \"hardware.asm\"", StringComparison.Ordinal) < starter.IndexOf("VIC_BORDER_COLOR", StringComparison.Ordinal));
    }

    [GeneratedRegex(@"^\.label [A-Z0-9_]+ += \$[0-9a-f]{2,4} *// .+$")]
    private static partial Regex LabelLine();
}
