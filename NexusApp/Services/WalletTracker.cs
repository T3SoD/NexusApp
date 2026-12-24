using System.Globalization;
using NexusApp.Models;
using NexusApp.Views;

namespace NexusApp.Services;

// The wallet brain (spec sections 4 and 11). Holds the per-channel anchor (last trusted balance:
// telemetry value, OCR capture or manual entry) and derives the live estimate: anchor plus the
// profit tracker's unvoided settlements after the anchor instant. On every confirmed capture it reconciles: a
// delta the ledger cannot explain becomes an Untracked Income / Untracked Purchase row. Those
// rows are wallet-layer artifacts: they persist in wallet.json (a Game.log replay cannot
// regenerate them) and they NEVER count into any profit figure. Mirrors ProfitTracker's
// lifecycle: shared feed subscription, session latch from the log's own first-line stamp,
// coalesced flush, one save and one Changed per batch.
public sealed class WalletTracker : IDisposable
{
    // A settlement or void this close to the capture window could be the same money the scan
    // saw: skip the row, re-anchor only, let the next scan reconcile (spec 11.3).
    //
    // Related to PurchaseLedger.SettleWindow, which is now LONGER than this (8s against 6s). Read
    // the invariant note on that constant before changing either. While SettleWindow was the
    // shorter of the two, a purchase that could still be refused was always inside this floor, so
    // the reconcile was skipped; that no longer holds for a narrow band.
    public static readonly TimeSpan RaceGuard = TimeSpan.FromSeconds(6);

    // Anchor age past which the UI shows AGING (spec section 6 item 2).
    public static readonly TimeSpan AgingThreshold = TimeSpan.FromMinutes(30);

    // Recent contract completions kept for income attribution (spec section 12). In-memory
    // only: the current Game.log replays them on app start, and completions from older game
    // sessions cannot be attributed anyway.
    public const int CompletionMemory = 64;

    // How long a trusted balance waits before it is compared with the ledger. Game.log is polled, so
    // the line that explains a change can be read after the change itself; comparing at once would
    // add a false untracked row beside the real purchase.
    public static readonly TimeSpan TrustedSettleDelay = TimeSpan.FromSeconds(3);

    private readonly ProfitTracker _profit;
    private readonly GameLogFeed _feed;
    private readonly bool _ownsFeed;
    private GameLogSubscription? _sub;
    private readonly string _walletPath;
    private readonly Func<GameChannel> _channel;
    private readonly Action<Action>? _flushScheduler;
    private readonly Action<TimeSpan, Action> _trustedScheduler;
    private readonly WalletState _state;
    private string? _feedPath;
    private DateTime? _sessionStartUtc;
    private bool _flushPending;

    // Newest telemetry balance per channel, so one channel's value is never shown for another.
    private readonly Dictionary<GameChannel, long> _feedValues = new();
    private bool _trustedLive;

    // Trusted changes that wait for their reconcile. A change taken off the list is dropped when its
    // delay ends. UI thread only.
    private readonly List<TrustedChange> _pendingTrusted = new();

    // Changes whose delay ended while the tail was still behind the end of Game.log, in arrival order.
    // The ledger has not received every settled trade at that point, so they wait for the tail.
    private readonly List<TrustedChange> _waitingForTail = new();
    private bool _tailBehind;   // from a (re)start of the tail until it has read the whole file

    // A class, not a record: two changes with equal values are still two changes.
    private sealed class TrustedChange
    {
        public required WalletChannelState Wallet { get; init; }
        public required long Balance { get; init; }
        public required DateTime Utc { get; init; }
        public required bool First { get; init; }
    }

    // Feed thread writes, the burst task reads at reconcile time; the lock covers both.
    private readonly object _completionsLock = new();
    private readonly List<(DateTime Utc, string Name)> _completions = new();

    public event Action? Changed;

