using System.Globalization;

namespace NexusApp.Services.Telemetry;

/// <summary>Colour family of a status pill.</summary>
public enum TelemetryTone { Grey, Amber, Red, Green }

/// <summary>How far the wallet can trust the balance that came from the game.</summary>
public enum WalletFeed { None, Live, Waiting, Held }

/// <summary>Which telemetry notice strip a page shows.</summary>
public enum TelemetryStrip { None, Consent, Problem }

// All user-facing text and display rules for the telemetry connection, pure and testable,
// mirroring MarketNotice.
internal static class TelemetryNotice
{
    public const string ConsentEyebrow = "Game telemetry";
    public const string ConsentBody = "Nexus can read your aUEC balance from Star Citizen itself. It is exact while connected. Nexus only reads: it changes nothing in the game and sends nothing to the internet. It uses the telemetry passphrase in your game profile. You must also switch on Game Telemetry in the game options. You can change this anytime in Settings.";
    public const string ConsentEnable = "Turn on";
    public const string ConsentDecline = "Not now";
    public const string SettingsTitle = "GAME TELEMETRY";
    public const string ToggleTitle = "Read live data from Star Citizen";
    public const string ToggleDesc = "Nexus reads your balance from the telemetry service of the game on this PC. Read only. Nothing leaves your PC.";
    public const string ConnectionTitle = "Connection";
    public const string FallbackTitle = "Read the balance from the screen (fallback)";
    public const string FallbackDesc = "Used only while telemetry has no data. It needs a screen region and it can misread.";
    public const string OpenSettings = "Open Settings";
    public const string Dismiss = "Dismiss";

    public static bool ShouldShowConsent(bool? enabled, bool isDemoProfile) => !isDemoProfile && enabled is null;

    // Only Live pulses: a pulse means that data arrives from the game now.
    public static (string Word, TelemetryTone Tone, bool Pulse) Pill(TelemetryState s) => s switch
    {
        TelemetryState.NotAsked or TelemetryState.Off => ("OFF", TelemetryTone.Grey, false),
        TelemetryState.WaitingForGame => ("WAITING", TelemetryTone.Grey, false),
        TelemetryState.Connecting => ("CONNECTING", TelemetryTone.Grey, false),
        TelemetryState.GameTelemetryOff => ("ACTION NEEDED", TelemetryTone.Amber, false),
        TelemetryState.Refused or TelemetryState.Reconnecting => ("RECONNECTING", TelemetryTone.Amber, false),
        TelemetryState.NoService => ("BLOCKED", TelemetryTone.Red, false),
        TelemetryState.ConnectedNoCharacter => ("CONNECTED", TelemetryTone.Green, false),
        TelemetryState.Live => ("LIVE", TelemetryTone.Green, true),
        TelemetryState.Frozen => ("NO UPDATES", TelemetryTone.Amber, false),
        _ => throw new ArgumentOutOfRangeException(nameof(s), s, null),
    };

    // serverLineSeen changes only the Connecting sentence: the game says that its service runs,
    // so a connection that still fails is not a slow start.
    public static string Sentence(TelemetryState s, bool serverLineSeen) => s switch
    {
        TelemetryState.NotAsked => "Nexus has not asked yet.",
        TelemetryState.Off => "Off. Nexus does not connect to the game. The wallet uses your typed balance and Game.log.",
        TelemetryState.WaitingForGame => "Star Citizen is not running. Nexus connects when the game starts.",
        TelemetryState.Connecting => serverLineSeen
            ? "Star Citizen is running, but its telemetry service does not answer. Restart Star Citizen."
            : "Star Citizen is starting. Nexus connects when the telemetry service is ready.",
        TelemetryState.GameTelemetryOff => "Game Telemetry is off in Star Citizen. Switch it on in the game options. Nexus connects by itself when the setting is on.",
        TelemetryState.Refused => "Star Citizen made a new telemetry passphrase. Nexus reads it from your game profile and tries again. If this message stays, restart Star Citizen.",
        TelemetryState.NoService => "Star Citizen did not start its telemetry service. If this stays after a restart, another program can be using network port 2942.",
        TelemetryState.ConnectedNoCharacter => "Connected. Waiting for your character to load.",
        TelemetryState.Live => "Connected. Your balance is live.",
        TelemetryState.Frozen => "Connected, but the game stopped sending updates. This is normal for a few seconds in a loading screen. If it stays, restart Star Citizen. Values are the last known.",
        TelemetryState.Reconnecting => "Connection lost. Nexus tries again by itself.",
        _ => throw new ArgumentOutOfRangeException(nameof(s), s, null),
    };

