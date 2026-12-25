using KickStudio.Core.Build;
using KickStudio.Core.Images;
using KickStudio.Core.Projects;
using KickStudio.Core.Tools;

namespace KickStudio.Core.Tests;

public sealed class ImageTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kickstudio-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private static byte[] Prg(int load, int size, byte fill = 0xea)
    {
        var prg = new byte[size + 2];
        prg[0] = (byte)load;
        prg[1] = (byte)(load >> 8);
        Array.Fill(prg, fill, 2, size);
        return prg;
    }

    /// <summary>Follows a file's sector chain and returns its bytes.</summary>
    private static byte[] ReadFile(byte[] d64, int track, int sector)
    {
        var data = new List<byte>();
        while (true)
        {
            var o = D64Image.Offset(track, sector);
            if (d64[o] == 0)
            {
                data.AddRange(d64.Skip(o + 2).Take(d64[o + 1] - 1));
                return [.. data];
            }

            data.AddRange(d64.Skip(o + 2).Take(254));
            (track, sector) = (d64[o], d64[o + 1]);
        }
    }

    [Fact]
    public void DiskImagesHoldFilesInOrder()
    {
        Assert.Equal(683, D64Image.TotalSectors);
        var disk = new D64Image("my game", "ks");
        var game = Prg(0x0801, 1000);
        var level = Prg(0x4000, 40000, 0x42);
        disk.AddFile("game", game);
        disk.AddFile("level 1", level);
        var d64 = disk.ToArray();
        Assert.Equal(174848, d64.Length);

        var bam = D64Image.Offset(18, 0);
        Assert.Equal("MY GAME", System.Text.Encoding.ASCII.GetString(d64, bam + 0x90, 7));
        Assert.Equal(0xa0, d64[bam + 0x97]);
        Assert.Equal((byte)'K', d64[bam + 0xa2]);

        var dir = D64Image.Offset(18, 1);
        Assert.Equal(0x82, d64[dir + 2]);
        Assert.Equal(17, d64[dir + 3]);
        Assert.Equal("GAME", System.Text.Encoding.ASCII.GetString(d64, dir + 5, 4));
        Assert.Equal(4, d64[dir + 30]); // 1002 bytes = 4 blocks
        Assert.Equal(game, ReadFile(d64, d64[dir + 3], d64[dir + 4]));
        Assert.Equal(158, d64[dir + 32 + 30]);
        Assert.Equal(level, ReadFile(d64, d64[dir + 32 + 3], d64[dir + 32 + 4]));

        // The BAM agrees with the blocks used: 664 - 4 - 158 free.
        var free = Enumerable.Range(1, 35).Where(t => t != 18).Sum(t => d64[bam + (t * 4)]);
        Assert.Equal(502, free);
        Assert.Equal(502, disk.FreeBlocks);
    }

    [Fact]
    public void ManyFilesGrowTheDirectory()
    {
        var disk = new D64Image("x", "01");
        for (var i = 0; i < 20; i++)
        {
            disk.AddFile($"f{i}", Prg(0x1000, 10));
        }

        var d64 = disk.ToArray();
        var first = D64Image.Offset(18, 1);
        Assert.Equal(18, d64[first]);
        Assert.Equal(4, d64[first + 1]); // directory interleave 3
        var second = D64Image.Offset(18, 4);
        Assert.Equal(18, d64[second]);
        var third = D64Image.Offset(18, d64[second + 1]);
        Assert.Equal(0, d64[third]);
        Assert.Equal(0xff, d64[third + 1]);
    }

    [Fact]
    public void FullDisksSayHowBigTheFileIs()
    {
        var disk = new D64Image("x", "01");
        var ex = Assert.Throws<InvalidOperationException>(() => disk.AddFile("huge", new byte[200 * 1024]));
        Assert.Contains("664 are free", ex.Message);
    }

    [Theory]
    [InlineData(CartridgeType.Normal8K, 0, 0, 1)]
    [InlineData(CartridgeType.Normal16K, 0, 0, 0)]
    [InlineData(CartridgeType.Ultimax, 0, 1, 0)]
    [InlineData(CartridgeType.Ocean, 5, 0, 0)]
    [InlineData(CartridgeType.MagicDesk, 19, 0, 1)]
    [InlineData(CartridgeType.EasyFlash, 32, 1, 0)]
    public void CartridgeHeadersMatchVice(CartridgeType type, int id, int exrom, int game)
    {
        var crt = type == CartridgeType.Ultimax
            ? CartridgeImage.FromProgram(type, Prg(0xe000, 0x2000), "test")
            : CartridgeImage.FromProgram(type, Prg(0x8000, 100), "test");
        Assert.Equal("C64 CARTRIDGE   ", System.Text.Encoding.ASCII.GetString(crt, 0, 16));
        Assert.Equal(0x40, crt[0x13]);
        Assert.Equal(1, crt[0x14]);
        Assert.Equal(id, (crt[0x16] << 8) | crt[0x17]);
        Assert.Equal(exrom, crt[0x18]);
        Assert.Equal(game, crt[0x19]);
        Assert.Equal("TEST", System.Text.Encoding.ASCII.GetString(crt, 0x20, 4));
        Assert.Equal("CHIP", System.Text.Encoding.ASCII.GetString(crt, 0x40, 4));
    }

    [Fact]
    public void BankedCartridgesSplitTheProgramIntoBanks()
    {
        var prg = Prg(0x8000, 0x2000 + 10);
        prg[2 + 0x2000] = 0x77; // first byte of bank 1
        var crt = CartridgeImage.FromProgram(CartridgeType.MagicDesk, prg, "md");

        // Padded to 32K: four CHIP packets of 8K, all at $8000.
        Assert.Equal(0x40 + (4 * (0x10 + 0x2000)), crt.Length);
        var second = 0x40 + 0x2010;
        Assert.Equal(1, crt[second + 0x0b]); // bank number
        Assert.Equal(0x80, crt[second + 0x0c]); // load address high byte
        Assert.Equal(0x77, crt[second + 0x10]);
        Assert.Equal(0xff, crt[second + 0x11 + 9]); // padding is $ff like an erased ROM
    }

    [Fact]
    public void Ocean256KPutsTheSecondHalfAtA000()
    {
        var crt = CartridgeImage.FromBinary(CartridgeType.Ocean, new byte[200 * 1024], "ocean");
        var chip16 = 0x40 + (16 * 0x2010);
        Assert.Equal(16, crt[chip16 + 0x0b]);
        Assert.Equal(0xa0, crt[chip16 + 0x0c]);
    }

    [Fact]
    public void CartridgeProgramsMustStartAtTheRightAddress()
    {
        var ex = Assert.Throws<InvalidDataException>(() => CartridgeImage.FromProgram(CartridgeType.Normal8K, Prg(0x0801, 100), "x"));
        Assert.Contains("$8000", ex.Message);
        Assert.Throws<InvalidDataException>(() => CartridgeImage.FromProgram(CartridgeType.Normal8K, Prg(0x8000, 0x2001), "x"));
    }

    [Fact]
    public void PackagerWritesTheImageVicesStarts()
    {
        var project = KickProject.Create(_dir, "demo");
        Directory.CreateDirectory(project.OutputDirectory);
        File.WriteAllBytes(project.ProgramPath, Prg(0x0801, 300));
        File.WriteAllBytes(Path.Combine(_dir, "music.prg"), Prg(0x1000, 50));

        project.Manifest.Target.Format = OutputFormat.D64;
        project.Manifest.Target.DiskFiles = ["music.prg"];
        Assert.Empty(OutputPackager.Package(project));
        Assert.Equal(project.DiskImagePath, project.RunImagePath);
        Assert.Equal(174848, new FileInfo(project.DiskImagePath).Length);

        project.Manifest.Target.DiskFiles = ["missing.prg"];
        var missing = Assert.Single(OutputPackager.Package(project)).Message;
        Assert.StartsWith("demo.d64 was not updated. ", missing);
        Assert.Contains("missing.prg", missing);

        project.Manifest.Target.Format = OutputFormat.Crt;
        var problem = Assert.Single(OutputPackager.Package(project));
        Assert.StartsWith("demo.crt was not updated. ", problem.Message);
        Assert.Contains("must start at $8000", problem.Message);
        Assert.Equal(DiagnosticSeverity.Error, problem.Severity);

        File.WriteAllBytes(project.ProgramPath, Prg(0x8000, 300));
        Assert.Empty(OutputPackager.Package(project));
        Assert.Equal(0x40 + 0x2010, new FileInfo(project.CartridgePath).Length);

        // A fresh raw .bin written by the program wins over the .prg.
        project.Manifest.Target.Cartridge = CartridgeType.MagicDesk;
        File.WriteAllBytes(project.CartridgeBinaryPath, new byte[128 * 1024]);
        Assert.Empty(OutputPackager.Package(project));
        Assert.Equal(0x40 + (16 * 0x2010), new FileInfo(project.CartridgePath).Length);
        File.SetLastWriteTimeUtc(project.CartridgeBinaryPath, DateTime.UtcNow.AddMinutes(-5));
        Assert.Null(OutputPackager.RawImage(project));
    }

    [Theory]
    [InlineData(OutputFormat.D64, 0x0801, "demo.d64")]
    [InlineData(OutputFormat.Crt, 0x8000, "demo.crt")]
    public void PackagerSaysWhenTheImageIsInUse(OutputFormat format, int address, string image)
    {
        var project = KickProject.Create(_dir, "demo");
        project.Manifest.Target.Format = format;
        Directory.CreateDirectory(project.OutputDirectory);
        File.WriteAllBytes(project.ProgramPath, Prg(address, 300));
        File.WriteAllText(project.RunImagePath, "old");

        using (new FileStream(project.RunImagePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var problem = Assert.Single(OutputPackager.Package(project, TimeSpan.FromMilliseconds(250)));
            Assert.Equal(DiagnosticSeverity.Error, problem.Severity);
            Assert.StartsWith(image + " was not updated. ", problem.Message);
            Assert.Contains("Close the program that has it open", problem.Message);
        }

        Assert.Equal("old", File.ReadAllText(project.RunImagePath));
    }

    [Fact]
    public async Task PackagerWaitsForAnImageThatIsBrieflyInUse()
    {
        var project = KickProject.Create(_dir, "demo");
        project.Manifest.Target.Format = OutputFormat.D64;
        Directory.CreateDirectory(project.OutputDirectory);
        File.WriteAllBytes(project.ProgramPath, Prg(0x0801, 300));
        File.WriteAllText(project.DiskImagePath, "old");

        Task<IReadOnlyList<Diagnostic>> packaging;
        await using (new FileStream(project.DiskImagePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            packaging = Task.Run(() => OutputPackager.Package(project, TimeSpan.FromSeconds(30)), TestContext.Current.CancellationToken);
            await Task.Delay(300, TestContext.Current.CancellationToken);
            Assert.False(packaging.IsCompleted);
        }

        Assert.Empty(await packaging);
        Assert.Equal(174848, new FileInfo(project.DiskImagePath).Length);
    }

    [Fact]
    public async Task ClosingViceWaitsUntilItHasExited()
    {
        // Any long-running program stands in for VICE.
        var info = OperatingSystem.IsWindows()
            ? new System.Diagnostics.ProcessStartInfo("ping", "-n 60 127.0.0.1") { CreateNoWindow = true }
            : new System.Diagnostics.ProcessStartInfo("sleep", "60");
        using var process = System.Diagnostics.Process.Start(info)!;

        await ViceLauncher.CloseAsync(process);
        Assert.True(process.HasExited);
        await ViceLauncher.CloseAsync(process);
    }

    [Fact]
    public void ProgramsMissingFromTheDiskFilesListAreWarnings()
    {
        var project = KickProject.Create(_dir, "demo");
        Directory.CreateDirectory(Path.Combine(project.OutputDirectory, "levels"));
        foreach (var name in new[] { "demo.prg", "level1.prg", "levels/two.prg", "old.prg" })
        {
            File.WriteAllBytes(Path.Combine(project.OutputDirectory, name), Prg(0x4000, 10));
        }

        const string output = "Output pass\r\nWriting prg file: level1.prg\r\nWriting prg file: levels/two.prg\r\nWriting prg file: demo.prg\r\nWriting prg file: gone.prg\r\n";
        Assert.Empty(DiskFileCheck.Check(project, output, null));

        project.Manifest.Target.Format = OutputFormat.D64;
        var warnings = DiskFileCheck.Check(project, output, null);
        Assert.Equal(["build/level1.prg", "build/levels/two.prg"], warnings.Select(w => w.MissingDiskFile));
        Assert.All(warnings, w => Assert.Equal(DiagnosticSeverity.Warning, w.Severity));

        // The active profile's own output type decides, not the project's.
        project.Manifest.GetActiveProfile().Format = OutputFormat.Prg;
        Assert.Empty(DiskFileCheck.Check(project, output, null));
        project.Manifest.Target.Format = OutputFormat.Prg;
        project.Manifest.GetActiveProfile().Format = OutputFormat.D64;
        Assert.Equal(2, DiskFileCheck.Check(project, output, null).Count);

        project.Manifest.Target.DiskFiles = [" build/level1.prg", warnings[1].MissingDiskFile!];
        Assert.Empty(DiskFileCheck.Check(project, output, null));
    }

    [Fact]
    public void SwitchingProfileSwitchesTheOutputType()
    {
        var project = KickProject.Create(_dir, "demo");
        project.Manifest.Target.Cartridge = CartridgeType.Normal16K;
        project.Manifest.Profiles["Disk"] = new BuildProfile { Format = OutputFormat.D64 };
        project.Manifest.Profiles["Cartridge"] = new BuildProfile { Format = OutputFormat.Crt };
        project.Manifest.Profiles["Ultimax"] = new BuildProfile { Format = OutputFormat.Crt, Cartridge = CartridgeType.Ultimax };
        project.Save();
        project = KickProject.Load(_dir);
        Directory.CreateDirectory(project.OutputDirectory);
        File.WriteAllBytes(project.ProgramPath, Prg(0x8000, 300));

        Assert.Equal(project.ProgramPath, project.RunImagePath);
        Assert.Empty(OutputPackager.Package(project));
        Assert.False(File.Exists(project.DiskImagePath) || File.Exists(project.CartridgePath));

        project.Manifest.ActiveProfile = "Disk";
        Assert.Equal(project.DiskImagePath, project.RunImagePath);
        Assert.Empty(OutputPackager.Package(project));
        Assert.Equal(174848, new FileInfo(project.DiskImagePath).Length);
        Assert.False(File.Exists(project.CartridgePath));

        project.Manifest.ActiveProfile = "Cartridge";
        Assert.Equal(project.CartridgePath, project.RunImagePath);
        Assert.Empty(OutputPackager.Package(project));
        Assert.Equal(0, File.ReadAllBytes(project.CartridgePath)[0x18]); // EXROM low: the project's 16K type.

        project.Manifest.ActiveProfile = "Ultimax";
        Assert.Empty(OutputPackager.Package(project));
        Assert.Equal(1, File.ReadAllBytes(project.CartridgePath)[0x18]); // EXROM high: the profile's own type.

        // A profile without its own type follows the project's, and says nothing about it in the file.
        project.Manifest.ActiveProfile = "Release";
        project.Manifest.Target.Format = OutputFormat.D64;
        Assert.Equal(project.DiskImagePath, project.RunImagePath);
        Assert.DoesNotContain("format\"", new ProjectManifest { Target = null! }.ToJson());
    }

    [Fact]
    public void TargetSettingsBecomeViceArguments()
    {
        var target = new TargetSettings { Machine = "ntsc-c64c", Sid = "6581", ReuSizeKb = 512 };
        Assert.Equal(["-model", "c64cntsc", "-sidenginemodel", "256", "-reu", "-reusize", "512"], target.ViceArguments());
        Assert.Empty(new TargetSettings().ViceArguments());

        var manifest = new ProjectManifest { Target = target };
        manifest.GetActiveProfile().ViceArguments.Add("-warp");
        Assert.Equal("-warp", manifest.ViceRunArguments()[^1]);

        var args = ViceLauncher.BuildArguments("game.crt", null, 6502);
        Assert.Equal(["-cartcrt", "game.crt"], args.TakeLast(2));
        Assert.Equal(["-autostart", "game.d64"], ViceLauncher.BuildArguments("game.d64", null, 6502).TakeLast(2));
    }

    [Fact]
    public void TargetAndKickArgumentsRoundTripThroughTheManifest()
    {
        var manifest = new ProjectManifest();
        manifest.Target.Format = OutputFormat.Crt;
        manifest.Target.Cartridge = CartridgeType.EasyFlash;
        manifest.Target.ReuSizeKb = 2048;
        manifest.Profiles["Debug"].KickArguments = ["-bytedumpfile", "dump.txt"];
        var json = manifest.ToJson();
        Assert.Contains("\"easyFlash\"", json);
        var back = ProjectManifest.FromJson(json);
        Assert.Equal(CartridgeType.EasyFlash, back.Target.Cartridge);
        Assert.Equal(2048, back.Target.ReuSizeKb);
        Assert.Equal(["-bytedumpfile", "dump.txt"], back.Profiles["Debug"].KickArguments);

        // Old project files without the new settings still load, and odd values are tidied.
        var old = ProjectManifest.FromJson("{ \"name\": \"x\", \"profiles\": { \"Debug\": { \"defines\": [\"DEBUG\"] } } }");
        Assert.Equal(OutputFormat.Prg, old.Target.Format);
        Assert.Empty(old.Profiles["Debug"].KickArguments);
        Assert.Equal(0, ProjectManifest.FromJson("{ \"target\": { \"reuSizeKb\": 300, \"machine\": \"zx81\" } }").Target.ReuSizeKb);
    }

    [Fact]
    public void KickArgumentsArePassedOn()
    {
        var project = KickProject.Create(_dir, "demo");
        project.Manifest.GetActiveProfile().KickArguments = ["-bytedump"];
        Assert.Contains("-bytedump", KickAssemblerCommand.BuildArguments(project, BuildMode.Full));
    }

    [Theory]
    [InlineData("-warp -reu", new[] { "-warp", "-reu" })]
    [InlineData("  -moncommands \"my labels.vs\"  ", new[] { "-moncommands", "my labels.vs" })]
    [InlineData("", new string[0])]
    public void CommandLinesSplitAndJoin(string text, string[] expected)
    {
        Assert.Equal(expected, CommandLine.Split(text));
        Assert.Equal(expected, CommandLine.Split(CommandLine.Join(expected)));
    }
}
