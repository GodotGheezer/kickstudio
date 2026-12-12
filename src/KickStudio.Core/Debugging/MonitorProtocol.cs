using System.Buffers.Binary;

namespace KickStudio.Core.Debugging;

/// <summary>Command and response codes of the VICE binary monitor protocol (API version 2).</summary>
public static class MonitorCommand
{
    public const byte MemoryGet = 0x01;
    public const byte MemorySet = 0x02;
    public const byte CheckpointGet = 0x11;
    public const byte CheckpointSet = 0x12;
    public const byte CheckpointDelete = 0x13;
    public const byte CheckpointList = 0x14;
    public const byte CheckpointToggle = 0x15;
    public const byte ConditionSet = 0x22;
    public const byte RegistersGet = 0x31;
    public const byte RegistersSet = 0x32;
    public const byte AdvanceInstructions = 0x71;
    public const byte ExecuteUntilReturn = 0x73;
    public const byte Ping = 0x81;
    public const byte RegistersAvailable = 0x83;
    public const byte Exit = 0xaa;
    public const byte Quit = 0xbb;
    public const byte Reset = 0xcc;
}

/// <summary>Response and event codes sent by VICE.</summary>
public static class MonitorResponse
{
    public const byte CheckpointInfo = 0x11;
    public const byte Registers = 0x31;
    public const byte Jam = 0x61;
    public const byte Stopped = 0x62;
    public const byte Resumed = 0x63;
}

/// <summary>A decoded packet from VICE. <see cref="RequestId"/> is <see cref="MonitorProtocol.EventId"/> for unsolicited events.</summary>
public sealed record MonitorPacket(byte Type, byte Error, uint RequestId, byte[] Body)
{
    public bool IsEvent => RequestId == MonitorProtocol.EventId;
}

/// <summary>Checkpoint operations, combinable as flags.</summary>
[Flags]
public enum CheckpointOperation : byte
{
    Load = 1,
    Store = 2,
    Exec = 4,
}

public sealed record CheckpointInfo(uint Number, bool CurrentlyHit, ushort Start, ushort End, bool StopWhenHit, bool Enabled, CheckpointOperation Operation, bool Temporary, uint HitCount);

public sealed record RegisterDescription(byte Id, byte Bits, string Name);

/// <summary>Encoding and decoding of binary monitor packets.</summary>
public static class MonitorProtocol
{
    public const byte Stx = 0x02;
    public const byte ApiVersion = 0x02;
    public const uint EventId = 0xffffffff;
    public const int RequestHeaderSize = 11;
    public const int ResponseHeaderSize = 12;

