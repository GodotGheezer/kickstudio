using KickStudio.Core.Build;
using KickStudio.Core.Tools;

namespace KickStudio.Core.Tests;

public class MemoryMapTests
{
    // Captured from Kick Assembler 5.25 -showmem.
    private const string RealOutput = """
        Output pass
        Writing prg file: /tmp/game.prg

        Memory Map
        ----------
        Default-segment:
          $0801-$080c Basic
          $080e-$080d Basic End
          $0810-$081b Main

        Writing Vice symbol file: /tmp/main.vs
        """;

    [Fact]
    public void ParsesRealShowmemOutput()
    {
        var blocks = MemoryMap.Parse(RealOutput);

        Assert.Equal(3, blocks.Count);
        Assert.Equal(new MemoryBlock("Default", 0x0801, 0x080c, "Basic", false), blocks[0]);
        Assert.True(blocks[1].IsEmpty);
        Assert.Equal(12, blocks[2].Size);
        Assert.Empty(MemoryMap.Check(blocks).Warnings);
    }

    [Fact]
    public void ParsesManualStyleVirtualBlocksAndSegments()
    {
        var blocks = MemoryMap.Parse("""
            Memory Map
            ----------*$0400-$05ff Data Tables 1
            *$0400-$064f Data Tables 2
            $1000-$1005 Program
            Code-segment:
            $0900-$0906 Main
            """);

        Assert.Equal(4, blocks.Count);
        Assert.True(blocks[0].IsVirtual);
        Assert.Equal("Data Tables 1", blocks[0].Name);
        Assert.Equal("Code", blocks[3].Segment);
    }

    [Fact]
    public void WarnsAboutOverlapsAndRomAreasButNotVirtualBlocks()
    {
        var blocks = new[]
        {
            new MemoryBlock("Default", 0x2000, 0x20ff, "Sprites", false),
            new MemoryBlock("Default", 0x2080, 0x21ff, "Charset", false),
            new MemoryBlock("Default", 0x2000, 0x2fff, "Scratch", true),
            new MemoryBlock("Default", 0xd000, 0xd010, "VIC copy", false),
        };

        var warnings = MemoryMap.Check(blocks).Warnings;

        Assert.Contains(warnings, w => w.Block.Name == "Sprites" && w.Message.Contains("Charset"));
        Assert.Contains(warnings, w => w.Block.Name == "VIC copy" && w.Message.Contains("I/O"));
        Assert.DoesNotContain(warnings, w => w.Block.Name == "Scratch");
    }

    [Fact]
    public void OverlaysAtTheSameAddressAreCountedNotWarnedAbout()
    {
        MemoryBlock[] blocks =
        [
            new("Level1", 0x4000, 0x4fff, "Rooms 1", false),
            new("Level2", 0x4000, 0x4fff, "Rooms 2", false),
        ];

        var check = MemoryMap.Check(blocks);

        Assert.Empty(check.Warnings);
        Assert.Empty(check.Overlapping);
        Assert.Equal("1 overlap between segments (normal for overlays)", check.OverlapSummary);
        Assert.Equal("3 overlaps between segments (normal for overlays)",
            MemoryMap.Check([.. blocks, new("Level3", 0x4000, 0x4fff, "Rooms 3", false)]).OverlapSummary);
    }

    [Fact]
    public void SegmentsInOneOutputAreWarnedAbout()
    {
        MemoryBlock[] blocks =
        [
            new("Code", 0x4000, 0x4fff, "Main", false),
            new("Pictures", 0x4800, 0x57ff, "Title", false),
            new("Level1", 0x4000, 0x4fff, "Rooms", false),
        ];

        var check = MemoryMap.Check(blocks, (a, b) => a != "Level1" && b != "Level1");

        var warning = Assert.Single(check.Warnings);
        Assert.Equal((blocks[0], "overlaps Pictures: Title ($4800-$57ff)"), (warning.Block, warning.Message));
        Assert.Equal([blocks[0], blocks[1]], check.Overlapping.OrderBy(b => b.Start));
        Assert.Equal(2, check.OverlapsBetweenSegments);
    }
}

public class JavaOptionsTests
{
    [Theory]
    [InlineData("java version \"1.8.0_391\"", 8)]
    [InlineData("openjdk version \"21.0.13.1\" 2026-11-17", 21)]
    [InlineData("openjdk version \"17\" 2021-09-14", 17)]
    [InlineData("garbage", null)]
    public void ParsesMajorVersion(string text, int? expected) =>
        Assert.Equal(expected, JavaOptions.ParseMajorVersion(text));

    [Fact]
    public void AddsSharedArchiveOnlyOnJava19AndNewer()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ks-cds-" + Guid.NewGuid().ToString("N"));
        Assert.DoesNotContain(JavaOptions.ForShortRuns(17, "KickAss.jar", dir), o => o.Contains("SharedArchive"));
        Assert.Contains("-XX:+AutoCreateSharedArchive", JavaOptions.ForShortRuns(21, "KickAss.jar", dir));
        Assert.Empty(JavaOptions.ForShortRuns(null, "KickAss.jar", dir));
    }
}
