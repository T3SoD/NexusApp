using NexusApp.Services;
using NexusApp.Services.Telemetry;
using Xunit;

namespace NexusApp.Tests;

public class TelemetryNoticeTests
{
    public static TheoryData<TelemetryState> AllStates => new(Enum.GetValues<TelemetryState>());

    [Fact]
    public void ConsentHiddenInDemoAndAfterAnAnswer()
    {
        Assert.True(TelemetryNotice.ShouldShowConsent(null, false));
        Assert.False(TelemetryNotice.ShouldShowConsent(null, true));
        Assert.False(TelemetryNotice.ShouldShowConsent(true, false));
        Assert.False(TelemetryNotice.ShouldShowConsent(false, false));
    }

    [Fact]
    public void StripChoice()
    {
        static TelemetryStrip For(bool? consent, TelemetryState state, bool demo = false,
                                  bool other = false, bool dismissed = false) =>
            TelemetryNotice.StripFor(consent, demo, otherConsentSeenThisVisit: other, state, dismissed);

        // Never asked: one consent strip at a time, so it waits while another one shows (market
        // data, or update checks on Operations). It also waits when that strip was answered a
        // moment ago on the same page visit: a double click must not answer a question that the
        // player has not read.
        Assert.Equal(TelemetryStrip.None, For(null, TelemetryState.NotAsked, other: true));
        // After a page switch no other consent strip has been seen, so the question shows.
        Assert.Equal(TelemetryStrip.Consent, For(null, TelemetryState.NotAsked, other: false));
        Assert.Equal(TelemetryStrip.None, For(null, TelemetryState.NotAsked, demo: true));

        Assert.Equal(TelemetryStrip.Problem, For(true, TelemetryState.GameTelemetryOff));
        Assert.Equal(TelemetryStrip.Problem, For(true, TelemetryState.NoService));
        // Another consent strip holds back only the consent question, not a problem.
        Assert.Equal(TelemetryStrip.Problem, For(true, TelemetryState.GameTelemetryOff, other: true));
        Assert.Equal(TelemetryStrip.None, For(true, TelemetryState.GameTelemetryOff, dismissed: true));
        Assert.Equal(TelemetryStrip.None, For(true, TelemetryState.Live));
        Assert.Equal(TelemetryStrip.None, For(true, TelemetryState.GameTelemetryOff, demo: true));
        Assert.Equal(TelemetryStrip.None, For(false, TelemetryState.GameTelemetryOff));
    }

    [Fact]
    public void TelemetryStripsShowOnOperationsAndPriceSurfaces()
    {
        foreach (var page in new[] { "scan", "reference", "workorders", "trade", "map" })
        {
            Assert.True(MarketNotice.IsPriceSurface(page), page);
            Assert.True(TelemetryNotice.StripsShowOn(page), page);
        }

        // "command" is the Operations page. It gets the telemetry strips but not the market one.
        Assert.True(TelemetryNotice.StripsShowOn("command"));
        Assert.False(MarketNotice.IsPriceSurface("command"));

        foreach (var page in new[] { "settings", "blueprints", "network", "hauling", "guides",
                                     "planner", "gridstudio", "admin", null })
            Assert.False(TelemetryNotice.StripsShowOn(page), page);
    }

    [Theory]
    [MemberData(nameof(AllStates))]
    public void EveryStateHasAWordAndASentence(TelemetryState state)
    {
        var word = TelemetryNotice.Pill(state).Word;
        var sentence = TelemetryNotice.Sentence(state, false);
        var sentenceAfterLine = TelemetryNotice.Sentence(state, true);
        Assert.NotEmpty(word);
        Assert.NotEmpty(sentence);
        Assert.NotEmpty(sentenceAfterLine);

        var strip = TelemetryNotice.ProblemStrip(state);
        var at = new DateTime(2000, 1, 1, 9, 14, 2);
        string?[] shown =
        {
            word, sentence, sentenceAfterLine, TelemetryNotice.Steps(state), strip?.Eyebrow, strip?.Body,
            TelemetryNotice.StatusLine(state, at, at),
            TelemetryNotice.SnapshotValue(true, state, TimeSpan.FromSeconds(3)),
            TelemetryNotice.ConsentEyebrow, TelemetryNotice.ConsentBody, TelemetryNotice.ConsentEnable,
            TelemetryNotice.ConsentDecline, TelemetryNotice.SettingsTitle, TelemetryNotice.ToggleTitle,
            TelemetryNotice.ToggleDesc, TelemetryNotice.ConnectionTitle, TelemetryNotice.FallbackTitle,
            TelemetryNotice.FallbackDesc, TelemetryNotice.OpenSettings, TelemetryNotice.Dismiss,
        };

        // Dashes (U+2013, U+2014) and emoji all sit above U+2000, and no approved string needs
        // a character from that range.
        foreach (var text in shown)
            Assert.DoesNotContain(text ?? "", c => c >= '\u2000');
    }

