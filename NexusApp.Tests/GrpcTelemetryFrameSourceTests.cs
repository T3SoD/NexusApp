using System.IO;
using System.Net;
using System.Net.Sockets;
using NexusApp.Services.Telemetry;
using Xunit;

namespace NexusApp.Tests;

// These use the real connection code against a plain listener. Loopback only: a listener on any other
// address makes Windows Firewall ask the person at the PC.
public class GrpcTelemetryFrameSourceTests
{
    private const string Passphrase = "alpha-bravo-charlie";
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(20);   // only ends a hung test

    /// <summary>Accepts every connection, reads what arrives first, and closes the connection.</summary>
    private sealed class Listener : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private int _accepted, _bytes;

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

    private static async Task AssertNothingSent(Func<int, bool> check)
    {
        using var listener = new Listener();

        await Assert.ThrowsAsync<TelemetryNotGameException>(
            () => ReadAll(new GrpcTelemetryFrameSource(listener.Port, check)));

        Assert.True(SpinWait.SpinUntil(() => listener.Closed > 0, Guard), "No connection arrived.");
        Assert.Equal(0, listener.Bytes);
    }

    [Fact]
    public Task ConnectIsRefusedWhenTheCheckFailsAtConnectTime() => AssertNothingSent(_ => false);

    [Fact]
    public Task OwnerCheckThatThrowsAtConnectTimeIsTreatedAsNotOwned() =>
        AssertNothingSent(_ => throw new InvalidOperationException());

    [Fact]
    public async Task ConnectCallbackChecksEveryConnection()
    {
        using var listener = new Listener();
        var checkedPorts = new System.Collections.Concurrent.ConcurrentQueue<int>();
        var source = new GrpcTelemetryFrameSource(listener.Port, port =>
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

    [Theory]
    [InlineData(80)]
    [InlineData(70000)]
    public void PortOutsideTheRangeIsNotAccepted(int port) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new GrpcTelemetryFrameSource(port));
}