    public static byte[] EncodeRequest(uint requestId, byte command, ReadOnlySpan<byte> body)
    {
        var packet = new byte[RequestHeaderSize + body.Length];
        packet[0] = Stx;
        packet[1] = ApiVersion;
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(2), (uint)body.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(6), requestId);
        packet[10] = command;
        body.CopyTo(packet.AsSpan(RequestHeaderSize));
        return packet;
    }

    /// <summary>Tries to decode one response from the start of <paramref name="buffer"/>.</summary>
    /// <returns>The number of bytes consumed, or 0 if the buffer holds no complete packet yet.</returns>
    public static int TryDecode(ReadOnlySpan<byte> buffer, out MonitorPacket? packet)
    {
        packet = null;
        if (buffer.Length < ResponseHeaderSize)
        {
            return 0;
        }

        if (buffer[0] != Stx)
        {
            throw new InvalidDataException($"Bad packet start byte 0x{buffer[0]:x2} from VICE.");
        }

        var length = BinaryPrimitives.ReadUInt32LittleEndian(buffer[2..]);
        if (buffer.Length < ResponseHeaderSize + length)
        {
            return 0;
        }

        packet = new MonitorPacket(buffer[6], buffer[7], BinaryPrimitives.ReadUInt32LittleEndian(buffer[8..]),
            buffer.Slice(ResponseHeaderSize, (int)length).ToArray());
        return ResponseHeaderSize + (int)length;
    }

    public static byte[] MemoryGetBody(ushort start, ushort end, bool sideEffects = false, byte memspace = 0, ushort bank = 0)
    {
        var body = new byte[8];
        body[0] = sideEffects ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(1), start);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(3), end);
        body[5] = memspace;
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(6), bank);
        return body;
    }

    public static byte[] MemorySetBody(ushort start, ReadOnlySpan<byte> data, bool sideEffects = false, byte memspace = 0, ushort bank = 0)
    {
        if (data.Length == 0 || start + data.Length > 0x10000)
        {
            throw new ArgumentOutOfRangeException(nameof(data));
        }

        var body = new byte[8 + data.Length];
        MemoryGetBody(start, (ushort)(start + data.Length - 1), sideEffects, memspace, bank).CopyTo(body, 0);
        data.CopyTo(body.AsSpan(8));
        return body;
    }

    public static byte[] DecodeMemory(byte[] body)
    {
        var length = BinaryPrimitives.ReadUInt16LittleEndian(body);
        return body.AsSpan(2, length).ToArray();
    }

    public static byte[] CheckpointSetBody(ushort start, ushort end, CheckpointOperation operation, bool stopWhenHit = true, bool enabled = true, bool temporary = false, byte memspace = 0)
    {
        var body = new byte[9];
        BinaryPrimitives.WriteUInt16LittleEndian(body, start);
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(2), end);
        body[4] = stopWhenHit ? (byte)1 : (byte)0;
        body[5] = enabled ? (byte)1 : (byte)0;
        body[6] = (byte)operation;
        body[7] = temporary ? (byte)1 : (byte)0;
        body[8] = memspace;
        return body;
    }

    public static CheckpointInfo DecodeCheckpoint(byte[] body) => new(
        BinaryPrimitives.ReadUInt32LittleEndian(body),
        body[4] != 0,
        BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(5)),
        BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(7)),
        body[9] != 0,
        body[10] != 0,
        (CheckpointOperation)body[11],
        body[12] != 0,
        BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(13)));

    public static byte[] ConditionSetBody(uint checkpoint, string condition)
    {
        var text = System.Text.Encoding.ASCII.GetBytes(condition);
        if (text.Length > 255)
        {
            throw new ArgumentException("Condition is too long.", nameof(condition));
        }

        var body = new byte[5 + text.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(body, checkpoint);
        body[4] = (byte)text.Length;
        text.CopyTo(body, 5);
        return body;
    }

    public static byte[] UInt32Body(uint value)
    {
        var body = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(body, value);
        return body;
    }

    public static byte[] AdvanceBody(bool stepOver, ushort count)
    {
        var body = new byte[3];
        body[0] = stepOver ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(1), count);
        return body;
    }

    /// <summary>Decodes a registers response or event into register id and value pairs.</summary>
    public static Dictionary<byte, ushort> DecodeRegisters(byte[] body)
    {
        var count = BinaryPrimitives.ReadUInt16LittleEndian(body);
        var result = new Dictionary<byte, ushort>(count);
        var offset = 2;
        for (var i = 0; i < count && offset < body.Length; i++)
        {
            var size = body[offset];
            result[body[offset + 1]] = BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(offset + 2));
            offset += size + 1;
        }

        return result;
    }

    public static byte[] RegistersSetBody(byte id, ushort value, byte memspace = 0)
    {
        var body = new byte[7];
        body[0] = memspace;
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(1), 1);
        body[3] = 3;
        body[4] = id;
        BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(5), value);
        return body;
    }

    public static List<RegisterDescription> DecodeRegistersAvailable(byte[] body)
    {
        var count = BinaryPrimitives.ReadUInt16LittleEndian(body);
        var result = new List<RegisterDescription>(count);
        var offset = 2;
        for (var i = 0; i < count && offset < body.Length; i++)
        {
            var size = body[offset];
            var nameLength = body[offset + 3];
            result.Add(new RegisterDescription(body[offset + 1], body[offset + 2],
                System.Text.Encoding.ASCII.GetString(body, offset + 4, nameLength)));
            offset += size + 1;
        }

        return result;
    }

    public static ushort DecodeAddress(byte[] body) => BinaryPrimitives.ReadUInt16LittleEndian(body);
}
