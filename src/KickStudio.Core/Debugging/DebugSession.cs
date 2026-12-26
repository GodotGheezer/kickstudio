using System.Diagnostics;
using System.Globalization;

namespace KickStudio.Core.Debugging;

public enum DebugState
{
    Starting,
    Running,
    Paused,
    Ended,
}

/// <summary>The 6502 state at a stop.</summary>
public sealed record CpuState(ushort PC, byte A, byte X, byte Y, byte SP, byte Flags, int? RasterLine, int? Cycle)
{
    public static CpuState From(IReadOnlyDictionary<string, ushort> byName)
    {
        ushort Get(string name) => byName.TryGetValue(name, out var v) ? v : (ushort)0;
        int? Optional(string name) => byName.TryGetValue(name, out var v) ? v : null;
        return new CpuState(Get("PC"), (byte)Get("A"), (byte)Get("X"), (byte)Get("Y"), (byte)Get("SP"), (byte)Get("FL"),
            Optional("LIN"), Optional("CYC"));
    }

    /// <summary>The status flags as NV-BDIZC, upper case when set.</summary>
    public string FlagText
    {
        get
        {
            const string names = "NV-BDIZC";
            var chars = new char[8];
            for (var i = 0; i < 8; i++)
            {
                var set = (Flags & (0x80 >> i)) != 0;
                chars[i] = names[i] == '-' ? '-' : set ? names[i] : char.ToLowerInvariant(names[i]);
            }

            return new string(chars);
        }
    }
}

public enum PauseReason
{
    Breakpoint,
    Watchpoint,
    Step,
    PauseRequested,
    Jam,
}

public sealed record PauseInfo(CpuState Cpu, SourceLocation? Location, PauseReason Reason, CheckpointInfo? Checkpoint);

/// <summary>
/// A debugging session against a running VICE: breakpoints, stepping, registers and memory.
/// Events are raised on a background thread.
/// </summary>
public sealed class DebugSession : IAsyncDisposable
{
    private readonly ViceMonitorClient _client;
    private readonly SemaphoreSlim _commandLock = new(1, 1);
    private readonly Dictionary<SourceLocation, List<uint>> _lineBreakpoints = new();
    private readonly HashSet<uint> _sourceCheckpoints = [];
    private readonly HashSet<uint> _watchpoints = [];
    private readonly HashSet<uint> _stepCheckpoints = [];
    private Dictionary<byte, string> _registerNames = new();
    private IReadOnlyDictionary<byte, ushort>? _lastRegisters;
    private CheckpointInfo? _lastHit;
    private PauseReason? _pendingReason;
    private int _silent;
    private int _overlay;
    private Process? _vice;

    private DebugSession(ViceMonitorClient client, DebugInfo debugInfo)
    {
        _client = client;
        DebugInfo = debugInfo;
        _client.Events += OnPacket;
        _client.Disconnected += () => SetEnded();
    }

    public DebugInfo DebugInfo { get; }

    public DebugState State { get; private set; } = DebugState.Starting;

    public PauseInfo? LastPause { get; private set; }

    public event Action<PauseInfo>? Paused;

    public event Action? Resumed;

    public event Action? Ended;

    /// <summary>Messages worth showing in the output panel, such as breakpoints on lines without code.</summary>
    public event Action<string>? Message;

    /// <summary>
    /// Connects to a VICE that was started with <c>-binarymonitor</c>, sets the source's .break and .watch
    /// checkpoints plus <paramref name="lineBreakpoints"/>, then lets the program run.
    /// </summary>
    public static async Task<DebugSession> AttachAsync(int port, DebugInfo debugInfo, IEnumerable<SourceLocation> lineBreakpoints,
        Process? vice = null, TimeSpan? connectTimeout = null, CancellationToken cancellationToken = default)
    {
        var client = await ViceMonitorClient.ConnectAsync("127.0.0.1", port, connectTimeout ?? TimeSpan.FromSeconds(20), cancellationToken);
        var session = new DebugSession(client, debugInfo) { _vice = vice };
        try
        {
            await session.InitializeAsync(lineBreakpoints, cancellationToken);
        }
        catch
        {
            await session.DisposeAsync();
            throw;
        }

        return session;
    }

