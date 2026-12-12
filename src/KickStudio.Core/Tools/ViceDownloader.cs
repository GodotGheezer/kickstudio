using System.IO.Compression;
using System.Security.Cryptography;

namespace KickStudio.Core.Tools;

/// <summary>A pinned official VICE build that KickStudio can download on first run.</summary>
public sealed record ViceRelease(string Version, Uri DownloadUrl, string Sha256, string ZipFolder);

/// <summary>
/// Downloads the official Windows VICE build from the VICE project's SourceForge releases,
/// checks its SHA-256 and unpacks it into the KickStudio data folder.
/// </summary>
public sealed class ViceDownloader
{
    public static readonly ViceRelease WindowsRelease = new(
        "3.10",
        new Uri("https://sourceforge.net/projects/vice-emu/files/releases/binaries/windows/GTK3VICE-3.10-win64.zip/download"),
        "beb3791d90e98f7e012c0028f26fbaa6545c8fce676f852a67f8ad893dee9d08",
        "GTK3VICE-3.10-win64");

    private readonly HttpClient _http;

    public ViceDownloader(HttpClient http) => _http = http;

    /// <summary>Downloads are only offered where VICE publishes a ready-to-run zip.</summary>
    public static bool IsSupportedPlatform => OperatingSystem.IsWindows();

    /// <returns>The path to x64sc.exe.</returns>
    public async Task<string> DownloadAsync(
        string dataDirectory,
        IProgress<double>? progress = null,
        ViceRelease? release = null,
        CancellationToken cancellationToken = default)
    {
        release ??= WindowsRelease;
        var viceRoot = Path.Combine(dataDirectory, "vice");
        Directory.CreateDirectory(viceRoot);
        var zipPath = Path.Combine(viceRoot, release.ZipFolder + ".zip.part");

        using (var response = await _http.GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
        {
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength;
            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using var target = File.Create(zipPath);
            var buffer = new byte[81920];
            long readTotal = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                readTotal += read;
                if (total is > 0)
                {
                    progress?.Report((double)readTotal / total.Value);
                }
            }
        }

        return Install(zipPath, viceRoot, release);
    }

    /// <summary>Verifies and unpacks a downloaded zip. Separate from the download so it can be tested offline.</summary>
    public static string Install(string zipPath, string viceRoot, ViceRelease release)
    {
        try
        {
            string actual;
            using (var stream = File.OpenRead(zipPath))
            {
                actual = Convert.ToHexStringLower(SHA256.HashData(stream));
            }

            if (!string.Equals(actual, release.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"The VICE download failed its checksum (expected {release.Sha256}, got {actual}).");
            }

            var destination = Path.Combine(viceRoot, release.ZipFolder);
            if (Directory.Exists(destination))
            {
                Directory.Delete(destination, recursive: true);
            }

            ZipFile.ExtractToDirectory(zipPath, viceRoot, overwriteFiles: true);
            var exe = Path.Combine(destination, "bin", "x64sc.exe");
            if (!File.Exists(exe))
            {
                throw new FileNotFoundException("x64sc.exe was not found in the VICE download.", exe);
            }

            return exe;
        }
        finally
        {
            File.Delete(zipPath);
        }
    }
}
