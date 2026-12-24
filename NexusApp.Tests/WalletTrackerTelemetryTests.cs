using System.IO;
using NexusApp.Models;
using NexusApp.Services;
using Xunit;

namespace NexusApp.Tests;

// The trusted balance entry: a value from the game's telemetry service is shown at once and compared
// with the ledger after a delay. Every amount here is invented.
public class WalletTrackerTelemetryTests : IDisposable
{
    private const long Start = 800_000;

    private readonly List<string> _tempDirs = new();

    // Same clock domain as the ledger stamps below.
    private static DateTime U(int h, int m, int s, int ms = 0) => new(2026, 7, 4, h, m, s, ms, DateTimeKind.Utc);

    private static readonly DateTime AnchorAt = U(13, 0, 0);
    private static readonly DateTime T = U(13, 10, 0);
    private static readonly TimeSpan LogLead = TimeSpan.FromSeconds(0.4);

    private sealed class Rig : IDisposable
    {
        public GameChannel Channel = GameChannel.Live;
        public readonly ProfitTracker Profit;
        public readonly WalletTracker Wallet;
        public readonly string WalletPath;
        public readonly List<(TimeSpan Delay, Action Run)> Sched = new();

        public Rig(string dir)
        {
            WalletPath = Path.Combine(dir, "wallet.json");
            Profit = new ProfitTracker(historyPath: Path.Combine(dir, "profit_history.json"),
                                       channel: () => Channel, flushScheduler: a => a());
            Wallet = new WalletTracker(Profit, walletPath: WalletPath, channel: () => Channel,
                                       flushScheduler: a => a(),
                                       trustedScheduler: (delay, run) => Sched.Add((delay, run)));
        }

        // Every stored action, in arrival order.
        public void RunDue()
        {
            var due = Sched.ToList();
            Sched.Clear();
            foreach (var (_, run) in due) run();
        }

        // An anchor from the telemetry path itself, already reconciled.
        public void Anchor(long balance, DateTime utc)
        {
            Wallet.OnTrustedBalance(balance, utc, true);
            RunDue();
        }

        public void FeedProfit(string raw) =>
            Profit.Ingest(new GameLogEntry { Raw = raw, Category = LogCategory.Other });

        public void FeedWallet(string raw) =>
            Wallet.Ingest(new GameLogEntry { Raw = raw, Category = LogCategory.Other });

        // Read through the store, so assertions see exactly what persists.
        public WalletChannelState? Stored(GameChannel channel) =>
            WalletStore.Load(WalletPath, out _)?.Channels.SingleOrDefault(c => c.Channel == channel);

        public List<UntrackedEntry> Rows(GameChannel channel = GameChannel.Live) =>
            Stored(channel)?.Untracked ?? new List<UntrackedEntry>();

        public void Dispose()
        {
            Wallet.Dispose();
            Profit.Dispose();
        }
    }

    private Rig NewRig()
    {
        var dir = Path.Combine(Path.GetTempPath(), "nexus-wallet-telemetry-test-" + Path.GetRandomFileName());
        Directory.CreateDirectory(dir);
        _tempDirs.Add(dir);
        return new Rig(dir);
    }

    private Rig NewAnchoredRig()
    {
        var rig = NewRig();
        rig.Anchor(Start, AnchorAt);
        return rig;
    }