    public WalletTracker(ProfitTracker profit, GameLogFeed? feed = null, string? walletPath = null,
                         Func<GameChannel>? channel = null, Action<Action>? flushScheduler = null,
                         Action<TimeSpan, Action>? trustedScheduler = null)
    {
        _profit = profit;
        _feed = feed ?? new GameLogFeed();
        _ownsFeed = feed is null;
        _walletPath = walletPath ?? WalletStore.DefaultPath;
        _channel = channel ?? (() => _feed.ActiveChannel);
        _flushScheduler = flushScheduler;
        _trustedScheduler = trustedScheduler ?? RunAfter;
        _feedPath = string.IsNullOrEmpty(_feed.Path) ? null : _feed.Path;
        _state = WalletStore.Load(_walletPath, out var reason) ?? new WalletState();
        if (reason is not null) Logger.Info($"[WALLET] starting fresh wallet state: {reason}");
        _sub = _feed.Subscribe(Ingest, includeReplay: true, onLogReset: Reset, onStarted: OnFeedStarted);
        _feed.CaughtUp += OnFeedCaughtUp;
        _profit.Changed += OnProfitChanged;
    }

    public bool HasAnchor => Current() is not null;
    public DateTime? AnchorUtc => Current()?.AnchorUtc;
    public string? AnchorSource => Current()?.Source;
    public DateTime? SessionStartUtc => _sessionStartUtc;

    /// <summary>While the feed is live, its newest value for the active channel. Otherwise the anchor
    /// plus every unvoided post-anchor settlement; null until an anchor exists.
    /// Negative stands: it is the design's own self-check (never clamp).</summary>
    public long? Estimate
    {
        get
        {
            if (_trustedLive && _feedValues.TryGetValue(_channel(), out var feedValue)) return feedValue;
            var ch = Current();
            if (ch is null) return null;
            return ch.Anchor + LedgerDeltaBetween(ch.AnchorUtc, DateTime.MaxValue);
        }
    }

    /// <summary>Untracked rows discovered since the current log session started (display scope);
    /// the full capped list lives in wallet.json.</summary>
    public IReadOnlyList<UntrackedEntry> SessionUntracked
    {
        get
        {
            if (_sessionStartUtc is not { } start) return Array.Empty<UntrackedEntry>();
            var ch = Current();
            if (ch is null) return Array.Empty<UntrackedEntry>();
            return ch.Untracked.Where(u => u.Utc >= start).ToList();
        }
    }

    // A typed balance is a correction, never activity: no row, ever (ruling 3, spec 11.1). The
    // typed figure came off the game screen, which already reflects every settled trade, so the
    // anchor instant is the newest settlement (or the session start) - re-subtracting a trade
    // the player already sees in their balance would double count it.
    public void SetManualBalance(long balance)
    {
        var txs = _profit.Ledger.Transactions;
        var anchorUtc = txs.Count > 0 ? txs[^1].TimestampUtc : _sessionStartUtc ?? DateTime.UtcNow;
        var ch = CurrentOrCreate();
        ch.Anchor = balance;
        ch.AnchorUtc = anchorUtc;
        ch.Source = "Manual";
        _pendingTrusted.RemoveAll(p => p.Wallet == ch);   // the typed balance is newer than any of them
        Logger.Info("[WALLET] manual balance set");
        QueueFlush();
    }

