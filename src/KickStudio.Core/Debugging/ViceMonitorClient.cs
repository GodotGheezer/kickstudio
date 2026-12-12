using System.Collections.Concurrent;
using System.Net.Sockets;

namespace KickStudio.Core.Debugging;

public sealed class MonitorException(string message) : Exception(message);

/// <summary>
/// A client for the VICE binary monitor. Requests are matched to responses by id.
/// Unsolicited events (stopped, resumed, checkpoint hits, registers) are raised on <see cref="Events"/>
/// from the socket reader, in the exact order VICE sent them relative to responses, so handlers must not block.
/// Note that VICE pauses emulation whenever it receives a command; send <see cref="ExitAsync"/> to resume.
/// </summary>
public sealed class ViceMonitorClient : IAsyncDisposable
{
    private readonly TcpClient _tcp;
    private readonly NetworkStream _stream;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly ConcurrentDictionary<uint, TaskCompletionSource<MonitorPacket>> _pending = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _readLoop;
    private uint _nextId;
    private int _closed;

    private ViceMonitorClient(TcpClient tcp)
    {
        _tcp = tcp;
        _tcp.NoDelay = true;
        _stream = tcp.GetStream();
        _readLoop = Task.Run(ReadLoopAsync);
    }

    /// <summary>Raised on the reader for each unsolicited packet. Handlers must return quickly.</summary>
    public event Action<MonitorPacket>? Events;

    /// <summary>Raised once when the connection closes, for example because VICE exited.</summary>
    public event Action? Disconnected;

