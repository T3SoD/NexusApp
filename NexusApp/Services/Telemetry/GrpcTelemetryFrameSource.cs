using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using Grpc.Core;
using Grpc.Net.Client;
using Sc.Game.Telemetry.V1;

namespace NexusApp.Services.Telemetry;

/// <summary>Reads frames from the telemetry service of the game on this PC. Read only: the frame
/// stream is the only method it calls.</summary>
public sealed class GrpcTelemetryFrameSource : ITelemetryFrameSource
{
    private const int MaxFrameBytes = 1024 * 1024;

    // Windows tries a loopback connect again for about 2 s when nothing listens on the port.
    private static readonly TimeSpan ConnectLimit = TimeSpan.FromSeconds(3);

    private readonly int _port;
    private readonly string _address;
    private readonly Func<int, int, bool> _connectionOwnedByGame;

    public GrpcTelemetryFrameSource(int port, Func<int, int, bool>? connectionOwnedByGame = null)
    {
        _port = port;
        _address = Address(port);
        _connectionOwnedByGame = connectionOwnedByGame ?? LoopbackPortOwner.ConnectionOwnedByGame;
    }

    internal static string Address(int port)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1024);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);
        return string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{port}");
    }

    internal static Metadata Headers(string passphrase) => new() { { "authorization", $"Bearer {passphrase}" } };

    // Only these fields are read. The frame also carries personal data, which must stay out of the app.
    internal static TelemetryFrame Map(TelemetryStreamResponse r) => new(
        r.Header?.Sequence ?? 0,
        r.Game is { State: GameState.InGame, MenuOpen: false },
        r.Actor is not null,
        r.Actor?.State?.UecBalance ?? 0);

    public async IAsyncEnumerable<TelemetryFrame> ReadAsync(string passphrase,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var notGame = new StrongBox<bool>();
        using var channel = GrpcChannel.ForAddress(_address, new GrpcChannelOptions
        {
            MaxReceiveMessageSize = MaxFrameBytes,
            // A proxy or a redirect would send the passphrase to another host.
            HttpHandler = new SocketsHttpHandler
            {
                UseProxy = false,
                AllowAutoRedirect = false,
                ConnectTimeout = ConnectLimit,
                ConnectCallback = (context, connectCt) => ConnectAsync(context.DnsEndPoint, notGame, connectCt),
            },
            DisposeHttpClient = true,
        });
        using var call = new GameTelemetryService.GameTelemetryServiceClient(channel)
            .TelemetryStream(new TelemetryStreamRequest(), Headers(passphrase), cancellationToken: ct);
        while (await NextAsync(call.ResponseStream, notGame, ct).ConfigureAwait(false))
            yield return Map(call.ResponseStream.Current);
    }

    // Runs for each transport connection, also for one that the HTTP client opens again by itself. The
    // passphrase is sent only after this returns. Another program can take the port just before the
    // connect and give it back just after. So the check is not who listens on the port now, but the
    // process that Windows reports for the other end of this connection. That is the process that created
    // the listening socket.
    private async ValueTask<Stream> ConnectAsync(DnsEndPoint target, StrongBox<bool> notGame, CancellationToken ct)
    {
        if (target.Host != "127.0.0.1" || target.Port != _port) throw new InvalidOperationException();
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(new IPEndPoint(IPAddress.Loopback, _port), ct).ConfigureAwait(false);
            if (!GameHasOtherEnd(socket))
            {
                Volatile.Write(ref notGame.Value, true);
                throw new TelemetryNotGameException();
            }
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private bool GameHasOtherEnd(Socket socket)
    {
        try { return _connectionOwnedByGame(_port, ((IPEndPoint)socket.LocalEndPoint!).Port); }
        catch { return false; }   // not known is not enough to send the passphrase
    }

    private static async Task<bool> NextAsync(IAsyncStreamReader<TelemetryStreamResponse> frames,
        StrongBox<bool> notGame, CancellationToken ct)
    {
        try
        {
            return await frames.MoveNext(ct).ConfigureAwait(false);
        }
        // The HTTP and gRPC layers put their own exceptions around the one from the connect step.
        catch (RpcException) when (Volatile.Read(ref notGame.Value))
        {
            throw new TelemetryNotGameException();
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.Unauthenticated)
        {
            throw new TelemetryRefusedException();
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.ResourceExhausted)
        {
            throw new TelemetryBusyException();
        }
    }
}
