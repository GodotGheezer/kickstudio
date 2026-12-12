using System.IO.Compression;
using System.Security.Cryptography;
using KickStudio.Core.Tools;

namespace KickStudio.Core.Tests;

public sealed class ToolsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("kickstudio-tools-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void ViceArgumentsPutProfileFirstAndAutostartLast()
    {
        var symbols = Path.Combine(_dir, "game.vs");
        File.WriteAllText(symbols, "al C:0810 .start");
        var args = ViceLauncher.BuildArguments("game.prg", symbols, 6510, ["-silent"]);

        Assert.Equal("-silent", args[0]);
        Assert.Equal("-binarymonitor", args[1]);
        Assert.Equal("ip4://127.0.0.1:6510", args[3]);
        Assert.Contains("-moncommands", args);
        Assert.Equal(["-autostart", "game.prg"], args.TakeLast(2));
    }

    [Fact]
    public void ViceArgumentsSkipMissingSymbolFile()
    {
        var args = ViceLauncher.BuildArguments("game.prg", Path.Combine(_dir, "none.vs"), 6502);
        Assert.DoesNotContain("-moncommands", args);
    }

    [Fact]
    public void ViceLocatorPrefersConfiguredPathThenDownloadedCopy()
    {
        var configured = Path.Combine(_dir, "my-x64sc");
        File.WriteAllText(configured, string.Empty);
        Assert.Equal(configured, ViceLocator.Find(configured, _dir, pathVariable: string.Empty));

        var exe = ExecutableSearch.ExecutableName("x64sc");
        var downloaded = Path.Combine(_dir, "vice", "GTK3VICE-3.10-win64", "bin", exe);
        Directory.CreateDirectory(Path.GetDirectoryName(downloaded)!);
        File.WriteAllText(downloaded, string.Empty);
        Assert.Equal(downloaded, ViceLocator.Find(null, _dir, pathVariable: string.Empty));
    }

    [Fact]
    public void ViceLocatorSearchesPath()
    {
        var bin = Path.Combine(_dir, "bin");
        Directory.CreateDirectory(bin);
        var exe = Path.Combine(bin, ExecutableSearch.ExecutableName("x64sc"));
        File.WriteAllText(exe, string.Empty);
        Assert.Equal(exe, ViceLocator.Find(null, Path.Combine(_dir, "data"), pathVariable: bin));
    }

    [Fact]
    public void InstallVerifiesChecksumAndExtracts()
    {
        var zip = MakeViceZip("TESTVICE", out var sha);
        var release = new ViceRelease("test", new Uri("https://example.invalid/vice.zip"), sha, "TESTVICE");
        var exe = ViceDownloader.Install(zip, Path.Combine(_dir, "vice"), release);

        Assert.True(File.Exists(exe));
        Assert.False(File.Exists(zip));
    }

    [Fact]
    public void InstallRejectsWrongChecksum()
    {
        var zip = MakeViceZip("TESTVICE", out _);
        var release = new ViceRelease("test", new Uri("https://example.invalid/vice.zip"), new string('0', 64), "TESTVICE");

        Assert.Throws<InvalidDataException>(() => ViceDownloader.Install(zip, Path.Combine(_dir, "vice"), release));
        Assert.False(File.Exists(zip));
    }

    private string MakeViceZip(string folder, out string sha256)
    {
        var zipPath = Path.Combine(_dir, "vice.zip.part");
        using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            using var writer = new StreamWriter(archive.CreateEntry($"{folder}/bin/x64sc.exe").Open());
            writer.Write("fake");
        }

        using var stream = File.OpenRead(zipPath);
        sha256 = Convert.ToHexStringLower(SHA256.HashData(stream));
        return zipPath;
    }
}