    public bool IsConnected => Volatile.Read(ref _closed) == 0;

    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Connects, retrying until VICE has opened its monitor port or <paramref name="timeout"/> passes.</summary>
    public static async Task<ViceMonitorClient> ConnectAsync(string host, int port, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            var tcp = new TcpClient();
            try
            {
                await tcp.ConnectAsync(host, port, cancellationToken);
                return new ViceMonitorClient(tcp);
            }
            catch (SocketException) when (DateTime.UtcNow < deadline)
            {
                tcp.Dispose();
                await Task.Delay(200, cancellationToken);
            }
            catch
            {
                tcp.Dispose();
                throw;
            }
        }
    }

    public async Task<MonitorPacket> SendAsync(byte command, byte[]? body = null, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_cts.IsCancellationRequested, this);
        var id = Interlocked.Increment(ref _nextId);
        var tcs = new TaskCompletionSource<MonitorPacket>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        var packet = MonitorProtocol.EncodeRequest(id, command, body ?? []);
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            await _stream.WriteAsync(packet, cancellationToken);
        }
        finally
        {
            _writeLock.Release();
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _cts.Token);
        timeout.CancelAfter(RequestTimeout);
        try
        {
            var response = await tcs.Task.WaitAsync(timeout.Token);
            if (response.Error != 0)
            {
                throw new MonitorException($"VICE rejected command 0x{command:x2} with error 0x{response.Error:x2}.");
            }

            return response;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new MonitorException(_cts.IsCancellationRequested
                ? "The connection to VICE closed."
                : $"VICE did not answer command 0x{command:x2}.");
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    public Task PingAsync(CancellationToken ct = default) => SendAsync(MonitorCommand.Ping, null, ct);

    /// <summary>Resumes emulation.</summary>
    public Task ExitAsync(CancellationToken ct = default) => SendAsync(MonitorCommand.Exit, null, ct);

    /// <summary>Closes VICE.</summary>
    public async Task QuitAsync(CancellationToken ct = default)
    {
        try
        {
            await SendAsync(MonitorCommand.Quit, null, ct);
        }
        catch (MonitorException)
        {
            // VICE may close the socket before answering.
        }
    }

    public async Task<byte[]> ReadMemoryAsync(ushort start, ushort end, CancellationToken ct = default)
    {
        var response = await SendAsync(MonitorCommand.MemoryGet, MonitorProtocol.MemoryGetBody(start, end), ct);
        return MonitorProtocol.DecodeMemory(response.Body);
    }

    public Task WriteMemoryAsync(ushort start, byte[] data, CancellationToken ct = default) =>
        SendAsync(MonitorCommand.MemorySet, MonitorProtocol.MemorySetBody(start, data), ct);

    public async Task<CheckpointInfo> SetCheckpointAsync(ushort start, ushort end, CheckpointOperation operation, bool temporary = false, CancellationToken ct = default)
    {
        var response = await SendAsync(MonitorCommand.CheckpointSet, MonitorProtocol.CheckpointSetBody(start, end, operation, temporary: temporary), ct);
        return MonitorProtocol.DecodeCheckpoint(response.Body);
    }

    public Task DeleteCheckpointAsync(uint number, CancellationToken ct = default) =>
        SendAsync(MonitorCommand.CheckpointDelete, MonitorProtocol.UInt32Body(number), ct);

    public Task SetConditionAsync(uint number, string condition, CancellationToken ct = default) =>
        SendAsync(MonitorCommand.ConditionSet, MonitorProtocol.ConditionSetBody(number, condition), ct);

    public async Task<IReadOnlyList<RegisterDescription>> GetRegistersAvailableAsync(CancellationToken ct = default)
    {
        var response = await SendAsync(MonitorCommand.RegistersAvailable, [0], ct);
        return MonitorProtocol.DecodeRegistersAvailable(response.Body);
    }

    public async Task<IReadOnlyDictionary<byte, ushort>> GetRegistersAsync(CancellationToken ct = default)
    {
        var response = await SendAsync(MonitorCommand.RegistersGet, [0], ct);
        return MonitorProtocol.DecodeRegisters(response.Body);
    }

    public Task SetRegisterAsync(byte id, ushort value, CancellationToken ct = default) =>
        SendAsync(MonitorCommand.RegistersSet, MonitorProtocol.RegistersSetBody(id, value), ct);

    /// <summary>Runs <paramref name="count"/> instructions. With <paramref name="stepOver"/>, a JSR counts as one.</summary>
    public Task AdvanceAsync(bool stepOver, ushort count = 1, CancellationToken ct = default) =>
        SendAsync(MonitorCommand.AdvanceInstructions, MonitorProtocol.AdvanceBody(stepOver, count), ct);

    /// <summary>Runs until the current subroutine returns.</summary>
    public Task ExecuteUntilReturnAsync(CancellationToken ct = default) => SendAsync(MonitorCommand.ExecuteUntilReturn, null, ct);

    private async Task ReadLoopAsync()
    {
        var buffer = new byte[64 * 1024];
        var filled = 0;
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                if (filled == buffer.Length)
                {
                    Array.Resize(ref buffer, buffer.Length * 2);
                }

                var read = await _stream.ReadAsync(buffer.AsMemory(filled), _cts.Token);
                if (read == 0)
                {
                    break;
                }

                filled += read;
                var offset = 0;
                while (true)
                {
                    var used = MonitorProtocol.TryDecode(buffer.AsSpan(offset, filled - offset), out var packet);
                    if (used == 0)
                    {
                        break;
                    }

                    offset += used;
                    Dispatch(packet!);
                }

                if (offset > 0)
                {
                    Buffer.BlockCopy(buffer, offset, buffer, 0, filled - offset);
                    filled -= offset;
                }
            }
        }
        catch (Exception)
        {
            // Connection lost or closed; fall through to shutdown.
        }

        Shutdown();
    }

    private void Dispatch(MonitorPacket packet)
    {
        if (!packet.IsEvent && _pending.TryRemove(packet.RequestId, out var tcs))
        {
            tcs.TrySetResult(packet);
        }
        else
        {
            try
            {
                Events?.Invoke(packet);
            }
            catch (Exception)
            {
                // A failing handler must not stop the reader.
            }
        }
    }

    private void Shutdown()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0)
        {
            return;
        }

        _cts.Cancel();
        foreach (var pending in _pending.Values)
        {
            pending.TrySetException(new MonitorException("The connection to VICE closed."));
        }

        Disconnected?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        Shutdown();
        _tcp.Dispose();
        try
        {
            await _readLoop.WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch (Exception)
        {
            // Ignore errors while tearing down.
        }

        _cts.Dispose();
        _writeLock.Dispose();
    }
}