    public static string? Steps(TelemetryState s) => s switch
    {
        TelemetryState.GameTelemetryOff => "Options > Comms, FOIP, VR & Head Tracking > Game Telemetry > Yes",
        TelemetryState.NoService => "Restart Star Citizen.",
        _ => null,
    };

    // A strip interrupts the player, so only the two states that need the player get one.
    public static (string Eyebrow, string Body, bool Red)? ProblemStrip(TelemetryState s) => s switch
    {
        TelemetryState.GameTelemetryOff => (
            "Game telemetry needs one game setting",
            "Game Telemetry is off in Star Citizen. In the game, open Options > Comms, FOIP, VR & Head Tracking and set Game Telemetry to Yes.",
            false),
        TelemetryState.NoService => (
            "Game telemetry is blocked",
            "Star Citizen did not start its telemetry service. Restart Star Citizen. If this stays, another program can be using network port 2942.",
            true),
        _ => null,
    };

    // "command" is the Operations page, which the app opens on.
    public static bool StripsShowOn(string? page) => page == "command" || MarketNotice.IsPriceSurface(page);

    // The consent question waits while another consent strip shows (one at a time), and for the
    // rest of that page visit: it must not appear as a button just clicked goes away.
    public static TelemetryStrip StripFor(bool? consent, bool isDemo, bool otherConsentSeenThisVisit,
        TelemetryState state, bool dismissedForThisState)
    {
        if (ShouldShowConsent(consent, isDemo))
            return otherConsentSeenThisVisit ? TelemetryStrip.None : TelemetryStrip.Consent;
        return consent == true && !isDemo && !dismissedForThisState && ProblemStrip(state) is not null
            ? TelemetryStrip.Problem
            : TelemetryStrip.None;
    }

    // Empty when the state has no useful time, or when that time is not known.
    public static string StatusLine(TelemetryState s, DateTime? lastFrameLocal, DateTime? checkedLocal) => s switch
    {
        TelemetryState.ConnectedNoCharacter or TelemetryState.Live or TelemetryState.Frozen =>
            Timed("Last data:", lastFrameLocal),
        TelemetryState.GameTelemetryOff or TelemetryState.NoService => Timed("Checked", checkedLocal),
        _ => "",
    };

    private static string Timed(string label, DateTime? time) =>
        time is { } t ? $"{label} {t.ToString("HH:mm:ss", CultureInfo.InvariantCulture)}" : "";

    public static WalletFeed WalletFeedFor(TelemetryState s, bool feedValueThisSession) => s switch
    {
        TelemetryState.Live => WalletFeed.Live,
        TelemetryState.ConnectedNoCharacter when feedValueThisSession => WalletFeed.Waiting,
        TelemetryState.Refused or TelemetryState.Frozen or TelemetryState.Reconnecting
            when feedValueThisSession => WalletFeed.Held,
        _ => WalletFeed.None,
    };

    // The line for the diagnostic snapshot, which players share: the consent, the state and the
    // age of the last frame. No balance and no other value from the game.
    public static string SnapshotValue(bool? consent, TelemetryState s, TimeSpan? lastFrameAge)
    {
        if (consent is null) return "Not asked";
        if (consent is false) return "Off";
        return lastFrameAge is { } age
            ? string.Create(CultureInfo.InvariantCulture, $"On, {s}, last frame {(int)age.TotalSeconds}s ago")
            : $"On, {s}";
    }
}
