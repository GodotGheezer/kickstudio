using System.Diagnostics;
using System.Globalization;

namespace KickStudio.Core.Tools;

/// <summary>Starts VICE with the binary monitor enabled, the label file loaded and the program autostarted.</summary>
public static class ViceLauncher
{
    public static IReadOnlyList<string> BuildArguments(string programPath, string? symbolsPath, int monitorPort, IEnumerable<string>? extraArguments = null)
    {
        // Profile arguments go first so that options like -default cannot undo the monitor settings.
        var args = new List<string>(extraArguments ?? []);
        args.AddRange(
        [
            "-binarymonitor",
            "-binarymonitoraddress", string.Create(CultureInfo.InvariantCulture, $"ip4://127.0.0.1:{monitorPort}"),
        ]);

        if (symbolsPath is not null && File.Exists(symbolsPath))
        {
            args.Add("-moncommands");
            args.Add(symbolsPath);
        }

        // A cartridge is attached and the machine resets into it; programs and disks are autostarted.
        args.Add(programPath.EndsWith(".crt", StringComparison.OrdinalIgnoreCase) ? "-cartcrt" : "-autostart");
        args.Add(programPath);
        return args;
    }

    public static Process Start(string vicePath, string programPath, string? symbolsPath, int monitorPort, IEnumerable<string>? extraArguments = null)
    {
        var startInfo = new ProcessStartInfo(vicePath)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(programPath) ?? Environment.CurrentDirectory,
        };
        foreach (var arg in BuildArguments(programPath, symbolsPath, monitorPort, extraArguments))
        {
            startInfo.ArgumentList.Add(arg);
        }

        return Process.Start(startInfo) ?? throw new InvalidOperationException("VICE did not start.");
    }
}
