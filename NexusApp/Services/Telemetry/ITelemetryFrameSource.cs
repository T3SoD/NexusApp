namespace NexusApp.Services.Telemetry;

/// <summary>The parts of one telemetry frame that Nexus uses. InPlay is false in menus and loading
/// screens. A Balance of 0 means unknown.</summary>
public sealed record TelemetryFrame(ulong Sequence, bool InPlay, bool HasActor, long Balance);

/// <summary>The game did not accept the passphrase.</summary>
public sealed class TelemetryRefusedException : Exception { }

/// <summary>The game has too many telemetry clients.</summary>
public sealed class TelemetryBusyException : Exception { }

/// <summary>The process that answered on the port is not the game. Nothing was sent to it.</summary>
public sealed class TelemetryNotGameException : Exception { }

/// <summary>Opens one connection for each call. The sequence ends when the game closes the stream.</summary>
public interface ITelemetryFrameSource
{
    IAsyncEnumerable<TelemetryFrame> ReadAsync(string passphrase, CancellationToken ct);
}
