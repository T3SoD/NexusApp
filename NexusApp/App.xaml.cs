using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using NexusApp.Services;
using NexusApp.Services.Map;
using NexusApp.Services.Telemetry;

namespace NexusApp;

public partial class App : Application
{
    public static DataService Data { get; private set; } = null!;
    public static SettingsService Settings { get; private set; } = null!;

    // The app's ONE Game.log tail (one timer, one file position, one process probe). The blueprint
    // session, the haul tracker and the shard tracker are all consumers of it.
    public static GameLogFeed GameLogFeed { get; private set; } = null!;

    // BETA: shared Game.log blueprint-watch session (standalone window + overlay STATS tab).
    public static GameLogSession GameLog { get; private set; } = null!;

    /// <summary>Blueprint Network store (network.db) - imported members, their owned blueprints, and groups.</summary>
    public static NetworkStore Network { get; private set; } = null!;

    // BETA: cargo-hauling tracker (shared Game.log tail, decoupled from the blueprint session).
    public static HaulTracker Hauls { get; private set; } = null!;

    // Server/shard tracker (shared Game.log tail, always on; rolling history persisted to settings).
    public static ShardTracker Shards { get; private set; } = null!;

    // Trading tab: last-known-location timeline (shared Game.log tail, always on). Sparse by
    // nature - see LocationTracker's own doc comment. Not persisted (rebuilt from the current
    // Game.log's replay on every start, same rationale as Shards).
    public static LocationTracker Locations { get; private set; } = null!;

    // Session profit tracker (issue #39): commodity-kiosk buys/sells from the shared Game.log
    // tail. The live ledger rebuilds from the current log's replay; finished sessions persist as
    // per-channel summaries (profit_history.json).
    public static ProfitTracker Profit { get; private set; } = null!;

    // Contract OCR scanner: reads the in-game Contracts panel and enriches the active haul record.
    public static ContractOcrService ContractOcr { get; private set; } = null!;
    public static ContractScanner ContractScan { get; private set; } = null!;

    // Wallet OCR (issue #39 follow-on): the mobiGlas trigger line starts a burst that reads the
    // configured wallet region; a confirmed balance re-anchors the wallet tracker, which owns the
    // estimate and the untracked delta rows.
    public static WalletOcrService WalletOcr { get; private set; } = null!;
    public static bool WalletScreenReaderReady => Settings.Current.WalletOcrEnabled && WalletOcr.HasRegion;
    public static WalletCapture WalletCap { get; private set; } = null!;
    public static WalletTracker Wallet { get; private set; } = null!;

    // Read-only connection to the telemetry service of the game: connection state and aUEC balance.
    public static TelemetryService Telemetry { get; private set; } = null!;
    public static AutoLoadTracker AutoLoad { get; private set; } = null!;

    // Accepted-route matching (trade/cargo fusion spec 2026-08-09, task D3): binds a matched buy or
    // sell to an accepted route (AppSettings.PinnedRoutes) and corrects its quantity/cost, or its
    // Stage, from what the log actually shows. See RouteMatcher for the heuristic itself.
    public static AcceptedRouteTracker AcceptedRoutes { get; private set; } = null!;
    /// <summary>Box sizes learned from commodity kiosks, preferred over UEX's per-commodity list.</summary>
    public static KioskBoxSizeStore KioskBoxes { get; private set; } = null!;
    private static KioskBoxTracker? _kioskBoxTracker;

    // Auto-update state machine (checks, downloads, installs). Created right after Settings
    // so the consent gate and throttle read real values; inert in the demo profile.
    public static UpdateService Update { get; private set; } = null!;

    // Live UEX market data (the hourly fetch cycle + in-memory snapshot). Created right after
    // Update so the consent gate and throttle read real values; inert in the demo profile.
    public static MarketDataService Market { get; private set; } = null!;

    // SCT (SC Trade Tools) second-source cache. Inert unless Settings.Current.MarketDataEnabled
    // is true (owner-only Admin toggle, Task 9) - Start() itself checks the flag first.
    public static SctMarketService Sct { get; private set; } = null!;

    // The app's ONE geometry catalog: every named object across Stanton, Pyro and Nyx with real
    // positions, hierarchy and UEX terminal joins. Promoted to app-level 2026-08-01 (app review):
    // it used to be a private field of the lazily-created MAP page while TRADE loaded a SECOND,
    // near-duplicate catalog of its own, so nothing else in the app could ask where anything is.
    // Immutable and read-only once loaded, so one instance is safely shared by every consumer.
    public static Services.Map.MapCatalog Map { get; private set; } = null!;

    // "Where is the player, and how far is that from X" - the small seam over Map + Locations that
    // makes live position usable by any surface instead of only the two views that happened to hold
    // a LocationTracker reference. Current == null is a first-class "we do not know", which callers
    // render as silence rather than a placeholder.
    public static PlayerPlace Player { get; private set; } = null!;