    public void Dispose()
    {
        foreach (var dir in _tempDirs)
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    private static string Stamp(DateTime utc) => $"<{utc:yyyy-MM-dd'T'HH:mm:ss.fff'Z'}>";

    private static string PurchaseLine(DateTime utc, long price) =>
        $"{Stamp(utc)} [Notice] " +
        "<CEntityComponentShopUIProvider::SendShopBuyRequest> Sending SShopBuyRequest - " +
        "playerId[REDACTED] shopId[751893855885] shopName[SCShop_RestStop_Pharmacy-001] kioskId[751893855882] " +
        $"client_price[{price}.000000] itemClassGUID[7d50411f-088c-4c99-b85a-a6eaf95504c3] " +
        "itemName[TEST_ITEM_TOKEN] quantity[1]  [Team_CoreGameplayFeatures][Shops][UI]";

    private static string CommoditySellLine(DateTime utc, long amount) =>
        CommodityLogFixtures.SellLine
            .Replace("<2025-03-23T18:45:19.540Z>", Stamp(utc))
            .Replace("amount[1978794.000000]", $"amount[{amount}.000000]");

    private static string CompletionLine(DateTime utc, string name) =>
        $"{Stamp(utc)} [Notice] <SHUDEvent_OnNotification> Added notification " +
        $"\"Contract Complete: {name}: \" [100] to queue. New queue size: 1, " +
        "MissionId: [a3c22670-0a01-4f20-87ce-6e0d3ac098b8], ObjectiveId: [] " +
        "[Team_CoreGameplayFeatures][Missions][Comms]";

    [Fact]
    public void FirstEverValueAnchorsWithoutARow()
    {
        using var rig = NewRig();

        rig.Wallet.OnTrustedBalance(Start, T, true);

        Assert.True(rig.Wallet.HasAnchor);               // before any scheduled action runs
        Assert.Equal(Start, rig.Wallet.Estimate);
        Assert.Equal("Telemetry", rig.Wallet.AnchorSource);
        Assert.Equal(T, rig.Wallet.AnchorUtc);
        rig.RunDue();
        Assert.Equal(Start, rig.Wallet.Estimate);
        Assert.Empty(rig.Rows());
    }

    // The delay exists only to avoid a false row, and a first anchor never adds one.
    [Fact]
    public void FirstValueAnchorsAtOnce()
    {
        using var rig = NewRig();

        rig.Wallet.OnTrustedBalance(Start, T, true);

        Assert.True(rig.Wallet.HasAnchor);
        Assert.Empty(rig.Sched);
        Assert.Equal(Start, rig.Stored(GameChannel.Live)!.Anchor);
    }

    [Fact]
    public void ShownAtOnceWhenLive()
    {
        using var rig = NewAnchoredRig();
        rig.Wallet.SetTrustedLive(true);
        var changed = 0;
        rig.Wallet.Changed += () => changed++;

        rig.Wallet.OnTrustedBalance(799_700, T, false);

        Assert.Equal(799_700, rig.Wallet.Estimate);
        Assert.Equal(1, changed);                        // the surfaces repaint without the delay
        Assert.Equal(AnchorAt, rig.Wallet.AnchorUtc);    // the reconcile has not run
    }

    [Fact]
    public void ReconcileWaitsThreeSeconds()
    {
        using var rig = NewAnchoredRig();

        rig.Wallet.OnTrustedBalance(799_700, T, false);

        Assert.Equal(TimeSpan.FromSeconds(3), WalletTracker.TrustedSettleDelay);
        Assert.Equal(WalletTracker.TrustedSettleDelay, Assert.Single(rig.Sched).Delay);
        Assert.Empty(rig.Rows());
    }

    [Fact]
    public void LoggedPurchaseGivesNoRow()
    {
        using var rig = NewAnchoredRig();
        rig.FeedProfit(PurchaseLine(T - LogLead, 300));

        rig.Wallet.OnTrustedBalance(799_700, T, false);
        rig.RunDue();

        Assert.Empty(rig.Rows());
        Assert.Equal(799_700, rig.Wallet.Estimate);
        Assert.Equal(T, rig.Wallet.AnchorUtc);
    }

    [Fact]
    public void LogLineAfterTheFeedGivesNoRow()
    {
        using var rig = NewAnchoredRig();

        rig.Wallet.OnTrustedBalance(799_700, T, false);
        rig.FeedProfit(PurchaseLine(T - LogLead, 300));
        rig.RunDue();

        Assert.Empty(rig.Rows());
        Assert.Equal(799_700, rig.Wallet.Estimate);
        Assert.Equal(T, rig.Wallet.AnchorUtc);
    }

    [Fact]
    public void UnloggedDropGivesOneBareRow()
    {
        using var rig = NewRig();
        rig.Anchor(799_700, AnchorAt);   // anchor 799,700, so the feed value below is a drop of 79
        // Completions pay in, never out: this one must not name the drop.
        rig.FeedWallet(CompletionLine(T - LogLead, "Cargo Run: Small"));

        rig.Wallet.OnTrustedBalance(799_621, T, false);
        rig.RunDue();

        var row = Assert.Single(rig.Rows());
        Assert.Equal(-79, row.Amount);
        Assert.Null(row.Label);
        Assert.Equal(T, row.Utc);
    }

    [Fact]
    public void PayoutGetsTheContractName()
    {
        using var rig = NewAnchoredRig();
        rig.FeedWallet(CompletionLine(T - LogLead, "Cargo Run: Small"));

        rig.Wallet.OnTrustedBalance(Start + 22_500, T, false);
        rig.RunDue();

        var row = Assert.Single(rig.Rows());
        Assert.Equal(22_500, row.Amount);
        Assert.Equal("Cargo Run: Small", row.Label);
    }

    [Fact]
    public void TwoChangesInsideTheDelayGiveTwoRows()
    {
        using var rig = NewAnchoredRig();

        rig.Wallet.OnTrustedBalance(799_921, T, false);
        rig.Wallet.OnTrustedBalance(798_750, T.AddSeconds(1), false);
        rig.RunDue();

        Assert.Equal(new[] { (-79L, T), (-1_171L, T.AddSeconds(1)) },
                     rig.Rows().Select(r => (r.Amount, r.Utc)));
        Assert.Equal(798_750, rig.Wallet.Estimate);
    }

    [Fact]
    public void GapAddsOneLabelledRow()
    {
        using var rig = NewRig();
        rig.Anchor(Start, T.AddDays(-2));

        rig.Wallet.OnTrustedBalance(755_809, T, true);
        rig.RunDue();

        var row = Assert.Single(rig.Rows());
        Assert.Equal(-44_191, row.Amount);
        Assert.Equal("Since the last reading, 2d ago", row.Label);
        Assert.Equal(T, row.Utc);
    }

    [Fact]
    public void GapWithNoDifferenceAddsNoRow()
    {
        using var rig = NewAnchoredRig();

        rig.Wallet.OnTrustedBalance(Start, T, true);
        rig.RunDue();

        Assert.Empty(rig.Rows());
        Assert.Equal(T, rig.Wallet.AnchorUtc);
    }

    [Fact]
    public void GapRowGetsNoContractName()
    {
        using var rig = NewRig();
        rig.Anchor(Start, T.AddDays(-2));
        rig.FeedWallet(CompletionLine(T.AddHours(-1), "Cargo Run: Small"));

        rig.Wallet.OnTrustedBalance(Start + 22_500, T, true);
        rig.RunDue();

        var row = Assert.Single(rig.Rows());
        Assert.Equal(22_500, row.Amount);
        Assert.Equal("Since the last reading, 2d ago", row.Label);
    }

    [Fact]
    public void GapSubtractsLoggedTradesFirst()
    {
        using var rig = NewAnchoredRig();
        rig.FeedProfit(CommoditySellLine(U(13, 5, 0), 10_000));
        Assert.Equal(Start + 10_000, rig.Wallet.Estimate);   // the sell did reach the ledger

        rig.Wallet.OnTrustedBalance(Start + 10_000, T, true);
        rig.RunDue();

        Assert.Empty(rig.Rows());
        Assert.Equal(Start + 10_000, rig.Wallet.Estimate);
        Assert.Equal(T, rig.Wallet.AnchorUtc);
    }

    [Fact]
    public void ZeroIsIgnored()
    {
        using var rig = NewAnchoredRig();
        rig.Wallet.SetTrustedLive(true);

        rig.Wallet.OnTrustedBalance(0, T, false);

        Assert.Empty(rig.Sched);
        Assert.Equal(Start, rig.Wallet.Estimate);
    }

    [Fact]
    public void NotLiveMeansEstimateFromAnchorAndLedger()
    {
        using var rig = NewAnchoredRig();
        rig.Wallet.SetTrustedLive(true);
        rig.Wallet.OnTrustedBalance(799_000, T, false);
        rig.FeedProfit(PurchaseLine(T.AddSeconds(5), 300));
        Assert.Equal(799_000, rig.Wallet.Estimate);

        rig.Wallet.SetTrustedLive(false);

        Assert.Equal(Start - 300, rig.Wallet.Estimate);
    }

    [Fact]
    public void RaceGuardDoesNotApply()
    {
        using var rig = NewAnchoredRig();
        rig.FeedProfit(CommoditySellLine(T.AddSeconds(-2), 10_000));

        rig.Wallet.OnTrustedBalance(Start + 10_000 - 79, T, false);
        rig.RunDue();

        Assert.Equal(-79, Assert.Single(rig.Rows()).Amount);
    }

    [Fact]
    public void ChannelSwitchKeepsWalletsApart()
    {
        using var rig = NewAnchoredRig();
        rig.Wallet.SetTrustedLive(true);

        rig.Channel = GameChannel.Ptu;
        Assert.Null(rig.Wallet.Estimate);   // the Live feed value is never shown for Ptu
        rig.Wallet.OnTrustedBalance(1_200, T, true);
        Assert.True(rig.Wallet.HasAnchor);  // before any scheduled action runs
        rig.RunDue();

        Assert.Equal(1_200, rig.Stored(GameChannel.Ptu)!.Anchor);
        Assert.Empty(rig.Rows(GameChannel.Ptu));
        Assert.Equal(1_200, rig.Wallet.Estimate);

        rig.Channel = GameChannel.Live;
        Assert.Equal(Start, rig.Stored(GameChannel.Live)!.Anchor);
        Assert.Empty(rig.Rows());
        Assert.Equal(Start, rig.Wallet.Estimate);
    }

    [Fact]
    public void PendingFromTheOldChannelIsDropped()
    {
        using var rig = NewAnchoredRig();
        rig.Wallet.OnTrustedBalance(799_621, T, false);

        rig.Channel = GameChannel.Ptu;
        rig.RunDue();

        Assert.False(rig.Wallet.HasAnchor);
        Assert.Null(rig.Stored(GameChannel.Ptu));
        rig.Channel = GameChannel.Live;
        Assert.Equal(Start, rig.Wallet.Estimate);
        Assert.Equal(AnchorAt, rig.Wallet.AnchorUtc);
        Assert.Empty(rig.Rows());
    }

    [Fact]
    public void ChangeOlderThanAManualBalanceIsDropped()
    {
        using var rig = NewAnchoredRig();
        rig.Wallet.OnTrustedBalance(799_621, T, false);
        // A typed balance is anchored at the newest settlement, so this puts the anchor after T.
        rig.FeedProfit(CommoditySellLine(T.AddSeconds(1), 10_000));
        rig.Wallet.SetManualBalance(750_000);
        Assert.Equal(T.AddSeconds(1), rig.Wallet.AnchorUtc);

        rig.RunDue();

        Assert.Empty(rig.Rows());
        Assert.Equal(750_000, rig.Wallet.Estimate);
        Assert.Equal(T.AddSeconds(1), rig.Wallet.AnchorUtc);
        Assert.Equal("Manual", rig.Wallet.AnchorSource);
    }

    // The usual case: the newest settlement, and so the typed anchor, is older than the change.
    [Fact]
    public void TypedBalanceDropsPendingChanges()
    {
        using var rig = NewAnchoredRig();
        rig.FeedProfit(CommoditySellLine(T.AddMinutes(-1), 10_000));
        rig.Wallet.OnTrustedBalance(799_621, T, false);
        rig.Wallet.SetManualBalance(750_000);
        Assert.Equal(T.AddMinutes(-1), rig.Wallet.AnchorUtc);
        rig.FeedProfit(PurchaseLine(T.AddSeconds(2), 300));

        rig.RunDue();

        Assert.Empty(rig.Rows());
        Assert.Equal(750_000 - 300, rig.Wallet.Estimate);
        Assert.Equal(T.AddMinutes(-1), rig.Wallet.AnchorUtc);
        Assert.Equal("Manual", rig.Wallet.AnchorSource);
    }

    [Fact]
    public void ReconcileWaitsForTheReplayToEnd()
    {
        using var rig = NewRig();
        rig.Anchor(Start, T.AddHours(-1));
        rig.Wallet.OnFeedStarted("Game.log", true);

        rig.Wallet.OnTrustedBalance(810_000, T, true);
        rig.RunDue();
        Assert.Empty(rig.Rows());
        Assert.Equal(T.AddHours(-1), rig.Wallet.AnchorUtc);

        rig.FeedProfit(CommoditySellLine(T.AddMinutes(-10), 10_000));
        rig.Wallet.OnFeedCaughtUp();

        Assert.Empty(rig.Rows());
        Assert.Equal(810_000, rig.Stored(GameChannel.Live)!.Anchor);
        Assert.Equal(T, rig.Wallet.AnchorUtc);
        Assert.Equal("Telemetry", rig.Wallet.AnchorSource);
    }

    [Fact]
    public void WaitingChangesKeepTheirOrder()
    {
        using var rig = NewAnchoredRig();
        rig.Wallet.OnFeedStarted("Game.log", true);
        rig.Wallet.OnTrustedBalance(799_921, T, false);
        rig.Wallet.OnTrustedBalance(798_750, T.AddSeconds(1), false);
        rig.RunDue();
        Assert.Empty(rig.Rows());

        rig.Wallet.OnFeedCaughtUp();

        Assert.Equal(new[] { (-79L, T), (-1_171L, T.AddSeconds(1)) },
                     rig.Rows().Select(r => (r.Amount, r.Utc)));
        Assert.Equal(798_750, rig.Wallet.Estimate);

        // Caught up again: the next change does not wait.
        rig.Wallet.OnTrustedBalance(798_700, T.AddSeconds(9), false);
        rig.RunDue();
        Assert.Equal(3, rig.Rows().Count);
    }

    [Fact]
    public void TypedBalanceDropsWaitingChanges()
    {
        using var rig = NewAnchoredRig();
        rig.Wallet.OnFeedStarted("Game.log", true);
        rig.Wallet.OnTrustedBalance(799_621, T, false);
        rig.RunDue();
        rig.FeedProfit(CommoditySellLine(T.AddMinutes(-1), 10_000));
        rig.Wallet.SetManualBalance(750_000);

        rig.Wallet.OnFeedCaughtUp();

        Assert.Empty(rig.Rows());
        Assert.Equal(750_000, rig.Wallet.Estimate);
        Assert.Equal("Manual", rig.Wallet.AnchorSource);
    }

    // The whole path through the real tail: a log longer than one read, with a sell at its end.
    [Fact]
    public void RealReplayReachesTheLedgerBeforeTheReconcile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "nexus-wallet-telemetry-test-" + Path.GetRandomFileName());
        Directory.CreateDirectory(dir);
        _tempDirs.Add(dir);
        var log = Path.Combine(dir, "Game.log");
        File.WriteAllText(log, string.Concat(Enumerable.Repeat(new string('x', 99) + "\n", 15_000))
                               + CommoditySellLine(T.AddMinutes(-1), 10_000) + "\n");

