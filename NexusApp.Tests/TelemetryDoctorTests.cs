using NexusApp.Services.Telemetry;
using Xunit;

namespace NexusApp.Tests;

// One test for each rule of the evaluation order. Each case changes one thing from a game that is
// starting up with telemetry set correctly.
public class TelemetryDoctorTests
{
    private static TelemetryInputs Base() => new(
        Consent: true,
        GameRunning: true,
        ProfileEnabled: true,
        HasPassphrase: true,
        ServerRunningLineSeen: false,
        Refused: false,
        EverConnectedThisSession: false,
        FramesArriving: false,
        Frozen: false,
        HasBalance: false,
        SinceGameStart: TimeSpan.FromSeconds(5));

    private static void Expect(TelemetryState expected, TelemetryInputs inputs) =>
        Assert.Equal(expected, TelemetryDoctor.Evaluate(inputs));

    [Fact]
    public void ConsentNull() => Expect(TelemetryState.NotAsked, Base() with { Consent = null });

    [Fact]
    public void ConsentFalse() => Expect(TelemetryState.Off, Base() with { Consent = false });

    [Fact]
    public void GameClosed() => Expect(TelemetryState.WaitingForGame, Base() with { GameRunning = false });

    [Fact]
    public void StartingUp() => Expect(TelemetryState.Connecting, Base());

    [Fact]
    public void ProfileOff() => Expect(TelemetryState.GameTelemetryOff, Base() with { ProfileEnabled = false });

    [Fact]
    public void NoPassphrase() => Expect(TelemetryState.GameTelemetryOff, Base() with { HasPassphrase = false });

    [Fact]
    public void RefusedPassphrase() => Expect(TelemetryState.Refused, Base() with { Refused = true });

    [Fact]
    public void NoServerLineAfterGrace() =>
        Expect(TelemetryState.NoService, Base() with { SinceGameStart = TimeSpan.FromSeconds(31) });

    [Fact]
    public void ServerLineSeenAfterGrace() => Expect(TelemetryState.Connecting,
        Base() with { SinceGameStart = TimeSpan.FromSeconds(31), ServerRunningLineSeen = true });

    [Fact]
    public void FramesNoBalance() =>
        Expect(TelemetryState.ConnectedNoCharacter, Base() with { FramesArriving = true });

    [Fact]
    public void FramesWithBalance() =>
        Expect(TelemetryState.Live, Base() with { FramesArriving = true, HasBalance = true });

    [Fact]
    public void FrozenStream() =>
        Expect(TelemetryState.Frozen, Base() with { FramesArriving = true, HasBalance = true, Frozen = true });

    [Fact]
    public void DroppedAfterConnect() =>
        Expect(TelemetryState.Reconnecting, Base() with { EverConnectedThisSession = true });

    [Fact]
    public void FramesBeatProfileOff() => Expect(TelemetryState.Live,
        Base() with { ProfileEnabled = false, FramesArriving = true, HasBalance = true });

    [Fact]
    public void ConsentOffBeatsFrames() =>
        Expect(TelemetryState.Off, Base() with { Consent = false, FramesArriving = true });
}