    // The app version that ran LAST session (null on fresh installs), captured before this
    // session overwrites LastSeenVersion. Drives the one-time "updated to" strip.
    public static string? PreviousSessionVersion { get; private set; }

    // Set when startup recovery restored the previous version after a crashed portable swap;
    // drives the one-time swap-failed strip on Operations. Null when nothing happened.
    public static string? SwapFailedAttemptedVersion { get; private set; }

    // Diagnostic-only: logs which process takes the OS foreground (for the mid-session tab-out reports).
    private static ForegroundMonitor? _foreground;

    // Issue #29: detects a second Nexus launch (e.g. minimized and forgotten, then relaunched from the
    // desktop shortcut) and activates the already-running instance instead of opening a duplicate main
    // window. Scoped per profile (live vs --demo-profile) rather than one global name, because the
    // Admin demo profile kit deliberately runs a second NexusApp.exe alongside the live instance for
    // screenshots (DemoProfile.StartDemoInstance) - that second process must be its own primary, not a
    // "duplicate" of the live one. Disposed in OnExit for the primary path; the second-instance
    // early-exit path (below, in OnStartup) disposes it itself before Shutdown, since that path never
    // reaches the rest of OnExit's usual cleanup.
    private static SingleInstanceGuard? _singleInstance;

    // 0 until an unhandled-exception handler owns the crash flow; later entries log and return,
    // so a render-failure exception storm can never stack dialogs or exit paths (6.2.0 field bug).
    private static int _crashHandling;

    // True while Nexus or Star Citizen holds the OS foreground; false means OCR auto-scans are paused.
    // Status indicators read this (and subscribe to the event) to show the paused (yellow) state.
    public static bool IsForegroundRelevant => _foreground?.IsRelevantForeground ?? true;
    public static event System.Action<bool>? ForegroundRelevanceChanged;

    // Single source of truth for the yellow contract-detection box visibility, so the main Cargo Hauling
    // page, the overlay HAULING tab, and the MainWindow indicator all agree. Writers call
    // SetContractBoxVisible; readers subscribe to ContractBoxVisibilityChanged + re-sync their toggle.
    public static bool ContractBoxVisible { get; private set; }
    public static event System.Action<bool>? ContractBoxVisibilityChanged;
    public static void SetContractBoxVisible(bool on)
    {
        if (ContractBoxVisible == on) return;
        ContractBoxVisible = on;
        ContractBoxVisibilityChanged?.Invoke(on);
    }

    // Component labels: single write path so the Settings pills and every open surface
    // rendering component names repaint together instead of waiting for their next rebuild.
    public static event System.Action<ComponentLabelScope, string>? ComponentLabelsChanged;
    public static void SetComponentLabels(ComponentLabelScope scope, string source)
    {
        if (ComponentLabelMode.Parse(Settings.Current.ComponentLabels) == scope) return;
        Settings.Current.ComponentLabels = ComponentLabelMode.ToStored(scope);
        Settings.Save();
        Logger.Info($"[UI] component labels: {ComponentLabelMode.Label(scope)} ({source})");
        ComponentLabelsChanged?.Invoke(scope, source);
    }

    // Ghost mode (issue #27): single write path so the Settings page toggle, the rail's
    // gear flyout, and the overlay window itself can never disagree. Writers call
    // SetOverlayGhostMode; the overlay subscribes and applies the chrome swap.
    public static event System.Action<bool, string>? OverlayGhostModeChanged;
    public static void SetOverlayGhostMode(bool on, string source)
    {
        if (Settings.Current.OverlayGhostMode == on) return;
        Settings.Current.OverlayGhostMode = on;
        Settings.Save();
        Logger.Info($"[WIN] Overlay ghost mode: {(on ? "on" : "off")} ({source})");
        OverlayGhostModeChanged?.Invoke(on, source);
    }

    // SCT rides the market consent and the market clock (2026-08-03: one toggle and one refresh
    // timer cover both feeds, all or nothing). The separate SetSctDataEnabled write path
    // and SctConsentChanged broadcast are gone with the toggle that needed them: there is nothing
    // left that can turn one feed on without the other, so the two surfaces can no longer disagree.
    // Turning market data on kicks an immediate SCT fetch so the layer goes live without a restart,
    // exactly as the old enable path did - see MainWindow's consent strip.
    public static void KickSctFetch(string source)
    {
        _ = System.Threading.Tasks.Task.Run(async () =>
        {
            // Type only, no ex argument (the market/SCT layer rule): an escaping exception's
            // Message can carry a full %AppData% path, and Logger appends a passed exception
            // verbatim. RefreshAsync logs its own failures in detail; this catch is the
            // last-resort backstop for whatever escapes it.
            try { await Sct.RefreshAsync(manual: true); }
            catch (System.Exception ex) { Logger.Error($"[UI] {source}: SCT fetch failed ({ex.GetType().Name})"); }
        });
    }

