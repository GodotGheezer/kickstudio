using System.Net;
using System.Net.Sockets;
using KickStudio.Core.Debugging;

namespace KickStudio.Core.Tests;

public sealed class MonitorProtocolTests
{
    private static byte[] Hex(string hex) => Convert.FromHexString(hex);

    [Fact]
    public void EncodesRequestHeader()
    {
        var packet = MonitorProtocol.EncodeRequest(7, MonitorCommand.Ping, []);
        Assert.Equal(Hex("02020000000007000000" + "81"), packet);
    }

    [Fact]
    public void DecodesOnlyCompletePackets()
    {
        var full = Hex("0202" + "02000000" + "62" + "00" + "ffffffff" + "1b08");
        Assert.Equal(0, MonitorProtocol.TryDecode(full.AsSpan(0, 13), out _));
        Assert.Equal(full.Length, MonitorProtocol.TryDecode(full, out var packet));
        Assert.True(packet!.IsEvent);
        Assert.Equal(MonitorResponse.Stopped, packet.Type);
        Assert.Equal(0x081b, MonitorProtocol.DecodeAddress(packet.Body));
    }

    // Bodies captured from VICE 3.7.1.
    [Fact]
    public void DecodesRegistersAvailableFromVice()
    {
        var regs = MonitorProtocol.DecodeRegistersAvailable(Hex("0a0005031002504304000801410401080158040208015905040802535005370802303005380802303105050802464c063510034c494e06361003435943"));
        Assert.Equal(["PC", "A", "X", "Y", "SP", "00", "01", "FL", "LIN", "CYC"], regs.Select(r => r.Name));
        Assert.Equal(3, regs[0].Id);
        Assert.Equal(16, regs[0].Bits);
    }

    [Fact]
    public void DecodesRegistersFromVice()
    {
        var values = MonitorProtocol.DecodeRegisters(Hex("0a0003031b080300000003010000030200000304f60003372f00033837000305a0000335000003360500"));
        Assert.Equal(0x081b, values[3]);
        Assert.Equal(0xf6, values[4]);
        Assert.Equal(0xa0, values[5]);
    }

    [Fact]
    public void DecodesCheckpointFromVice()
    {
        var info = MonitorProtocol.DecodeCheckpoint(Hex("01000000011b081b080101040001000000000000000000"));
        Assert.Equal(1u, info.Number);
        Assert.True(info.CurrentlyHit);
        Assert.Equal(0x081b, info.Start);
        Assert.Equal(CheckpointOperation.Exec, info.Operation);
        Assert.Equal(1u, info.HitCount);
    }

    [Fact]
    public void CpuFlagsText()
    {
        var cpu = new CpuState(0, 0, 0, 0, 0xff, 0b1010_0011, null, null);
        Assert.Equal("Nv-bdiZC", cpu.FlagText);
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("\"if a == 5\"", "a == 5")]
    [InlineData("x==2", "x==2")]
    public void BreakConditions(string argument, string? expected) => Assert.Equal(expected, DebugSession.ConditionFrom(argument));

    [Theory]
    [InlineData("", CheckpointOperation.Load | CheckpointOperation.Store)]
    [InlineData("\"store\"", CheckpointOperation.Store)]
    [InlineData("load", CheckpointOperation.Load)]
    public void WatchOperations(string argument, CheckpointOperation expected) => Assert.Equal(expected, DebugSession.WatchOperation(argument));
}