    private async Task InitializeAsync(IEnumerable<SourceLocation> lineBreakpoints, CancellationToken ct)
    {
        Interlocked.Increment(ref _silent);
        try
        {
            var available = await _client.GetRegistersAvailableAsync(ct);
            _registerNames = available.ToDictionary(r => r.Id, r => r.Name);

            foreach (var bp in DebugInfo.Breakpoints)
            {
                var info = await _client.SetCheckpointAsync(bp.Start, bp.End, CheckpointOperation.Exec, ct: ct);
                _sourceCheckpoints.Add(info.Number);
                var condition = ConditionFrom(bp.Argument);
                if (condition is not null)
                {
                    await TrySetConditionAsync(info.Number, condition, ct);
                }
            }

            foreach (var wp in DebugInfo.Watchpoints)
            {
                var info = await _client.SetCheckpointAsync(wp.Start, wp.End, WatchOperation(wp.Argument), ct: ct);
                _sourceCheckpoints.Add(info.Number);
                _watchpoints.Add(info.Number);
            }

            foreach (var location in lineBreakpoints)
            {
                await AddLineBreakpointCoreAsync(location, ct);
            }
        }
        finally
        {
            Interlocked.Decrement(ref _silent);
        }

        State = DebugState.Running;
        await _client.ExitAsync(ct);
    }

    /// <summary>Adds a breakpoint on a source line. Returns false if that line produced no code.</summary>
    public Task<bool> AddLineBreakpointAsync(SourceLocation location, CancellationToken ct = default) =>
        SilentlyAsync(() => AddLineBreakpointCoreAsync(location, ct), ct);

    public Task RemoveLineBreakpointAsync(SourceLocation location, CancellationToken ct = default) =>
        SilentlyAsync(async () =>
        {
            var key = Key(location);
            if (_lineBreakpoints.Remove(key, out var numbers))
            {
                foreach (var number in numbers)
                {
                    await _client.DeleteCheckpointAsync(number, ct);
                }
            }

            return true;
        }, ct);

    public Task ContinueAsync(CancellationToken ct = default) => ResumeWithAsync(() => _client.ExitAsync(ct), PauseReason.Breakpoint, ct);

    /// <summary>Runs one instruction or one line, following a JSR into the subroutine.</summary>
    public Task StepIntoAsync(CancellationToken ct = default) =>
        ResumeWithAsync(() => DebugInfo.StepsByLine ? RunToOtherLineAsync(null, ct) : _client.AdvanceAsync(false, 1, ct), PauseReason.Step, ct);

    /// <summary>Runs one instruction or one line, running a JSR to completion.</summary>
    public Task StepOverAsync(CancellationToken ct = default) =>
        ResumeWithAsync(() => DebugInfo.StepsByLine ? RunToOtherLineAsync(LastPause?.Cpu.SP, ct) : _client.AdvanceAsync(true, 1, ct), PauseReason.Step, ct);

    /// <summary>Runs until the program gets to the code of another source line.</summary>
    /// <param name="stackPointer">Only stop when the stack is no deeper than this, which leaves out subroutines.</param>
    /// <param name="ct">Cancels the wait for VICE.</param>
    private async Task RunToOtherLineAsync(byte? stackPointer, CancellationToken ct)
    {
        Interlocked.Increment(ref _silent);
        try
        {
            foreach (var (start, end, overlay) in DebugInfo.CodeOutsideLine(LastPause?.Cpu.PC ?? 0, _overlay))
            {
                var info = await _client.SetCheckpointAsync(start, end, CheckpointOperation.Exec, ct: ct);
                _stepCheckpoints.Add(info.Number);
                var isShallow = stackPointer is { } sp ? string.Create(CultureInfo.InvariantCulture, $"SP >= ${sp:x2}") : null;
                var isLoaded = OverlayCondition(overlay);
                if ((isShallow is null || isLoaded is null ? isShallow ?? isLoaded : $"({isShallow}) && ({isLoaded})") is { } condition)
                {
                    await _client.SetConditionAsync(info.Number, condition, ct);
                }
            }
        }
        finally
        {
            Interlocked.Decrement(ref _silent);
        }

        await _client.ExitAsync(ct);
    }

    private async Task DeleteStepCheckpointsAsync(CancellationToken ct)
    {
        foreach (var number in _stepCheckpoints.ToList())
        {
            await _client.DeleteCheckpointAsync(number, ct);
            _stepCheckpoints.Remove(number);
        }
    }

    /// <summary>Runs until the current subroutine returns.</summary>
    public Task StepOutAsync(CancellationToken ct = default) => ResumeWithAsync(() => _client.ExecuteUntilReturnAsync(ct), PauseReason.Step, ct);