        DateTime? anchorBefore = null, anchorAfter = null;
        var rows = -1;
        Exception? failure = null;
        // Its own thread, because the tail runs on that thread's dispatcher.
        var thread = new Thread(() =>
        {
            try
            {
                using var feed = new GameLogFeed();
                using var profit = new ProfitTracker(feed, Path.Combine(dir, "profit_history.json"),
                                                     () => GameChannel.Live, a => a());
                var due = new List<Action>();
                using var wallet = new WalletTracker(profit, feed, Path.Combine(dir, "wallet.json"),
                                                     () => GameChannel.Live, a => a(), (_, run) => due.Add(run));
                wallet.OnTrustedBalance(Start, AnchorAt, true);
                feed.Start(log);
                wallet.OnTrustedBalance(Start + 10_000, T, true);
                due.ForEach(run => run());
                anchorBefore = wallet.AnchorUtc;

                var frame = new System.Windows.Threading.DispatcherFrame();
                wallet.Changed += () => { if (wallet.AnchorUtc == T) frame.Continue = false; };
                var limit = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
                limit.Tick += (_, _) => frame.Continue = false;
                limit.Start();
                System.Windows.Threading.Dispatcher.PushFrame(frame);
                limit.Stop();

                anchorAfter = wallet.AnchorUtc;
                rows = WalletStore.Load(Path.Combine(dir, "wallet.json"), out _)!.Channels.Single().Untracked.Count;
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(40)));

        Assert.Null(failure);
        Assert.Equal(AnchorAt, anchorBefore);
        Assert.Equal(T, anchorAfter);
        Assert.Equal(0, rows);
    }

