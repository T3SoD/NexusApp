using System.Globalization;
using System.Net.Http;
using System.Runtime.CompilerServices;
using Grpc.Core;
using Grpc.Net.Client;
using Sc.Game.Telemetry.V1;

namespace NexusApp.Services.Telemetry;

/// <summary>Reads frames from the telemetry service of the game on this PC. Read only: the frame
/// stream is the only method it calls.</summary>
public sealed class GrpcTelemetryFrameSource : ITelemetryFrameSource
{
    private const int DefaultPort = 2942;
    private const int MaxFrameBytes = 1024 * 1024;

    private readonly int _port;

    public GrpcTelemetryFrameSource(int port) => _port = port;

    internal static string Address(int port) =>
        string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{(port is >= 1024 and <= 65535 ? port : DefaultPort)}");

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
        using var channel = GrpcChannel.ForAddress(Address(_port), new GrpcChannelOptions
        {
            MaxReceiveMessageSize = MaxFrameBytes,
            // A proxy or a redirect would send the passphrase to another host.
            HttpHandler = new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false },
            DisposeHttpClient = true,
        });
        using var call = new GameTelemetryService.GameTelemetryServiceClient(channel)
            .TelemetryStream(new TelemetryStreamRequest(), Headers(passphrase), cancellationToken: ct);
        while (await NextAsync(call.ResponseStream, ct).ConfigureAwait(false))
            yield return Map(call.ResponseStream.Current);
    }

    private static async Task<bool> NextAsync(IAsyncStreamReader<TelemetryStreamResponse> frames, CancellationToken ct)
    {
        try
        {
            return await frames.MoveNext(ct).ConfigureAwait(false);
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