    /// <summary>Pauses a running program. Any monitor command stops VICE, so a ping is enough.</summary>
    public async Task PauseAsync(CancellationToken ct = default)
    {
        if (State != DebugState.Running)
        {
            return;
        }

        _pendingReason = PauseReason.PauseRequested;
        await LockedAsync(() => _client.PingAsync(ct), ct);
    }

    /// <summary>Reads memory. While the program runs this briefly pauses VICE.</summary>
    public Task<byte[]> ReadMemoryAsync(ushort start, ushort end, CancellationToken ct = default) =>
        SilentlyAsync(() => _client.ReadMemoryAsync(start, end, ct), ct);

    public Task WriteMemoryAsync(ushort start, byte[] data, CancellationToken ct = default) =>
        SilentlyAsync(async () =>
        {
            await _client.WriteMemoryAsync(start, data, ct);
            return true;
        }, ct);

    /// <summary>Closes VICE and ends the session.</summary>
    public async Task StopAsync()
    {
        if (State == DebugState.Ended)
        {
            return;
        }

        try
        {
            await _client.QuitAsync();
        }
        catch (Exception)
        {
            // VICE may already be gone.
        }

        if (_vice is { HasExited: false })
        {
            try
            {
                await _vice.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3));
            }
            catch (TimeoutException)
            {
                _vice.Kill(entireProcessTree: true);
            }
        }

        SetEnded();
    }

    public async ValueTask DisposeAsync()
    {
        await _client.DisposeAsync();
        SetEnded();
        _commandLock.Dispose();
    }

    public static string? ConditionFrom(string argument)
    {
        var text = argument.Trim().Trim('"').Trim();
        if (text.StartsWith("if ", StringComparison.OrdinalIgnoreCase))
        {
            text = text[3..].Trim();
        }

        return text.Length == 0 ? null : text;
    }

    public static CheckpointOperation WatchOperation(string argument)
    {
        var text = argument.Trim().Trim('"').ToLowerInvariant();
        var op = (CheckpointOperation)0;
        if (text.Contains("load", StringComparison.Ordinal))
        {
            op |= CheckpointOperation.Load;
        }

        if (text.Contains("store", StringComparison.Ordinal))
        {
            op |= CheckpointOperation.Store;
        }

        return op == 0 ? CheckpointOperation.Load | CheckpointOperation.Store : op;
    }

    private static IReadOnlyList<string>? ReadSource(string file)
    {
        try
        {
            return File.Exists(file) ? File.ReadAllLines(file) : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private async Task<bool> AddLineBreakpointCoreAsync(SourceLocation location, CancellationToken ct)
    {
        var key = Key(location);
        if (_lineBreakpoints.ContainsKey(key))
        {
            return true;
        }

        var addresses = DebugInfo.FindAddresses(location.File, location.Line, ReadSource(location.File));
        if (addresses.Count == 0)
        {
            Message?.Invoke($"No code at {Path.GetFileName(location.File)}({location.Line}), so that breakpoint is not set.");
            return false;
        }

        var numbers = new List<uint>();
        foreach (var address in addresses)
        {
            var number = (await _client.SetCheckpointAsync(address, address, CheckpointOperation.Exec, ct: ct)).Number;
            numbers.Add(number);
            if (OverlayCondition(DebugInfo.OverlayOf(location.File, location.Line, address)) is { } condition)
            {
                await TrySetConditionAsync(number, condition, ct);
            }
        }

        _lineBreakpoints[key] = numbers;
        return true;
    }

    /// <summary>A condition that holds while an overlay is in memory, or null for code that always is.</summary>
    private string? OverlayCondition(int overlay) =>
        overlay == 0 || DebugInfo.Overlays is not { } overlays ? null : string.Create(CultureInfo.InvariantCulture, $"@cpu:${overlays.Address:x4} == ${overlay:x2}");

    private async Task TrySetConditionAsync(uint number, string condition, CancellationToken ct)
    {
        try
        {
            await _client.SetConditionAsync(number, condition, ct);
        }
        catch (MonitorException)
        {
            Message?.Invoke($"VICE did not accept the breakpoint condition \"{condition}\", so it always stops there.");
        }
    }

    /// <summary>Runs monitor commands without letting their implicit stop show as a pause, then resumes if the program was running.</summary>
    private async Task<T> SilentlyAsync<T>(Func<Task<T>> action, CancellationToken ct)
    {
        EnsureActive();
        await _commandLock.WaitAsync(ct);
        try
        {
            var wasRunning = State == DebugState.Running;
            T result;
            Interlocked.Increment(ref _silent);
            try
            {
                result = await action();
            }
            finally
            {
                Interlocked.Decrement(ref _silent);
            }

            if (wasRunning)
            {
                await _client.ExitAsync(ct);
            }

            return result;
        }
        finally
        {
            _commandLock.Release();
        }
    }

    private async Task ResumeWithAsync(Func<Task> action, PauseReason reason, CancellationToken ct)
    {
        EnsureActive();
        if (State != DebugState.Paused)
        {
            return;
        }

        _pendingReason = reason;
        State = DebugState.Running;
        Resumed?.Invoke();
        await LockedAsync(async () =>
        {
            await DeleteStepCheckpointsAsync(ct);
            await action();
        }, ct);
    }

    private async Task LockedAsync(Func<Task> action, CancellationToken ct)
    {
        await _commandLock.WaitAsync(ct);
        try
        {
            await action();
        }
        finally
        {
            _commandLock.Release();
        }
    }

    private void OnPacket(MonitorPacket packet)
    {
        switch (packet.Type)
        {
            case MonitorResponse.Registers:
                _lastRegisters = MonitorProtocol.DecodeRegisters(packet.Body);
                break;
            case MonitorResponse.CheckpointInfo:
                var info = MonitorProtocol.DecodeCheckpoint(packet.Body);
                if (info.CurrentlyHit && (_lastHit is null || !_stepCheckpoints.Contains(info.Number)))
                {
                    _lastHit = info;
                }

                break;
            case MonitorResponse.Stopped:
            case MonitorResponse.Jam:
                if (Volatile.Read(ref _silent) > 0 || State == DebugState.Starting)
                {
                    _lastHit = null;
                    return;
                }

                OnStopped(MonitorProtocol.DecodeAddress(packet.Body), packet.Type == MonitorResponse.Jam);
                break;
            case MonitorResponse.Resumed:
                if (Volatile.Read(ref _silent) == 0 && State == DebugState.Paused)
                {
                    State = DebugState.Running;
                    Resumed?.Invoke();
                }

                break;
        }
    }

    private void OnStopped(ushort pc, bool jam)
    {
        var byName = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase);
        if (_lastRegisters is not null)
        {
            foreach (var (id, value) in _lastRegisters)
            {
                if (_registerNames.TryGetValue(id, out var name))
                {
                    byName[name] = value;
                }
            }
        }

        byName["PC"] = pc;
        var hit = _lastHit;
        _lastHit = null;
        var reason = jam ? PauseReason.Jam
            : hit is not null && _stepCheckpoints.Contains(hit.Number) ? PauseReason.Step
            : hit is not null ? (_watchpoints.Contains(hit.Number) || hit.Operation != CheckpointOperation.Exec ? PauseReason.Watchpoint : PauseReason.Breakpoint)
            : _pendingReason ?? PauseReason.PauseRequested;
        _pendingReason = null;

        State = DebugState.Paused;
        if (DebugInfo.Overlays is null)
        {
            Pause();
        }
        else
        {
            // The answer comes through the loop that called this, so it can't be waited for here.
            _ = FindOverlayAsync();
        }

        async Task FindOverlayAsync()
        {
            try
            {
                _overlay = (await _client.ReadMemoryAsync(DebugInfo.Overlays.Address, DebugInfo.Overlays.Address))[0];
            }
            catch (MonitorException)
            {
                // VICE is closing, or doesn't answer. The line may then be one of another overlay.
            }

            Pause();
        }

        void Pause()
        {
            var pause = new PauseInfo(CpuState.From(byName), DebugInfo.FindLocation(pc, _overlay), reason, hit);
            LastPause = pause;
            Paused?.Invoke(pause);
        }
    }

    private void EnsureActive()
    {
        if (State == DebugState.Ended)
        {
            throw new InvalidOperationException("The debug session has ended.");
        }
    }

    private void SetEnded()
    {
        if (State == DebugState.Ended)
        {
            return;
        }

        State = DebugState.Ended;
        Ended?.Invoke();
    }

    private static SourceLocation Key(SourceLocation location) =>
        new(Path.GetFullPath(location.File), location.Line);
}