    [Fact]
    public void ChangeOlderThanAScreenCaptureIsDropped()
    {
        using var rig = NewAnchoredRig();
        rig.Wallet.OnTrustedBalance(799_621, T, false);
        rig.Wallet.OnBalanceCaptured(799_500, T, T.AddSeconds(1));
        Assert.Equal(-500, Assert.Single(rig.Rows()).Amount);   // the capture's own row

        rig.RunDue();

        Assert.Equal(-500, Assert.Single(rig.Rows()).Amount);
        Assert.Equal(799_500, rig.Wallet.Estimate);
        Assert.Equal(T.AddSeconds(1), rig.Wallet.AnchorUtc);
        Assert.Equal("Ocr", rig.Wallet.AnchorSource);
    }

    [Fact]
    public void SourceIsTelemetry()
    {
        using var rig = NewRig();
        rig.Wallet.SetManualBalance(Start);
        Assert.Equal("Manual", rig.Wallet.AnchorSource);

        rig.Wallet.OnTrustedBalance(799_700, rig.Wallet.AnchorUtc!.Value.AddMinutes(1), false);
        rig.RunDue();

        Assert.Equal("Telemetry", rig.Wallet.AnchorSource);
        Assert.Equal("Telemetry", rig.Stored(GameChannel.Live)!.Source);
    }

