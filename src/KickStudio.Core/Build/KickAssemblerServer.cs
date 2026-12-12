using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace KickStudio.Core.Build;

/// <summary>
/// A long-running JVM that assembles through Kick Assembler's <c>main2</c> entry point, so builds
/// skip JVM start-up (about 190 ms down to about 55 ms for a small program). See
/// Resources/KickStudioBuildServer.java for the protocol.
/// </summary>
public sealed class KickAssemblerServer : IDisposable
{
    private const string ResourceName = "KickStudioBuildServer.class";
    private readonly Process _process;
    private readonly Stream _stdout;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private bool _broken;

    private KickAssemblerServer(Process process)
    {
        _process = process;
        _stdout = process.StandardOutput.BaseStream;
    }

    public bool IsAlive => !_broken && !_process.HasExited;

    /// <summary>Starts the server, or returns null if it does not come up (the caller then runs Kick per build).</summary>
    public static async Task<KickAssemblerServer?> TryStartAsync(
        string javaPath,
        string kickAssJarPath,
        IReadOnlyList<string> jvmOptions,
        string dataDirectory,
        CancellationToken cancellationToken = default)
    {
        string classDirectory;
        try
        {
            classDirectory = ExtractServerClass(dataDirectory);
        }
        catch (IOException)
        {
            return null;
        }

        var startInfo = new ProcessStartInfo(javaPath)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(kickAssJarPath) ?? Environment.CurrentDirectory,
            StandardInputEncoding = new UTF8Encoding(false),
        };
        foreach (var option in jvmOptions)
        {
            startInfo.ArgumentList.Add(option);
        }

        startInfo.ArgumentList.Add("-cp");
        startInfo.ArgumentList.Add(classDirectory);
        startInfo.ArgumentList.Add("KickStudioBuildServer");
        startInfo.ArgumentList.Add(kickAssJarPath);

        Process? process = null;
        try
        {
            process = Process.Start(startInfo);
            if (process is null)
            {
                return null;
            }

            process.ErrorDataReceived += (_, _) => { };
            process.BeginErrorReadLine();
            var server = new KickAssemblerServer(process);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            var ready = await server.ReadLineAsync(timeout.Token).ConfigureAwait(false);
            if (ready == "@@KS-READY")
            {
                return server;
            }

            server.Dispose();
            return null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or OperationCanceledException)
        {
            try
            {
                process?.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // Already gone.
            }

            process?.Dispose();
            return null;
        }
    }

    /// <summary>Runs one assemble. Throws <see cref="IOException"/> if the server has died.</summary>
    public async Task<(int ExitCode, string Output)> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!IsAlive)
            {
                throw new IOException("The Kick Assembler build server is not running.");
            }

            var request = new StringBuilder();
            request.Append(arguments.Count.ToString(CultureInfo.InvariantCulture)).Append('\n');
            foreach (var arg in arguments)
            {
                if (arg.Contains('\n') || arg.Contains('\r'))
                {
                    throw new ArgumentException("Arguments cannot contain line breaks.", nameof(arguments));
                }

                request.Append(arg).Append('\n');
            }

            try
            {
                await _process.StandardInput.WriteAsync(request.ToString().AsMemory(), cancellationToken).ConfigureAwait(false);
                await _process.StandardInput.FlushAsync(cancellationToken).ConfigureAwait(false);

                var header = await ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (header is null || !header.StartsWith("@@KS-OUTPUT ", StringComparison.Ordinal))
                {
                    throw new IOException($"Unexpected reply from the build server: {header}");
                }

                var length = int.Parse(header["@@KS-OUTPUT ".Length..], CultureInfo.InvariantCulture);
                var buffer = new byte[length];
                await _stdout.ReadExactlyAsync(buffer, cancellationToken).ConfigureAwait(false);
                await ReadLineAsync(cancellationToken).ConfigureAwait(false); // newline after the output
                var exitLine = await ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (exitLine is null || !exitLine.StartsWith("@@KS-EXIT ", StringComparison.Ordinal))
                {
                    throw new IOException($"Unexpected reply from the build server: {exitLine}");
                }

                var exit = int.Parse(exitLine["@@KS-EXIT ".Length..], CultureInfo.InvariantCulture);
                return (exit, Encoding.UTF8.GetString(buffer));
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or FormatException or EndOfStreamException)
            {
                // A half-read reply leaves the stream out of step, so this server cannot be reused.
                _broken = true;
                throw new IOException("The Kick Assembler build server stopped responding.", ex);
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Reads one line from the raw stdout stream (so the byte-counted output block stays aligned).</summary>
    private async Task<string?> ReadLineAsync(CancellationToken cancellationToken)
    {
        var bytes = new List<byte>();
        var one = new byte[1];
        while (true)
        {
            var read = await _stdout.ReadAsync(one, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return bytes.Count == 0 ? null : Encoding.UTF8.GetString(bytes.ToArray());
            }

            if (one[0] == (byte)'\n')
            {
                return Encoding.UTF8.GetString(bytes.ToArray()).TrimEnd('\r');
            }

            bytes.Add(one[0]);
        }
    }

    private static string ExtractServerClass(string dataDirectory)
    {
        using var resource = typeof(KickAssemblerServer).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new IOException("The build server class is missing from KickStudio.Core.");
        using var memory = new MemoryStream();
        resource.CopyTo(memory);
        var bytes = memory.ToArray();
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes))[..12];
        var directory = Path.Combine(dataDirectory, "buildserver", hash);
        var path = Path.Combine(directory, ResourceName);
        if (!File.Exists(path))
        {
            Directory.CreateDirectory(directory);
            var temp = path + ".tmp";
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, overwrite: true);
        }

        return directory;
    }

    public void Dispose()
    {
        _broken = true;
        try
        {
            _process.StandardInput.Close();
            if (!_process.WaitForExit(2000))
            {
                _process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            // Already gone.
        }

        _process.Dispose();
        _lock.Dispose();
    }
}
