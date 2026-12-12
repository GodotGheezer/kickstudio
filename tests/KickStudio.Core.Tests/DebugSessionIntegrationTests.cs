using System.Net;
using System.Net.Sockets;
using KickStudio.Core.Build;
using KickStudio.Core.Debugging;
using KickStudio.Core.Projects;
using KickStudio.Core.Tools;

namespace KickStudio.Core.Tests;

/// <summary>
/// Debugs a real program in a real VICE. Needs KICKASS_JAR and VICE_PATH (x64sc, or on Linux a script
/// that runs it under xvfb-run); skipped otherwise.
/// </summary>
public sealed class DebugSessionIntegrationTests : IDisposable
{
    private const string Program = """
        BasicUpstart2(start)
        *=$0810 "Main"
        start:
            lda #2
            sta $d020
        .break
            jsr sub
            inc $d021
        loop:
            jmp loop
        sub:
            ldx #5
        !:  dex
            bne !-
            rts
        """;

    private readonly string _dir = Directory.CreateTempSubdirectory("kickstudio-dbg-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
            // VICE may still hold a file for a moment.
        }
    }

    [Fact]
    public async Task BreaksStepsAndReadsMemory()
    {
        var jar = Environment.GetEnvironmentVariable("KICKASS_JAR");
        var vice = Environment.GetEnvironmentVariable("VICE_PATH");
        var java = JavaLocator.Find();
        Assert.SkipWhen(string.IsNullOrEmpty(jar) || string.IsNullOrEmpty(vice) || java is null, "Set KICKASS_JAR and VICE_PATH to run the VICE debugger test.");
        var ct = TestContext.Current.CancellationToken;

        var project = KickProject.Create(_dir, "dbg");
        File.WriteAllText(project.EntryPath, Program);
        var build = await new KickAssemblerRunner(java!, jar!).BuildAsync(project, cancellationToken: ct);
        Assert.True(build.Success, build.Output);
        ViceSymbols.WriteLabelsOnly(project.ViceSymbolsPath, project.DebugLabelsPath);
        var info = DebugInfo.Load(project.DebugDumpPath);

        var port = FreePort();
        using var process = ViceLauncher.Start(vice!, project.ProgramPath, project.DebugLabelsPath, port, ["-default", "-warp", "-sounddev", "dummy"]);
        try
        {
            await DebugAsync(project, info, port, process, ct);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
    }

    private static async Task DebugAsync(KickProject project, DebugInfo info, int port, System.Diagnostics.Process process, CancellationToken ct)
    {
        var pauses = System.Threading.Channels.Channel.CreateUnbounded<PauseInfo>();
        await using var session = await DebugSession.AttachAsync(port, info, [new SourceLocation(project.EntryPath, 10)], process, cancellationToken: ct);
        session.Paused += p => pauses.Writer.TryWrite(p);

        async Task<PauseInfo> NextPause() => await pauses.Reader.ReadAsync(ct).AsTask().WaitAsync(TimeSpan.FromSeconds(30), ct);

        try
        {
            var first = await NextPause();
            Assert.Equal(PauseReason.Breakpoint, first.Reason);
            Assert.Equal(new SourceLocation(project.EntryPath, 7), first.Location);
            Assert.Equal(2, first.Cpu.A);

            await session.StepIntoAsync(ct);
            var inSub = await NextPause();
            Assert.Equal(12, inSub.Location?.Line);

            await session.StepOutAsync(ct);
            var back = await NextPause();
            Assert.Equal(8, back.Location?.Line);
            Assert.Equal(0, back.Cpu.X);

            await session.ContinueAsync(ct);
            var atLoop = await NextPause();
            Assert.Equal(10, atLoop.Location?.Line);

            var code = await session.ReadMemoryAsync(0x0810, 0x0811, ct);
            Assert.Equal([0xa9, 0x02], code);
        }
        finally
        {
            await session.StopAsync();
        }

        Assert.Equal(DebugState.Ended, session.State);
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