    [Fact]
    public void PillsMatchTheSpecTable()
    {
        void Expect(TelemetryState state, string word, TelemetryTone tone, bool pulse) =>
            Assert.Equal((word, tone, pulse), TelemetryNotice.Pill(state));

        Expect(TelemetryState.NotAsked, "OFF", TelemetryTone.Grey, false);
        Expect(TelemetryState.Off, "OFF", TelemetryTone.Grey, false);
        Expect(TelemetryState.WaitingForGame, "WAITING", TelemetryTone.Grey, false);
        Expect(TelemetryState.Connecting, "CONNECTING", TelemetryTone.Grey, false);
        Expect(TelemetryState.GameTelemetryOff, "ACTION NEEDED", TelemetryTone.Amber, false);
        Expect(TelemetryState.Refused, "RECONNECTING", TelemetryTone.Amber, false);
        Expect(TelemetryState.NoService, "BLOCKED", TelemetryTone.Red, false);
        Expect(TelemetryState.ConnectedNoCharacter, "CONNECTED", TelemetryTone.Green, false);
        Expect(TelemetryState.Live, "LIVE", TelemetryTone.Green, true);
        Expect(TelemetryState.Frozen, "NO UPDATES", TelemetryTone.Amber, false);
        Expect(TelemetryState.Reconnecting, "RECONNECTING", TelemetryTone.Amber, false);
    }

    [Fact]
    public void ProblemStripOnlyForTwoStates()
    {
        foreach (var state in Enum.GetValues<TelemetryState>())
        {
            var expected = state is TelemetryState.GameTelemetryOff or TelemetryState.NoService;
            Assert.Equal(expected, TelemetryNotice.ProblemStrip(state) is not null);
        }

        var off = TelemetryNotice.ProblemStrip(TelemetryState.GameTelemetryOff)!.Value;
        Assert.Equal("Game telemetry needs one game setting", off.Eyebrow);
        Assert.False(off.Red);

        var blocked = TelemetryNotice.ProblemStrip(TelemetryState.NoService)!.Value;
        Assert.Equal("Game telemetry is blocked", blocked.Eyebrow);
        Assert.True(blocked.Red);
    }

    [Fact]
    public void StepsOnlyWhereThePlayerMustAct()
    {
        foreach (var state in Enum.GetValues<TelemetryState>())
        {
            var expected = state switch
            {
                TelemetryState.GameTelemetryOff =>
                    "Options > Comms, FOIP, VR & Head Tracking > Game Telemetry > Yes",
                TelemetryState.NoService => "Restart Star Citizen.",
                _ => null,
            };
            Assert.Equal(expected, TelemetryNotice.Steps(state));
        }
    }

    [Fact]
    public void WalletFeedMapping()
    {
        void Expect(WalletFeed feed, TelemetryState state, bool hasValue) =>
            Assert.Equal(feed, TelemetryNotice.WalletFeedFor(state, hasValue));

        Expect(WalletFeed.Live, TelemetryState.Live, true);
        Expect(WalletFeed.Waiting, TelemetryState.ConnectedNoCharacter, true);
        Expect(WalletFeed.None, TelemetryState.ConnectedNoCharacter, false);

        foreach (var state in new[] { TelemetryState.Refused, TelemetryState.Frozen, TelemetryState.Reconnecting })
        {
            Expect(WalletFeed.Held, state, true);
            Expect(WalletFeed.None, state, false);
        }

        foreach (var state in new[]
                 {
                     TelemetryState.NotAsked, TelemetryState.Off, TelemetryState.WaitingForGame,
                     TelemetryState.Connecting, TelemetryState.GameTelemetryOff, TelemetryState.NoService,
                 })
        {
            Expect(WalletFeed.None, state, true);
            Expect(WalletFeed.None, state, false);
        }
    }

    [Fact]
    public void SnapshotValueCarriesNoNumbersButAge()
    {
        Assert.Equal("On, Live, last frame 3s ago",
            TelemetryNotice.SnapshotValue(true, TelemetryState.Live, TimeSpan.FromSeconds(3)));
        Assert.Equal("On, Connecting",
            TelemetryNotice.SnapshotValue(true, TelemetryState.Connecting, null));
        Assert.Equal("Not asked", TelemetryNotice.SnapshotValue(null, TelemetryState.NotAsked, null));
        Assert.Equal("Off", TelemetryNotice.SnapshotValue(false, TelemetryState.Off, null));
    }

    [Fact]
    public void ConnectingSentenceChangesAfterTheServerLine()
    {
        Assert.Equal("Star Citizen is starting. Nexus connects when the telemetry service is ready.",
            TelemetryNotice.Sentence(TelemetryState.Connecting, false));
        Assert.Equal("Star Citizen is running, but its telemetry service does not answer. Restart Star Citizen.",
            TelemetryNotice.Sentence(TelemetryState.Connecting, true));
    }

    [Fact]
    public void StatusLineShowsATimeOnlyWhereItHelps()
    {
        var lastFrame = new DateTime(2000, 1, 1, 21, 40, 7);
        var checkedAt = new DateTime(2000, 1, 1, 9, 14, 2);

        foreach (var state in Enum.GetValues<TelemetryState>())
        {
            var expected = state switch
            {
                TelemetryState.ConnectedNoCharacter or TelemetryState.Live or TelemetryState.Frozen
                    => "Last data: 21:40:07",
                TelemetryState.GameTelemetryOff or TelemetryState.NoService => "Checked 09:14:02",
                _ => "",
            };
            Assert.Equal(expected, TelemetryNotice.StatusLine(state, lastFrame, checkedAt));
            Assert.Equal("", TelemetryNotice.StatusLine(state, null, null));
        }
    }
}