public sealed class DebugInfoTests
{
    private static readonly string Source = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "dbg", "main.asm"));

    private static string Xml => $"""
        <C64debugger version="1.0">
           <Sources values="INDEX,FILE">
              0,KickAss.jar:/include/autoinclude.asm
              1,{Source}
           </Sources>
           <Segment name="Default" dest="" values="START,END,FILE_IDX,LINE1,COL1,LINE2,COL2">
              <Block name="Basic">
                 $0801,$0802,0,56,2,56,6
              </Block>
              <Block name="Main">
                 $0810,$0811,1,4,5,4,7
                 $0812,$0814,1,5,5,5,7
                 $0824,$0824,1,18,5,18,7
                 $0825,$0825,1,18,5,18,7
                 $0826,$0828,1,22,1,22,5
              </Block>
           </Segment>
           <Labels values="SEGMENT,ADDRESS,NAME,START,END,FILE_IDX,LINE1,COL1,LINE2,COL2">
              Default,$0810,start,1,3,1,3,6
           </Labels>
           <Breakpoints values="SEGMENT,ADDRESS,ARGUMENT">
              Default,$0812,
           </Breakpoints>
           <Watchpoints values="SEGMENT,ADDRESS1,ADDRESS2,ARGUMENT">
              Default,$d020,,
              Default,$0400,$07e7,"store"
           </Watchpoints>
        </C64debugger>
        """;

    [Fact]
    public void MapsAddressesToLines()
    {
        var info = DebugInfo.Parse(Xml);
        Assert.Equal(new SourceLocation(Source, 5), info.FindLocation(0x0813));
        Assert.Equal(new SourceLocation("KickAss.jar:/include/autoinclude.asm", 56), info.FindLocation(0x0801));
        Assert.Null(info.FindLocation(0x0900));
    }

    [Fact]
    public void SkipsLabelsThatAreNotAddresses()
    {
        // Kick Assembler dumps every label, so .label JUMP = -58 comes out as $ffffffc6 and a big number as is.
        var info = DebugInfo.Parse(Xml.Replace(
            "Default,$0810,start,1,3,1,3,6",
            "Default,$ffffffc6,JUMP,1,2,1,2,6\n              Default,$0810,start,1,3,1,3,6\n              Default,70000,BIG,1,4,1,4,6"));
        var label = Assert.Single(info.Labels);
        Assert.Equal("start", label.Name);
        Assert.Equal((ushort)0x0810, label.Address);
    }

    [Fact]
    public void MapsLinesToAddresses()
    {
        var info = DebugInfo.Parse(Xml);
        Assert.Equal([(ushort)0x0812], info.FindAddresses(Source, 5));
        Assert.Equal([(ushort)0x0824, (ushort)0x0825], info.FindAddresses(Source, 18));
        Assert.Empty(info.FindAddresses(Source, 6));
        Assert.Equal(18, info.FindCodeLine(Source, 6));
    }

    [Fact]
    public void MacroCallLinesMapToTheirExpansion()
    {
        // main.asm: 3 start:  4 swarm_show()  5 lda #1  6 swarm_show()  7 (blank)  8 rts
        // assets.asm lines 10-11 hold the macro body, so Kick Assembler credits the expansions to them.
        var assets = Path.Combine(Path.GetDirectoryName(Source)!, "assets.asm");
        var info = DebugInfo.Parse($"""
            <C64debugger version="1.0">
               <Sources values="INDEX,FILE">
                  1,{Source}
                  2,{assets}
               </Sources>
               <Segment name="Default" dest="" values="START,END,FILE_IDX,LINE1,COL1,LINE2,COL2">
                  <Block name="Main">
                     $0810,$0812,2,10,5,10,20
                     $0813,$0815,2,11,5,11,20
                     $0816,$0817,1,5,5,5,10
                     $0818,$081a,2,10,5,10,20
                     $081b,$081d,2,11,5,11,20
                     $081e,$081e,1,8,5,8,7
                  </Block>
               </Segment>
               <Labels values="SEGMENT,ADDRESS,NAME,START,END,FILE_IDX,LINE1,COL1,LINE2,COL2">
                  Default,$0810,start,1,3,1,3,6
               </Labels>
            </C64debugger>
            """);

        string[] text = ["", "// demo", "start:", "        swarm_show()      // draw it", "        lda #1", "        swarm_show()", "", "        rts"];
        Assert.Equal([(ushort)0x0810], info.FindAddresses(Source, 4, text));
        Assert.Equal([(ushort)0x0818], info.FindAddresses(Source, 6, text));
        Assert.Empty(info.FindAddresses(Source, 7, text));
        Assert.Empty(info.FindAddresses(Source, 4));
        Assert.Equal([(ushort)0x0816], info.FindAddresses(Source, 5, text));

        // Two calls in a row: the second starts where the first one's bytes end.
        string[] twice = ["", "", "start:", "        swarm_show()", "        swarm_show()", "        rts"];
        var back = DebugInfo.Parse($"""
            <C64debugger version="1.0">
               <Sources values="INDEX,FILE">
                  1,{Source}
                  2,{assets}
               </Sources>
               <Segment name="Default" dest="" values="START,END,FILE_IDX,LINE1,COL1,LINE2,COL2">
                  <Block name="Main">
                     $0810,$0815,2,10,5,10,20
                     $0816,$081b,2,10,5,10,20
                     $081c,$081c,1,6,5,6,7
                  </Block>
               </Segment>
               <Labels values="SEGMENT,ADDRESS,NAME,START,END,FILE_IDX,LINE1,COL1,LINE2,COL2">
                  Default,$0810,start,1,3,1,3,6
               </Labels>
            </C64debugger>
            """);
        Assert.Equal([(ushort)0x0816], back.FindAddresses(Source, 5, twice));
    }

    [Theory]
    [InlineData("    swarm_show()", true)]
    [InlineData("loop: :mpx_start(hook)  // go", true)]
    [InlineData("    mov16 #1 : ptr", true)]
    [InlineData("    .const X = 1", false)]
    [InlineData("    // comment", false)]
    [InlineData("start:", false)]
    [InlineData("    }", false)]
    public void RecognisesCallLines(string text, bool expected) => Assert.Equal(expected, DebugInfo.LooksLikeCall(text));

    [Fact]
    public void ReadsLabelsBreaksAndWatches()
    {
        var info = DebugInfo.Parse(Xml);
        Assert.Equal("start", info.FindLabel(0x0810));
        Assert.Equal(new SourceLocation(Source, 3), info.Labels[0].Location);
        Assert.Equal(0x0812, Assert.Single(info.Breakpoints).Start);
        Assert.Equal(2, info.Watchpoints.Count);
        Assert.Equal(new SourceCheckpoint(0x0400, 0x07e7, "\"store\""), info.Watchpoints[1]);
    }
}