    // Click-through (issue #7 setting): single write path so the Settings page row and the
    // overlay's quick-settings flyout can never disagree.
    public static event System.Action<bool>? OverlayPassThroughChanged;
    public static void SetOverlayPassThrough(bool on, string source)
    {
        if (Settings.Current.OverlayPassThroughWhenCursorHidden == on) return;
        Settings.Current.OverlayPassThroughWhenCursorHidden = on;
        Settings.Save();
        Logger.Info($"[UI] Overlay click-through when cursor hidden: {(on ? "on" : "off")} ({source})");
        OverlayPassThroughChanged?.Invoke(on);
    }

    // Called once from MainWindow.Loaded: never blocks startup, never runs without consent,
    // never in the demo profile. Every launch checks (ruling 2026-08-01 - the 24h throttle is
    // gone). Fire-and-forget is safe: CheckAsync owns all its failure paths and reports
    // through State/Changed.
    public static void MaybeStartUpdateCheck()
    {
        if (!UpdateService.ShouldAutoCheck(Settings.Current.UpdateCheckEnabled, AppPaths.IsDemoProfile)) return;
        _ = Update.CheckAsync(manual: false);
    }

    // True when this process was started by CrashGuard's auto-relaunch (render-thread-failure
    // recovery), keyed on the relaunch argument. The Operations HUB strip reads it so the relaunch
    // notice only ever shows on a relaunch start (a manual restart never trips it).
    public static bool RelaunchedThisSession { get; private set; }