    // The log file is shared with other tests, so only wallet lines written after the start count.
    [Fact]
    public void NoAmountIsLogged()
    {
        var start = File.Exists(Logger.LogPath) ? TestFiles.ReadSharedLines(Logger.LogPath).Count() : 0;
        using var rig = NewRig();

        rig.Anchor(8_123_457, AnchorAt);                          // first anchor
        rig.Anchor(8_123_457, U(13, 1, 0));                       // none
        rig.Wallet.OnTrustedBalance(8_357_911, U(13, 2, 0), false);   // income of 234,454
        rig.Wallet.OnTrustedBalance(8_246_813, U(13, 3, 0), false);   // purchase of 111,098
        rig.Wallet.OnTrustedBalance(8_592_604, U(13, 4, 0), true);    // gap of 345,791
        rig.RunDue();
        rig.Wallet.OnTrustedBalance(8_468_024, U(13, 5, 0), false);   // dropped
        rig.Channel = GameChannel.Ptu;
        rig.RunDue();

        var log = string.Join("\n", TestFiles.ReadSharedLines(Logger.LogPath).Skip(start)
                                             .Where(l => l.Contains("[WALLET]")));
        foreach (var word in new[] { "first anchor", "none", "recorded income", "recorded purchase", "gap",
                                     "dropped (channel changed)" })
            Assert.Contains("[WALLET] trusted reconcile " + word, log);
        foreach (var amount in new long[] { 8_123_457, 8_357_911, 8_246_813, 8_592_604, 8_468_024,
                                            234_454, 111_098, 345_791 })
        {
            Assert.DoesNotContain(amount.ToString(System.Globalization.CultureInfo.InvariantCulture), log);
            Assert.DoesNotContain(amount.ToString("N0", System.Globalization.CultureInfo.InvariantCulture), log);
        }
    }
}