    // The reconciliation entry point (spec 11.2); WalletCapture calls it on a confirmed burst.
    public void OnBalanceCaptured(long balance, DateTime triggerUtc, DateTime captureUtc)
    {
        var ch = Current();
        if (ch is null)
        {
            ch = CurrentOrCreate();
            ch.Anchor = balance;
            ch.AnchorUtc = captureUtc;
            ch.Source = "Ocr";
            Logger.Info("[WALLET] reconcile first anchor");
            QueueFlush();
            return;
        }

        var estimateAtCapture = ch.Anchor + LedgerDeltaBetween(ch.AnchorUtc, captureUtc);
        var unexplained = balance - estimateAtCapture;

        // Partial-read guard (live failure 2026-08-06 16:44): a value whose digits are a strict
        // prefix of the estimate's digits is an animation-truncated read, not money. A real
        // balance landing exactly on a proper digit prefix of itself is effectively impossible;
        // rejecting changes nothing and the next burst carries the true value.
        if (IsStrictDigitPrefix(balance, estimateAtCapture))
        {
            Logger.Info("[WALLET] reconcile rejected partial read");
            return;
        }

        if (TradeRacesTheCapture(triggerUtc, captureUtc))
        {
            Logger.Info("[WALLET] reconcile skipped-race");
        }
        else if (unexplained != 0)
        {
            // Completions pay in, never out: only income asks the log for a name. The window is
            // the span the unexplained money accumulated over, previous anchor to this capture.
            var label = unexplained > 0 ? CompletionLabel(ch.AnchorUtc, captureUtc) : null;
            ch.Untracked.Add(new UntrackedEntry { Utc = captureUtc, Amount = unexplained, Label = label });
            while (ch.Untracked.Count > WalletStore.UntrackedCap) ch.Untracked.RemoveAt(0);
            Logger.Info($"[WALLET] reconcile recorded {(unexplained > 0 ? "income" : "purchase")}");
            if (label is not null) Logger.Info($"[WALLET] income attributed: \"{label}\"");
            if (unexplained < 0) Logger.Info("[WALLET] residual after purchases");

            // An over-counted purchase (a refusal we never saw, a phantom buy line) can push
            // unexplained positive even though the money never actually came in, and land in the
            // income branch above with a real contract name attached. This does not change that
            // behaviour; it only makes the failure mode visible in the log.
            var purchaseDelta = _profit.Purchases.SettledDeltaBetween(ch.AnchorUtc, captureUtc);
            if (unexplained > 0 && purchaseDelta != 0)
                Logger.Info("[WALLET] positive residual with purchases in window");
        }
        else
        {
            Logger.Info("[WALLET] reconcile none");
        }

        ch.Anchor = balance;
        ch.AnchorUtc = captureUtc;
        ch.Source = "Ocr";
        QueueFlush();
    }

    /// <summary>A balance read from the game's own telemetry, exact by definition. It is shown at once
    /// while the feed is live, and compared with the ledger after TrustedSettleDelay. The first value of
    /// a channel becomes its anchor at once, because a first anchor never adds a row. firstOfConnection
    /// marks a value that follows a break in the feed. 0 means unknown and is ignored. Call it on the
    /// UI thread, on change only: each reconcile saves the wallet file.</summary>
    public void OnTrustedBalance(long balance, DateTime utc, bool firstOfConnection)
    {
        if (balance == 0) return;
        _feedValues[_channel()] = balance;
        if (Current() is { } ch)
        {
            var change = new TrustedChange { Wallet = ch, Balance = balance, Utc = utc, First = firstOfConnection };
            _pendingTrusted.Add(change);
            _trustedScheduler(TrustedSettleDelay, () => ReconcileTrusted(change));
        }
        else
        {
            Logger.Info("[WALLET] trusted reconcile first anchor");
            AnchorTrusted(CurrentOrCreate(), balance, utc);
        }
        if (_trustedLive) Changed?.Invoke();
    }

    /// <summary>True while the feed is live: Estimate then shows the newest feed value instead of the
    /// anchor plus the ledger.</summary>
    public void SetTrustedLive(bool live)
    {
        if (_trustedLive == live) return;
        _trustedLive = live;
        Changed?.Invoke();
    }

