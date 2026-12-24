using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using NexusApp.Services.Telemetry;
using Xunit;

namespace NexusApp.Tests;

public class LoopbackPortOwnerTests
{
    private static int PortOf(TcpListener listener) => ((IPEndPoint)listener.LocalEndpoint).Port;

    // Loopback only: a listener on any other address makes Windows Firewall ask the person at the PC.
    private static void WithListener(Action<int> check) => WithListener((_, port) => check(port));

    private static void WithListener(Action<TcpListener, int> check)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try { check(listener, PortOf(listener)); }
        finally { listener.Stop(); }
    }

    [Fact]
    public void FindsTheListenerOfThisProcess() => WithListener(port =>
        Assert.Equal(Environment.ProcessId, LoopbackPortOwner.ListenerPid(port)));

    [Fact]
    public void NoListenerGivesNull()
    {
        var closed = 0;
        WithListener(port => closed = port);

        Assert.Null(LoopbackPortOwner.ListenerPid(closed));
    }

    [Fact]
    public void NotOwnedByGameWhenTheListenerIsThisTestProcess() => WithListener(port =>
        Assert.False(LoopbackPortOwner.OwnedByGame(port)));

    [Fact]
    public void OwnedByIsPure()
    {
        Assert.True(LoopbackPortOwner.OwnedBy(123, [123, 456]));
        Assert.False(LoopbackPortOwner.OwnedBy(123, [456]));
        Assert.False(LoopbackPortOwner.OwnedBy(null, [123]));
        Assert.False(LoopbackPortOwner.OwnedBy(123, []));
    }

    // Above 32767 the top bit is set, so a signed or byte-swapped read gives another number.
    [Fact]
    public void HighPortNumbersConvertCorrectly()
    {
        var listener = HighPortListener();
        try
        {
            Assert.True(PortOf(listener) > 32767);
            Assert.Equal(Environment.ProcessId, LoopbackPortOwner.ListenerPid(PortOf(listener)));
        }
        finally { listener.Stop(); }
    }

    private static TcpListener HighPortListener()
    {
        for (var i = 0; i < 50; i++)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            if (PortOf(listener) > 32767) return listener;
            listener.Stop();
        }
        for (var port = 40000; ; port++)
        {
            var listener = new TcpListener(IPAddress.Loopback, port);
            try
            {
                listener.Start();
                return listener;
            }
            catch (SocketException) when (port < 40100) { /* in use, try the next one */ }
        }
    }

    private static void WithConnection(bool accept, Action<int, int> check) => WithListener((listener, port) =>
    {
        using var client = new TcpClient(AddressFamily.InterNetwork);
        client.Connect(IPAddress.Loopback, port);
        using var server = accept ? listener.AcceptTcpClient() : null;
        check(port, ((IPEndPoint)client.Client.LocalEndPoint!).Port);
    });

    [Fact]
    public void FindsTheOwnerOfAnAcceptedConnection() => WithConnection(accept: true, (server, client) =>
        Assert.Equal(Environment.ProcessId, LoopbackPortOwner.ConnectionPid(server, client)));

    // Windows shows the server end as soon as the connect returns, so a game that is slow to accept passes.
    [Fact]
    public void ConnectionBeforeAcceptIsOwnedByTheListeningProcess() => WithConnection(accept: false, (server, client) =>
        Assert.Equal(Environment.ProcessId, LoopbackPortOwner.ConnectionPid(server, client)));

    [Fact]
    public void NoSuchConnectionGivesNull() => WithListener(port =>
        Assert.Null(LoopbackPortOwner.ConnectionPid(port, 1)));

    [Fact]
    public void ConnectionNotOwnedByGameWhenTheServerIsThisTestProcess() => WithConnection(accept: true, (server, client) =>
        Assert.False(LoopbackPortOwner.ConnectionOwnedByGame(server, client)));

    [Fact]
    public void SelectsTheServerEndOnly()
    {
        var serverEnd = new Row(Loopback, 2942, 7, Loopback, 50000);
        var clientEnd = new Row(Loopback, 50000, 8, Loopback, 2942);

        Assert.Equal(7, LoopbackPortOwner.FindConnection(Table(clientEnd, serverEnd), 2942, 50000));
        Assert.Equal(8, LoopbackPortOwner.FindConnection(Table(clientEnd, serverEnd), 50000, 2942));
        Assert.Null(LoopbackPortOwner.FindConnection(Table(clientEnd), 2942, 50000));
        Assert.Null(LoopbackPortOwner.FindConnection(Table(serverEnd), 2942, 50001));
        Assert.Null(LoopbackPortOwner.FindConnection(Table(serverEnd with { Address = [192, 168, 1, 5] }), 2942, 50000));
        Assert.Null(LoopbackPortOwner.FindConnection(Table(serverEnd with { Remote = [192, 168, 1, 5] }), 2942, 50000));
        Assert.Null(LoopbackPortOwner.FindConnection(Table(serverEnd, serverEnd with { Pid = 9 }), 2942, 50000));
    }

    private sealed record Row(byte[] Address, ushort Port, uint Pid, byte[] Remote, ushort RemotePort);

    private static byte[] Table(params (byte[] Address, ushort Port, uint Pid)[] listeners) =>
        Table(listeners.Select(l => new Row(l.Address, l.Port, l.Pid, [0, 0, 0, 0], 0)).ToArray());

    private static byte[] Table(params Row[] rows)
    {
        var table = new byte[4 + rows.Length * 24];
        BinaryPrimitives.WriteUInt32LittleEndian(table, (uint)rows.Length);
        for (var i = 0; i < rows.Length; i++)
        {
            var row = table.AsSpan(4 + i * 24);
            BinaryPrimitives.WriteUInt32LittleEndian(row, rows[i].RemotePort == 0 ? 2u : 5u);   // listening, established
            rows[i].Address.CopyTo(row[4..]);
            BinaryPrimitives.WriteUInt16BigEndian(row[8..], rows[i].Port);
            rows[i].Remote.CopyTo(row[12..]);
            BinaryPrimitives.WriteUInt16BigEndian(row[16..], rows[i].RemotePort);
            BinaryPrimitives.WriteUInt32LittleEndian(row[20..], rows[i].Pid);
        }
        return table;
    }

    private static readonly byte[] Loopback = [127, 0, 0, 1];
    private static readonly byte[] AllInterfaces = [0, 0, 0, 0];

    // A made-up table, because a real listener on all interfaces makes Windows Firewall show a prompt.
    [Fact]
    public void FindsAListenerOnAllInterfaces()
    {
        Assert.Equal(7, LoopbackPortOwner.FindListener(Table((AllInterfaces, 2942, 7)), 2942));
        Assert.Equal(8, LoopbackPortOwner.FindListener(Table((Loopback, 2942, 8)), 2942));
    }

    [Fact]
    public void AnotherAddressOrPortDoesNotCount() => Assert.Null(LoopbackPortOwner.FindListener(
        Table(([192, 168, 1, 5], 2942, 7), ([127, 0, 0, 2], 2942, 8), (Loopback, 2943, 9)), 2942));

    // A dial to 127.0.0.1 reaches the listener on that address, not the one on all interfaces.
    [Fact]
    public void TheLoopbackListenerWinsOverAllInterfaces()
    {
        Assert.Equal(8, LoopbackPortOwner.FindListener(Table((AllInterfaces, 2942, 7), (Loopback, 2942, 8)), 2942));
        Assert.Equal(8, LoopbackPortOwner.FindListener(Table((Loopback, 2942, 8), (AllInterfaces, 2942, 7)), 2942));
    }

    [Fact]
    public void TwoProcessesOnTheSameAddressGiveNull() => Assert.Null(LoopbackPortOwner.FindListener(
        Table((Loopback, 2942, 7), (Loopback, 2942, 8)), 2942));

    [Fact]
    public void ACutOffTableGivesNull()
    {
        var table = Table((Loopback, 2942, 7));

        Assert.Null(LoopbackPortOwner.FindListener(table.AsSpan(0, 20), 2942));
        Assert.Null(LoopbackPortOwner.FindListener([], 2942));
        Assert.Null(LoopbackPortOwner.FindConnection(table.AsSpan(0, 20), 2942, 0));
    }
}