    // Reports the process's live DPI-awareness so nexus.log can confirm the shipped exe is actually
    // Per-Monitor V2 (issue #6) - DPI awareness is an embedded runtime property the CI compile can't verify.
    [DllImport("user32.dll")] private static extern IntPtr GetThreadDpiAwarenessContext();
    [DllImport("user32.dll")] private static extern bool AreDpiAwarenessContextsEqual(IntPtr a, IntPtr b);
    private static readonly IntPtr DPI_PMV2   = (IntPtr)(-4);
    private static readonly IntPtr DPI_PM     = (IntPtr)(-3);
    private static readonly IntPtr DPI_SYSTEM = (IntPtr)(-2);
    private static string DpiAwarenessLabel()
    {
        try
        {
            var ctx = GetThreadDpiAwarenessContext();
            if (AreDpiAwarenessContextsEqual(ctx, DPI_PMV2))   return "Per-Monitor V2";
            if (AreDpiAwarenessContextsEqual(ctx, DPI_PM))     return "Per-Monitor";
            if (AreDpiAwarenessContextsEqual(ctx, DPI_SYSTEM)) return "System";
            return "Unaware/Unknown";
        }
        catch { return "unknown"; }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        // Shown only for the APP-BUG bucket: render/display failures divert to CrashGuard's
        // system-side dialog before this text is ever used, so the wording can honestly own
        // the crash and pitch the snapshot (the classification pairing lives in CrashGuard).
        const string crashMessage =
            "Nexus hit an unexpected error and needs to close.\n\n" +
            "This looks like a bug in Nexus itself, and the file below is exactly what gets it fixed.\n\n" +
            "Details have been saved to:\n%AppData%\\NexusApp\\logs\\nexus.log\n\n" +
            "To help: reopen Nexus, go to Settings (cog) > Diagnostics, click \"Save snapshot\", " +
            "and send the file to T3SoD on Discord, or attach it to a GitHub issue:\n" +
            "https://github.com/T3SoD/NexusApp/issues";

        DispatcherUnhandledException += (s, ex) =>
        {
            // Swallow FIRST: when the render thread is dead, more exceptions arrive while the
            // first is still being handled, and one escaping mid-dialog is what killed 6.2.0
            // in the field (the crash MessageBox pumped messages and died).
            ex.Handled = true;
            Logger.Error("Unhandled UI exception", ex.Exception);
            if (Interlocked.Exchange(ref _crashHandling, 1) != 0) return;
            if (CrashGuard.IsRenderThreadFailure(ex.Exception))
                CrashGuard.ExitForRenderThreadFailure();          // no UI: exit + auto-relaunch
            else
            {
                // Explicit bucket line so triage never has to re-derive the classification
                // from the stack (the render bucket logs its own line in CrashGuard).
                Logger.Error("[WIN] crash class: app exception - showing crash dialog and exiting");
                CrashGuard.ShowCrashMessageAndExit(crashMessage); // native dialog off-thread, then exit
            }
        };

        AppDomain.CurrentDomain.UnhandledException += (s, ex) =>
        {
            var exception = ex.ExceptionObject as Exception;
            Logger.Error("Unhandled non-UI exception", exception);
            // Fires on arbitrary threads; the native off-thread dialog is safe here (it is the
            // WPF dispatcher-pumped MessageBox that killed 6.2.0, not a Win32 one). Only the
            // render-death path stays dialog-free, taking exit + relaunch instead.
            if (Interlocked.Exchange(ref _crashHandling, 1) != 0) return;
            if (CrashGuard.IsRenderThreadFailure(exception))
                CrashGuard.ExitForRenderThreadFailure();
            else
            {
                Logger.Error("[WIN] crash class: app exception - showing crash dialog and exiting");
                CrashGuard.ShowCrashMessageAndExit(crashMessage);
            }
        };

        // Single-instance check: as early as practical, before any other startup work, so a second
        // launch never touches Settings/DB/services and never flashes a second window. Scoped per
        // profile (see the field's doc comment above) so the demo-profile launcher is never mistaken
        // for a duplicate live instance.
        var instanceSuffix = AppPaths.IsDemoProfile ? ".Demo" : ".Live";
        _singleInstance = new SingleInstanceGuard(
            SingleInstanceGuard.DefaultMutexName + instanceSuffix,
            SingleInstanceGuard.DefaultActivateEventName + instanceSuffix);
        if (!_singleInstance.TryAcquirePrimary())
        {
            Logger.Info("[WIN] another instance is running, activating it and exiting");
            // Signal regardless of whether the primary is actually listening yet (a razor-thin
            // startup race): this instance's job is done either way - if the race is lost, the
            // primary simply doesn't restore itself that one time, it does not hang here.
            _singleInstance.SignalPrimary();
            _singleInstance.Dispose();
            // Environment.Exit, NOT Shutdown()/return: live-tested and disproven that Shutdown()
            // suppresses the StartupUri window. WPF's DoStartup calls OnStartup (this override,
            // which never reaches base.OnStartup on this path) and then unconditionally proceeds to
            // build the StartupUri window regardless of whether Shutdown() was called from inside
            // OnStartup - Shutdown() only short-circuits the LATER "keep running" checks (last
            // window closed / main window closed), it does not cancel a startup already in
            // progress. The result was MainWindow's ctor running against services that were never
            // initialized on this path (Settings, Data, etc. all still null), throwing and hitting
            // the crash dialog instead of exiting quietly. Environment.Exit(0) is the same hard-exit
            // already used by CrashGuard's terminal paths, which document the same bypass-OnExit
            // tradeoff: correct here too, since this instance owns no services or resources yet for
            // OnExit to clean up. Logger.Write is a synchronous File.AppendAllText under a lock (see
            // Logger.cs), not buffered, so the line above is already on disk before Exit runs.
            Environment.Exit(0);
        }
        _singleInstance.StartActivationListener(() =>
        {
            Logger.Info("[WIN] second-instance activation signal received");
            Dispatcher.BeginInvoke(new Action(RestoreMainWindow));
        });

        Logger.Info($"[WIN] Nexus {AppInfo.Version} starting");
        Logger.Info($"[WIN] Distribution: {AppInfo.Distribution}");
        if (AppPaths.IsDemoProfile)
        {
            Logger.Info("[WIN] Nexus starting in demo profile mode");
            // Normally the live instance seeds before launching, but a direct
            // "NexusApp.exe --demo-profile" start must work too. Idempotent.
            try { DemoProfile.EnsureSeeded(AppPaths.Root); }
            catch (Exception ex) { Logger.Error("[WIN] demo mode: seeding failed; continuing with an empty profile", ex); }
        }
        Logger.Info($"[WIN] process DPI awareness: {DpiAwarenessLabel()}");
        GpuInfo.LogAdapters();
        // Keyed on the relaunch argument, not marker freshness: a manual restart within the
        // loop-guard window must not be mislabeled as an auto-relaunch in diagnostics.
        RelaunchedThisSession = RelaunchNotice.WasAutoRelaunched(e.Args);
        if (RelaunchedThisSession)
            Logger.Info("[WIN] auto-relaunched after a render thread failure (display connection lost, usually the game crashing or quitting)");
        RegisterInteractionLogging();
        _foreground = new ForegroundMonitor();
        _foreground.RelevanceChanged += OnForegroundRelevanceChanged;
        _foreground.Start();
        SystemEventBreadcrumbs.Start();

        // One-time migration of user data from the old %AppData%\Nexus_v4 folder
        // (pre-5.0.1) to the version-neutral %AppData%\NexusApp, so upgraders
        // keep their settings, work orders and history. Runs before anything reads.
        if (!AppPaths.IsDemoProfile) SettingsService.MigrateLegacyAppData();
        Settings = new SettingsService();
        // Demo isolation includes the Game.log source; see DemoProfile.PinGameLogPath.
        if (AppPaths.IsDemoProfile)
            Settings.Current.GameLogPath = DemoProfile.PinGameLogPath(Settings.Current.GameLogPath, AppPaths.Root);
        // A render-relaunch start records when it happened (UTC) so Settings > Diagnostics can show
        // the last automatic restart across sessions. Written after Settings loads so it persists.
        if (RelaunchedThisSession)
        {
            Settings.Current.LastAutoRelaunchUtc = DateTime.UtcNow;
            Settings.Save();
            Logger.Info("[WIN] recorded last automatic restart timestamp for Settings > Diagnostics");
        }
        NexusApp.Views.Motion.Reduced = Settings.Current.ReduceAnimations;
        // Establish the local Blueprint Network identity from first launch (not lazily at first
        // export), so the import self-skip can always recognise "you" and never double-count.
        Settings.EnsureLocalNetworkId();

        // Auto-update service + first-launch-after-update bookkeeping. The strip decision uses
        // the strictly-greater rule, so manual downgrades stay quiet; every start records the
        // running version so the next upgrade can announce itself.
        Update = new UpdateService(Settings);
        // Swap recovery MUST run before the purge: the journal decides whether updates\
        // still holds the crash-recovery zip, and the purge itself skips while one exists.
        var swapRecovery = PortableUpdater.RecoverAtStartup();
        if (swapRecovery.ShowSwapFailedNotice) SwapFailedAttemptedVersion = swapRecovery.AttemptedVersion;
        Update.PurgeStaleDownloads();
        PreviousSessionVersion = Settings.Current.LastSeenVersion;
        if (Settings.Current.LastSeenVersion != AppInfo.Version)
        {
            if (UpdateNotice.ShouldShowPostUpdateStrip(Settings.Current.LastSeenVersion, AppInfo.Version))
                Logger.Info($"[WIN] first launch after update: {Settings.Current.LastSeenVersion} -> {AppInfo.Version}");
            Settings.Current.LastSeenVersion = AppInfo.Version;
            Settings.Save();
        }

        // Market data service: loads any snapshot already on disk and kicks an auto refresh if
        // the consent toggle and the hourly throttle allow it. Inert in the demo profile.
        // Foreground-gated (2026-07-29, trading tab): reuses the existing foreground facility so
        // the hourly cycle (now including the bulk trading-tab price pull) does not poll while
        // neither Nexus nor Star Citizen has focus.
        Market = new MarketDataService(Settings, () => App.IsForegroundRelevant);
        Market.Start();

        // SCT cache: fully inert unless market data is on (Start() checks it first). Constructed
        // unconditionally so the consent flow always has a live instance to call into, exactly
        // like Market above, and foreground-gated through the same facility.
        //
        // It owns no timer. Riding Market's tick is what makes "one refresh timer" true rather
        // than merely two timers with the same interval; SCT's own 6h RefreshInterval still gates
        // each attempt, so an hourly CHECK is not an hourly FETCH.
        Sct = new SctMarketService(Settings, () => App.IsForegroundRelevant);
        Sct.Start();
        Market.AutoRefreshTick += () => Sct.MaybeAutoRefresh();

        // Compatibility escape hatch: render on the CPU instead of the GPU, for machines whose
        // game/driver crashes keep killing WPF's render thread (0x88980406). Must be set before
        // any window exists - MainWindow is created from StartupUri after OnStartup returns.
        if (Settings.Current.SoftwareRendering)
        {
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
            Logger.Info("[WIN] software (CPU) rendering enabled - GPU compositing bypassed");
        }

        // Single theme: the palette is merged statically in App.xaml
        // (Themes/Palette.Luxury.xaml); there is no picker and no runtime switch.

        base.OnStartup(e);
        Data = new DataService();
        Data.Initialize();

        // Blueprint Network store (separate db, survives the nexus.db reseed).
        Network = new NetworkStore();

        // ONE Game.log tail for the whole app: the blueprint session, the haul tracker and the
        // shard tracker all consume it, so the file is opened, read and parsed once per tick (and
        // the game's process presence probed once) instead of three times over.
        GameLogFeed = new GameLogFeed { PreferredPath = Settings.Current.GameLogPath };

        // BETA Game.log blueprint watch. Created after seed data loads (the importer needs
        // the blueprint name list). One instance app-wide, shared by the standalone monitor
        // window and the overlay STATS tab so they stay in sync. Auto-marks refresh the
        // Blueprint Library count quietly - no popups by design (toasts removed app-wide);
        // the overlay HUB's count and Collection Log carry the feedback.
        GameLog = new GameLogSession(
            () => Data.GetAllBlueprints().Select(b => b.Name),
            name => Settings.IsBlueprintOwned(name),
            (name, owned) => Settings.SetBlueprintOwned(name, owned),
            BuildLocalizationMap,
            GameLogFeed,
            ownershipRecordingEnabled: () => GameChannels.RecordsRealData(
                GameLogFeed.ActiveChannel, Settings.Current.CustomChannelRecordsBlueprints));
        // Marked/BulkOwnershipChanged: MainWindow's own ctor subscribes to these (it already owns
        // the RefreshBlueprintOwnership target), so this composition root only wires services here,
        // not the concrete view (app review, Task 9).

        // Cache the RSI handle auto-detected from Game.log (read-only) so export can pre-fill it.
        GameLog.HandleDetected += handle => Settings.SetDetectedRsiHandle(handle);

        // BETA Game.log cargo-hauling tracker, and the always-on server/shard tracker. Both attach
        // to the shared tail BEFORE it starts, and both want the current Game.log replayed from the
        // top, so a mid-session app restart rebuilds active hauls and this session's shard joins.
        // The shard tracker persists its rolling list to settings so RECENT survives relaunches.
        // No toast on HaulEnded: the startup replay re-raises last session's ended hauls, which
        // popped stale "Haul Abandoned" toasts on every launch. The Hauling tab and [HAUL] log
        // lines carry the outcome instead.
        Hauls = new HaulTracker(GameLogFeed);
        Shards = new ShardTracker(
            () => Settings.Current.RecentShards,
            list => { Settings.Current.RecentShards = list.ToList(); Settings.Save(); },
            GameLogFeed,
            channelTag: () => GameChannels.FolderName(GameLogFeed.ActiveChannel));
        Locations = new LocationTracker(GameLogFeed);
        Profit = new ProfitTracker(GameLogFeed);
        Wallet = new WalletTracker(Profit, GameLogFeed);
        // Created before the feed starts, so that its Game.log subscription sees every line.
        Telemetry = new TelemetryService(
            consent: () => Settings.Current.TelemetryEnabled,
            isDemo: () => AppPaths.IsDemoProfile,
            gameRunning: () => GameLogFeed.IsSessionLive,
            buildRoot: () => string.IsNullOrEmpty(GameLogFeed.Path) ? null : System.IO.Path.GetDirectoryName(GameLogFeed.Path),
            feed: GameLogFeed);
        // The balance subscription comes first: the wallet must hold the value before it is told that
        // the feed is live.
        Telemetry.BalanceChanged += (balance, utc, first) => Wallet.OnTrustedBalance(balance, utc, first);
        Telemetry.StateChanged += () => Wallet.SetTrustedLive(Telemetry.IsLive);
        Telemetry.Start();
        Logger.Info("[TEL] service created");
        AutoLoad = new AutoLoadTracker(Profit);
        // Kiosk box sizes (2026-08-10): the planner snaps trips to what a terminal can actually
        // sell, and UEX ships one container_sizes list per commodity that does not vary by
        // terminal. The kiosk states its own answer every time it opens, so learn it and remember
        // it. Reads the player's place at ingest time, since the log line carries none.
        KioskBoxes = new KioskBoxSizeStore();
        _kioskBoxTracker = new KioskBoxTracker(GameLogFeed, KioskBoxes,
            () => (Locations.LastKnownLocation, Locations.LastKnownUexLocation));
        // Delegates only - RouteMatcher/AcceptedRouteTracker stay WPF-free and never touch App.*
        // themselves (task D3). The commodity-id lookup reads the market snapshot's own commodity
        // list, a different UEX endpoint/vocabulary than the trade rows AcceptedRoute.CommodityName
        // was captured from, which is exactly why the matcher resolves both sides to a NAME and
        // compares those rather than trusting the stored display string to still agree.
        AcceptedRoutes = new AcceptedRouteTracker(Profit,
            () => Settings.Current.PinnedRoutes, Settings.Save,
            (label, uexLocation) => NexusApp.Views.TradeOriginResolver.TerminalIdsForLocation(
                label, Market.Snapshot?.Terminals.Rows ?? new List<MarketTerminal>(), uexLocation),
            CommodityNameCatalog.Instance.Resolve,
            id => Market.Snapshot?.Commodities.Rows.FirstOrDefault(c => c.Id == id)?.Name);

        // Geometry + the player-position seam. Created right after Locations because PlayerPlace
        // reads both. Loading the catalog here rather than in a page constructor is the whole point:
        // it is ~135 KB of embedded JSON parsed once at startup instead of once per page that wants
        // a position, and it means Operations, the overlay and the Codex can consult it at all.
        Map = Services.Map.MapCatalog.LoadEmbedded();
        Player = new PlayerPlace(Map, Locations);
        Logger.Info($"[MAP] geometry catalog loaded: {Map.Count} objects");

        // Session Tracking + Auto-Track Blueprints are ALWAYS ON; there is no user toggle. The saved
        // Game.log path is already on the feed, so SetAutoMark(true) both enables auto-collect and
        // starts the one tail (probing common installs if no path is saved yet). The blueprint
        // consumer joins LIVE - the replay the trackers above ask for is theirs alone, so a relaunch
        // never re-collects the whole log. The path is still persisted below once resolved.
        GameLog.SetAutoMark(true);
        // GameLog.Path can sit under the user's profile (a free-text Settings override or an
        // auto-detected default install path) - redact it at the source, the same helper the
        // diagnostic snapshot uses, so it never lands unredacted in nexus.log in the first place.
        Logger.Info($"[GameLog] session tracking + auto-track always on; watching: {(string.IsNullOrEmpty(GameLog.Path) ? "<no log found yet>" : DiagnosticSnapshot.RedactUserProfile(GameLog.Path, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)))}");
        GameLog.StateChanged += () =>
        {
            Settings.Current.GameLogTrackSession = GameLog.IsRunning;
            Settings.Current.GameLogAutoTrack = GameLog.AutoMark;
            if (!string.IsNullOrEmpty(GameLog.Path)) Settings.Current.GameLogPath = GameLog.Path;
            Settings.Save();
        };

        // Contract OCR: scans the in-game Contracts panel and enriches the matching haul.
        ContractOcr = new ContractOcrService();
        if (Settings.Current.ContractRegion is { } cr) ContractOcr.SetRegion(cr.X, cr.Y, cr.Width, cr.Height);
        ContractScan = new ContractScanner(ContractOcr);
        // ContractScanner runs on a System.Timers.Timer thread; ApplyContractDetails raises Changed which
        // the overlay handles by touching WPF, so marshal onto the UI thread.
        ContractScan.ContractScanned += d => Current.Dispatcher.Invoke(() => Hauls.ApplyContractDetails(d));
        // ContractPaired (the green flash confirming an OCR pair): MainWindow's own ctor subscribes
        // to it directly (app review, Task 9) - this composition root stops reaching into the
        // concrete view.
        if (Settings.Current.AutoScanContracts) ContractScan.Start();

        // Wallet OCR: event-driven only (no polling). The burst gates itself on the toggle, a
        // configured region, and foreground relevance. It confirms a balance on a pool thread, and
        // the tracker state belongs to the UI thread, so the handler goes through the dispatcher.
        WalletOcr = new WalletOcrService();
        if (Settings.Current.WalletRegion is { } wor) WalletOcr.SetRegion(wor.X, wor.Y, wor.Width, wor.Height);
        WalletCap = new WalletCapture(GameLogFeed,
            capture: () => WalletOcr.ScanRegionTextAsync(),
            canCapture: () => WalletScreenReaderReady && IsForegroundRelevant
                && !Telemetry.IsLive,
            currentEstimate: () => Wallet.Estimate);
        WalletCap.BalanceCaptured += (balance, triggerUtc, captureUtc) =>
            Current.Dispatcher.BeginInvoke(() => Wallet.OnBalanceCaptured(balance, triggerUtc, captureUtc));
    }