    // The value is exact, so the partial-read check does not apply, and the delay already covers a log
    // line that arrives late, so the race guard does not apply either.
    private void ReconcileTrusted(TrustedChange change)
    {
        if (_tailBehind && _pendingTrusted.Contains(change))
        {
            Logger.Info("[WALLET] trusted reconcile waiting for Game.log");
            _waitingForTail.Add(change);
            return;
        }
        if (!_pendingTrusted.Remove(change))
        {
            Logger.Info("[WALLET] trusted reconcile dropped (balance typed)");
            return;
        }

        var (ch, balance, utc, first) = (change.Wallet, change.Balance, change.Utc, change.First);
        if (_channel() != ch.Channel)
        {
            Logger.Info("[WALLET] trusted reconcile dropped (channel changed)");
            return;
        }

        // A screen capture moved the anchor past this change during the delay. The newer anchor already
        // contains it, so comparing would add a false row and move the anchor back.
        if (utc <= ch.AnchorUtc)
        {
            Logger.Info("[WALLET] trusted reconcile dropped (older than the anchor)");
            return;
        }

        var unexplained = balance - (ch.Anchor + LedgerDeltaBetween(ch.AnchorUtc, utc));
        if (unexplained == 0)
        {
            Logger.Info("[WALLET] trusted reconcile none");
        }
        else
        {
            // After a break the difference can hold any number of events, so the row says how long
            // the break was and never names a contract.
            var label = first ? $"Since the last reading, {WalletDisplay.AgeText(utc - ch.AnchorUtc)} ago"
                      : unexplained > 0 ? CompletionLabel(ch.AnchorUtc, utc)
                      : null;
            ch.Untracked.Add(new UntrackedEntry { Utc = utc, Amount = unexplained, Label = label });
            while (ch.Untracked.Count > WalletStore.UntrackedCap) ch.Untracked.RemoveAt(0);
            Logger.Info("[WALLET] trusted reconcile "
                + (first ? "gap" : unexplained > 0 ? "recorded income" : "recorded purchase"));
        }
        AnchorTrusted(ch, balance, utc);
    }

    private void AnchorTrusted(WalletChannelState ch, long balance, DateTime utc)
    {
        ch.Anchor = balance;
        ch.AnchorUtc = utc;
        ch.Source = "Telemetry";
        QueueFlush();
    }

