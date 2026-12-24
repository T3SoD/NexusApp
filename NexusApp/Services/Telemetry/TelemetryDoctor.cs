namespace NexusApp.Services.Telemetry;

/// <summary>The one connection state that every telemetry surface shows.</summary>
public enum TelemetryState
{
    NotAsked,
    Off,
    WaitingForGame,
    Connecting,
    GameTelemetryOff,
    Refused,
    NoService,
    ConnectedNoCharacter,
    Live,
    Frozen,
    Reconnecting
}

/// <summary>What is known about the connection at one moment. Consent is null until the player answers.
/// ProfileEnabled and HasPassphrase come from the game profile. EverConnectedThisSession means a frame
/// arrived earlier in this game session. A frozen stream keeps FramesArriving true.
/// HasBalance means a balance other than zero is present.</summary>
public sealed record TelemetryInputs(bool? Consent, bool GameRunning, bool ProfileEnabled, bool HasPassphrase,
    bool ServerRunningLineSeen, bool Refused, bool EverConnectedThisSession, bool FramesArriving,
    bool Frozen, bool HasBalance, TimeSpan SinceGameStart);

/// <summary>Folds the inputs into one state. No I/O, so each rule has a unit test.</summary>
public static class TelemetryDoctor
{
    /// <summary>How long a starting game has before a missing service counts as a failure. The game can
    /// write its "server is running" line 20 s after its process starts.</summary>
    public static readonly TimeSpan ConnectGrace = TimeSpan.FromSeconds(60);

    // The order of the checks is the rule: the first match wins.
    public static TelemetryState Evaluate(TelemetryInputs i)
    {
        if (i.Consent is null) return TelemetryState.NotAsked;
        if (i.Consent is false) return TelemetryState.Off;

        // Arriving frames beat every file input, which can be out of date.
        if (i.FramesArriving)
        {
            if (i.Frozen) return TelemetryState.Frozen;
            return i.HasBalance ? TelemetryState.Live : TelemetryState.ConnectedNoCharacter;
        }

        if (!i.GameRunning) return TelemetryState.WaitingForGame;
        if (!i.ProfileEnabled || !i.HasPassphrase) return TelemetryState.GameTelemetryOff;
        if (i.Refused) return TelemetryState.Refused;
        if (i.EverConnectedThisSession) return TelemetryState.Reconnecting;
        if (i.SinceGameStart >= ConnectGrace && !i.ServerRunningLineSeen) return TelemetryState.NoService;
        return TelemetryState.Connecting;
    }
}