    // Builds the user's customDisplay -> official localization map from their global.ini, so the
    // importer can translate blueprint names renamed by any community localization mod. The file is
    // read-only and CIG-sanctioned community localization. Uses the saved override path if set, else
    // auto-detects next to the active Game.log. Null (and a no-op) when nothing is found.
    private IReadOnlyDictionary<string, string>? BuildLocalizationMap(string logPath)
    {
        bool overridden = !string.IsNullOrWhiteSpace(Settings.Current.GlobalIniPath);
        var path = overridden
            ? Settings.Current.GlobalIniPath
            : GlobalIniReader.DeriveGlobalIniPath(logPath);
        if (string.IsNullOrEmpty(path)) { Logger.Info("[LOC] no global.ini path resolved"); return null; }

        // The path itself is never logged (it can contain a Windows username), but its ORIGIN is -
        // a stale Settings override vs a bad derivation need different fixes (issue #17 diagnostics).
        var origin = overridden ? "Settings override" : "derived from Game.log path";
        var map = GlobalIniReader.TryBuildFromFile(path, ComponentStringReference.KeyToOfficialName);
        Logger.Info(map is null
            ? $"[LOC] global.ini not found or unreadable ({origin})"
            : $"[LOC] global.ini parsed: {map.Count} custom blueprint name(s) ({origin})");
        return map;
    }

