using System.IO;
using System.Net;
using System.Net.Sockets;
using NexusApp.Services.Telemetry;
using Xunit;

namespace NexusApp.Tests;

// These use the real connection code against a plain listener. Loopback only: a listener on any other
// address makes Windows Firewall ask the person at the PC.
[Collection("Telemetry log")]   // see TelemetryServiceTests
public class GrpcTelemetryFrameSourceTests
{
    private const string Passphrase = "alpha-bravo-charlie";
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(20);   // only ends a hung test

    /// <summary>Accepts every connection, reads what arrives first, and closes the connection.</summary>
    private sealed class Listener : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private int _accepted, _bytes;

        public System.Collections.Concurrent.ConcurrentQueue<int> ClientPorts { get; } = new();

        public Listener()
        {
            _listener.Start();
            _ = AcceptAsync();
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
        public int Closed => Volatile.Read(ref _accepted);   // connections that were read and closed
        public int Bytes => Volatile.Read(ref _bytes);

        private async Task AcceptAsync()
        {
            var buffer = new byte[4096];
            try
            {
                while (true)
                {
                    using var client = await _listener.AcceptTcpClientAsync();
                    ClientPorts.Enqueue(((IPEndPoint)client.Client.RemoteEndPoint!).Port);
                    try { Interlocked.Add(ref _bytes, await client.GetStream().ReadAsync(buffer)); }
                    catch (IOException) { /* closed by the other side with no data */ }
                    Interlocked.Increment(ref _accepted);
                }
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { /* stopped */ }
        }

        public void Dispose() => _listener.Stop();
    }

    private static async Task ReadAll(GrpcTelemetryFrameSource source)
    {
        using var guard = new CancellationTokenSource(Guard);
        await foreach (var _ in source.ReadAsync(Passphrase, guard.Token)) { }
    }

    private static async Task AssertNothingSent(Func<int, int, bool> check)
    {
        using var listener = new Listener();

        await Assert.ThrowsAsync<TelemetryNotGameException>(
            () => ReadAll(new GrpcTelemetryFrameSource(listener.Port, check)));

        Assert.True(SpinWait.SpinUntil(() => listener.Closed > 0, Guard), "No connection arrived.");
        Assert.Equal(0, listener.Bytes);
    }

    [Fact]
    public Task ConnectIsRefusedWhenTheConnectionOwnerIsNotTheGame() => AssertNothingSent((_, _) => false);

    // The check that the app uses. The listener here is this test process, not the game.
    [Fact]
    public Task ConnectIsRefusedByTheRealCheck() => AssertNothingSent(LoopbackPortOwner.ConnectionOwnedByGame);

    [Fact]
    public Task OwnerCheckThatThrowsAtConnectTimeIsTreatedAsNotOwned() =>
        AssertNothingSent((_, _) => throw new InvalidOperationException());

    [Fact]
    public async Task ConnectCallbackChecksEveryConnection()
    {
        using var listener = new Listener();
        var checkedPorts = new System.Collections.Concurrent.ConcurrentQueue<int>();
        var source = new GrpcTelemetryFrameSource(listener.Port, (port, _) =>
        {
            checkedPorts.Enqueue(port);
            return true;
        });

        await Assert.ThrowsAnyAsync<Exception>(() => ReadAll(source));
        var first = checkedPorts.Count;
        await Assert.ThrowsAnyAsync<Exception>(() => ReadAll(source));

        Assert.True(first >= 1);
        Assert.True(checkedPorts.Count > first);
        Assert.All(checkedPorts, port => Assert.Equal(listener.Port, port));
        // The HTTP client can connect again by itself, so the rule is one check for each connection.
        Assert.True(SpinWait.SpinUntil(() => listener.Closed == checkedPorts.Count, Guard));
        Assert.True(listener.Bytes > 0);   // the listener does see the data of an allowed connection
    }

    [Fact]
    public async Task ConnectionCheckGetsTheRealPorts()
    {
        using var listener = new Listener();
        (int Server, int Client) seen = default;

        await Assert.ThrowsAsync<TelemetryNotGameException>(() => ReadAll(new GrpcTelemetryFrameSource(listener.Port,
            (server, client) =>
            {
                seen = (server, client);
                return false;
            })));

        Assert.True(SpinWait.SpinUntil(() => listener.Closed > 0, Guard));
        Assert.Equal((listener.Port, Assert.Single(listener.ClientPorts)), seen);
    }

    // The service must hand its check to the real source that it creates by default.
    [Fact]
    public void ServicePassesItsConnectionCheckToTheSource()
    {
        using var listener = new Listener();
        var checkedPort = 0;
        using var service = new TelemetryService(consent: () => true, isDemo: () => false, gameRunning: () => true,
            buildRoot: () => @"C:\test-game", readProfile: _ => new TelemetryProfile(true, Passphrase), post: a => a(),
            portOwnedByGame: _ => true,
            connectionOwnedByGame: (server, _) =>
            {
                Volatile.Write(ref checkedPort, server);
                return false;
            });
        service.IngestLogLine("<GameTelemetry> Local services server is running on 127.0.0.1:" + listener.Port);
        service.Start();

        Assert.True(SpinWait.SpinUntil(() => listener.Closed > 0, Guard));
        Assert.Equal(listener.Port, Volatile.Read(ref checkedPort));
        Assert.Equal(0, listener.Bytes);
    }

    [Theory]
    [InlineData(80)]
    [InlineData(70000)]
    public void PortOutsideTheRangeIsNotAccepted(int port) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new GrpcTelemetryFrameSource(port));
}