/// <summary>Talks to a fake VICE that replays the byte sequences a real VICE 3.7.1 sent.</summary>
public sealed class ViceMonitorClientTests
{
    private static byte[] Response(byte type, uint id, params byte[] body)
    {
        var packet = new byte[12 + body.Length];
        packet[0] = 2;
        packet[1] = 2;
        BitConverter.GetBytes((uint)body.Length).CopyTo(packet, 2);
        packet[6] = type;
        BitConverter.GetBytes(id).CopyTo(packet, 8);
        body.CopyTo(packet, 12);
        return packet;
    }

    [Fact]
    public async Task MatchesResponsesAndDeliversEventsInOrder()
    {
        var ct = TestContext.Current.CancellationToken;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var server = Task.Run(async () =>
        {
            using var socket = await listener.AcceptTcpClientAsync(ct);
            var stream = socket.GetStream();
            var header = new byte[11];
            await stream.ReadExactlyAsync(header, ct);
            var id = BitConverter.ToUInt32(header, 6);
            var length = BitConverter.ToInt32(header, 2);
            await stream.ReadExactlyAsync(new byte[length], ct);
            Assert.Equal(MonitorCommand.MemoryGet, header[10]);

            // Like VICE: a stop event (split across writes), then the answer.
            var stopped = Response(MonitorResponse.Stopped, MonitorProtocol.EventId, 0x1b, 0x08);
            await stream.WriteAsync(stopped.AsMemory(0, 5), ct);
            await stream.FlushAsync(ct);
            await Task.Delay(20, ct);
            await stream.WriteAsync(stopped.AsMemory(5), ct);
            await stream.WriteAsync(Response(MonitorCommand.MemoryGet, id, 3, 0, 0xa9, 0x00, 0x60), ct);
            await stream.WriteAsync(Response(MonitorResponse.Resumed, MonitorProtocol.EventId, 0x1b, 0x08), ct);
            await Task.Delay(200, ct);
        }, ct);

        await using var client = await ViceMonitorClient.ConnectAsync("127.0.0.1", port, TimeSpan.FromSeconds(5), ct);
        var events = new List<byte>();
        client.Events += p => { lock (events) { events.Add(p.Type); } };

        var memory = await client.ReadMemoryAsync(0x0810, 0x0812, ct);
        Assert.Equal([0xa9, 0x00, 0x60], memory);
        lock (events)
        {
            // The stop that came before the answer has already been delivered.
            Assert.Equal(MonitorResponse.Stopped, events[0]);
        }

        await server;
        lock (events)
        {
            Assert.Equal([MonitorResponse.Stopped, MonitorResponse.Resumed], events);
        }
    }
}

public sealed class HexDumpTests
{
    [Fact]
    public void FormatsRows()
    {
        var text = HexDump.Format(0x0400, [0x08, 0x05, 0x0c, 0x0c, 0x0f, 0x20, 0x41, 0xff, 0x00]);
        Assert.Equal("0400  08 05 0C 0C 0F 20 41 FF  00                       HELLO A..\n", text);
    }

    [Theory]
    [InlineData("$d020", 0xd020)]
    [InlineData("0x0810", 0x0810)]
    [InlineData("c000", 0xc000)]
    [InlineData("#2064", 0x0810)]
    [InlineData("start", 0x0810)]
    public void ParsesAddresses(string text, int expected)
    {
        var info = DebugInfo.Parse("""
            <C64debugger version="1.0"><Sources values="INDEX,FILE">0,/a.asm</Sources>
            <Labels values="SEGMENT,ADDRESS,NAME,START,END,FILE_IDX,LINE1,COL1,LINE2,COL2">Default,$0810,start,0,3,1,3,6</Labels></C64debugger>
            """);
        Assert.True(HexDump.TryParseAddress(text, info, out var address));
        Assert.Equal(expected, address);
    }

    [Fact]
    public void RejectsUnknownText() => Assert.False(HexDump.TryParseAddress("nowhere", null, out _));
}