    // App-wide class handlers that log every Button click and nav (RadioButton) to nexus.log via
    // InteractionLog, so a diagnostic snapshot shows what the user was doing. Non-Button clickables
    // (overlay toggle switches, links, filter chips, the version badge) log themselves from their
    // own handlers. The 150ms scan tick is NOT logged here - it has its own sparse [SCAN]
    // breadcrumbs (start/stop + a 10s heartbeat) in ScannerService.
    private static void RegisterInteractionLogging()
    {
        EventManager.RegisterClassHandler(typeof(Button), ButtonBase.ClickEvent,
            new RoutedEventHandler((s, _) =>
            {
                if (s is not Button b) return;
                // Hud.ToggleSwitch (a Button subclass) sets Content to a layout Grid, not text, so
                // Content?.ToString() would only ever yield the type name ("System.Windows.Controls.
                // Grid") - a meaningless duplicate line, since every ToggleSwitch call site already
                // logs its own specific line from OnToggled. Skip logging here whenever the effective
                // label isn't a real string (no Name, and Content isn't itself a string).
                var label = !string.IsNullOrEmpty(b.Name) ? b.Name : b.Content as string;
                if (string.IsNullOrEmpty(label)) return;
                InteractionLog.Click(label, b);
            }));

        EventManager.RegisterClassHandler(typeof(RadioButton), ToggleButton.CheckedEvent,
            new RoutedEventHandler((s, _) =>
            {
                if (s is RadioButton rb)
                    InteractionLog.Nav((rb.Tag as string) ?? rb.Content?.ToString(), rb);
            }));
    }