    // Timers with the same delay fire in the order they were started, so changes reconcile in arrival
    // order.
    private static void RunAfter(TimeSpan delay, Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null) { action(); return; }
        _ = new System.Windows.Threading.DispatcherTimer(delay,
            System.Windows.Threading.DispatcherPriority.Background,
            (sender, _) =>
            {
                ((System.Windows.Threading.DispatcherTimer)sender!).Stop();
                action();
            }, dispatcher);
    }

    private static bool IsStrictDigitPrefix(long value, long reference)
    {
        var v = Math.Abs(value).ToString(CultureInfo.InvariantCulture);
        var r = Math.Abs(reference).ToString(CultureInfo.InvariantCulture);
        return v.Length < r.Length && r.StartsWith(v, StringComparison.Ordinal);
    }

    // Unvoided settlements with AnchorUtc < t <= endUtc, signed (sell in, buy out).
    private long LedgerDeltaBetween(DateTime afterUtc, DateTime endUtc)
    {
        long sum = 0;
        foreach (var tx in _profit.Ledger.Transactions)
        {
            if (tx.Voided is not null) continue;
            if (tx.TimestampUtc <= afterUtc || tx.TimestampUtc > endUtc) continue;
            sum += tx.Kind == TransactionKind.Sell ? tx.Amount : -tx.Amount;
        }
        return sum + _profit.Purchases.SettledDeltaBetween(afterUtc, endUtc);
    }

    // True when the scanned pixels and the ledger could straddle the same kiosk event. A voided
    // trade reaches further back: its void response landed up to a void-window after the request.
    // A settled shop purchase gets the same plain-floor check as a settled trade (spec 11.3 applies
    // equally: an 11,000 aUEC kiosk buy two seconds before the capture is exactly this race). A
    // refused purchase is excluded rather than given its own extended window: SettledDeltaBetween
    // already skips refused rows, so they contribute nothing to the delta and cannot be the cause
    // of a mismatch this guard exists to catch.
    private bool TradeRacesTheCapture(DateTime triggerUtc, DateTime captureUtc)
    {
        var plainFloor = triggerUtc - RaceGuard;
        var voidedFloor = plainFloor - SessionLedger.VoidWindow;
        foreach (var tx in _profit.Ledger.Transactions)
        {
            if (tx.TimestampUtc > captureUtc) continue;
            var floor = tx.Voided is null ? plainFloor : voidedFloor;
            if (tx.TimestampUtc >= floor) return true;
        }
        foreach (var p in _profit.Purchases.Purchases)
        {
            if (p.Refused is not null) continue;
            if (p.TimestampUtc > captureUtc) continue;
            if (p.TimestampUtc >= plainFloor) return true;
        }
        return false;
    }

    public void Ingest(GameLogEntry e)
    {
        if (_sessionStartUtc is null) TryLatchSession(e.Raw);
        if (WalletOcrTrigger.TryParseContractComplete(e.Raw, out var name, out var utc))
        {
            lock (_completionsLock)
            {
                _completions.Add((utc, name));
                while (_completions.Count > CompletionMemory) _completions.RemoveAt(0);
            }
        }
    }

    // A completion the anchored balance already contained explains nothing, so the window opens
    // strictly after the anchor. One hit names the row; several only count (naming one of them
    // would be a guess); none stays the plain untracked row.
    private string? CompletionLabel(DateTime anchorUtc, DateTime captureUtc)
    {
        List<string> hits;
        lock (_completionsLock)
        {
            hits = _completions.Where(c => c.Utc > anchorUtc && c.Utc <= captureUtc)
                               .Select(c => c.Name).ToList();
        }
        return hits.Count switch
        {
            0 => null,
            1 => hits[0],
            _ => $"{hits.Count} contracts completed",
        };
    }

    // New SC session (Game.log reset): the anchor survives (money does not reset with the log),
    // only the display-scope latch rolls.
    public void Reset()
    {
        Flush();
        _sessionStartUtc = null;
        Changed?.Invoke();
    }

    internal void OnFeedStarted(string path, bool willReplayToMe)
    {
        bool newFile = !string.Equals(path, _feedPath, StringComparison.OrdinalIgnoreCase);
        _feedPath = path;
        // Also when the replay goes to another consumer: new lines are read only after that history.
        _tailBehind = true;
        if (willReplayToMe || newFile) Reset();
    }

    // Every line that the feed routed to the profit tracker has reached it before CaughtUp is raised.
    // A re-read that goes only to the log monitor window gives the profit tracker none of the replayed
    // lines, so a trade it had not read before that re-read stays unbooked.
    internal void OnFeedCaughtUp()
    {
        _tailBehind = false;
        var waiting = _waitingForTail.ToList();
        _waitingForTail.Clear();
        foreach (var change in waiting) ReconcileTrusted(change);
    }

    private void OnProfitChanged() => Changed?.Invoke();

    private WalletChannelState? Current()
    {
        var channel = _channel();
        return _state.Channels.FirstOrDefault(c => c.Channel == channel);
    }

    private WalletChannelState CurrentOrCreate()
    {
        var existing = Current();
        if (existing is not null) return existing;
        var created = new WalletChannelState { Channel = _channel() };
        _state.Channels.Add(created);
        return created;
    }

    private void TryLatchSession(string raw)
    {
        if (raw.Length < 26 || raw[0] != '<' || raw[25] != '>') return;
        if (!DateTimeOffset.TryParseExact(raw.Substring(1, 24), "yyyy-MM-dd'T'HH:mm:ss.fff'Z'",
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dto))
            return;
        _sessionStartUtc = dto.UtcDateTime;
    }

    private void QueueFlush()
    {
        if (_flushPending) return;
        _flushPending = true;
        if (_flushScheduler is not null) { _flushScheduler(Flush); return; }
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null) { Flush(); return; }
        dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, (Action)Flush);
    }

    private void Flush()
    {
        if (!_flushPending) return;
        _flushPending = false;
        WalletStore.Save(_walletPath, _state);
        Changed?.Invoke();
    }

    public void Dispose()
    {
        Flush();
        _feed.CaughtUp -= OnFeedCaughtUp;
        _profit.Changed -= OnProfitChanged;
        _sub?.Dispose();
        _sub = null;
        if (_ownsFeed) _feed.Dispose();
    }
}