    // The dispatcher-dependent half of the single-instance restore (issue #29): brings the main window
    // back from minimized/hidden and to the foreground when a second launch signals the primary. Kept
    // separate from SingleInstanceGuard (which stays WPF-free) so the guard's acquire/signal/listen
    // logic is headlessly testable - this method is the thin injected callback. Never touches the
    // OverlayWindow: if one is up mid-game, a relaunch from the desktop must not disturb it.
    private static void RestoreMainWindow()
    {
        if (Current?.MainWindow is not { } win) return;
        if (win.WindowState == WindowState.Minimized) win.WindowState = WindowState.Normal;
        if (!win.IsVisible) win.Show();
        win.Activate();
        // Reliable foregrounding trick: Activate() alone can be ignored by Windows' foreground-lock
        // rules when another process currently holds focus, so pulse Topmost to force it to the front.
        win.Topmost = true;
        win.Topmost = false;
        win.Activate();
    }

    // Pause RS + contract OCR auto-scans while neither Nexus nor Star Citizen is in front (saves CPU and
    // avoids scanning whatever app the user tabbed to); resume them when one returns to the foreground.
    private static void OnForegroundRelevanceChanged(bool relevant)
    {
        Logger.Info($"[FG] auto-scans {(relevant ? "resumed" : "paused")} (Nexus/Star Citizen {(relevant ? "in front" : "in background")})");

        // RS scanner pause/resume: MainWindow's own ctor subscribes to the ForegroundRelevanceChanged
        // event raised below for this (app review, Task 9) - this composition root stops reaching
        // into the concrete view.

        // Contract scanner: the persisted toggle is the user's intent; the gate only suspends/restores it.
        if (ContractScan is not null)
        {
            if (relevant) { if (Settings.Current.AutoScanContracts && !ContractScan.IsRunning) ContractScan.Start(); }
            else if (ContractScan.IsRunning) ContractScan.Stop();
        }

        // Notify status indicators (HUB LEDs, header SCAN chip) so they flip to/from the paused state.
        ForegroundRelevanceChanged?.Invoke(relevant);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // The clean-exit marker: a session log that just stops WITHOUT this line was killed
        // or crashed. The crash paths bypass OnExit (Environment.Exit) and log their own
        // [WIN] lines, so the distinction holds.
        Logger.Info("[WIN] Nexus closing (clean exit)");
        _singleInstance?.Dispose();
        _foreground?.Dispose();
        ContractScan?.Dispose();
        ContractOcr?.Dispose();
        WalletCap?.Dispose();
        WalletOcr?.Dispose();
        Hauls?.Dispose();
        Shards?.Dispose();
        Locations?.Dispose();
        Telemetry?.Dispose();   // before Wallet: it feeds it
        Wallet?.Dispose();   // before Profit: it reads the ledger and hangs off Profit.Changed
        AcceptedRoutes?.Dispose();   // before Profit: it hangs off Profit.TransactionParsed
        Profit?.Dispose();
        GameLog?.Dispose();
        GameLogFeed?.Dispose();   // last of the Game.log chain: its consumers detach above
        Network?.Dispose();
        Market?.Dispose();
        Sct?.Dispose();
        Data?.Dispose();
        // Portable self-swap handoff: spawn the NEW exe as the very LAST action, after every
        // settings and database write above has finished, so the two instances never overlap
        // on the same profile. Log BEFORE spawning (CrashGuard pattern): if Start throws, the
        // log must still explain what happened. Spawn success is the only health check; the
        // .old set plus the journal are the recovery story if the child dies.
        if (Update is { PendingRelaunchPath: { Length: > 0 } relaunch })
        {
            Logger.Info("[UPDATE] relaunching as the new version");
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(relaunch)
                {
                    UseShellExecute = false,
                    // A shortcut's "Start in" can point anywhere; anchor the child explicitly.
                    WorkingDirectory = System.IO.Path.GetDirectoryName(relaunch)!,
                });
            }
            catch (Exception ex)
            {
                Logger.Error("[UPDATE] couldn't relaunch after the swap; start Nexus manually from its folder", ex);
            }
        }
        base.OnExit(e);
    }
}
