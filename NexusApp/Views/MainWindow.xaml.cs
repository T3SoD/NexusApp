using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NexusApp.Models;
using NexusApp.Services;
using NexusApp.Services.Map;
using NexusApp.Services.Telemetry;
using NexusApp.ViewModels;
using static NexusApp.Views.UiHelpers;

namespace NexusApp.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private OverlayWindow? _overlay;
    private ScanIndicatorWindow? _scanIndicator;
    private bool _boxVisible = false;
    private ScanIndicatorWindow? _contractIndicator;   // separate yellow indicator for the cargo-contract region
    private bool _contractBoxVisible;

    private bool _suppressAutocomplete;

    private NetworkPage? _networkPage;   // Blueprint Network page, built lazily on first visit

    // Named chamfer for the "hero" detail panels (Codex/reference dossier + Blueprint detail): both
    // call sites are commented as matching each other, so they share one constant instead of two
    // independently hand-picked literals.
    private const double HeroChamfer = 14;

    public MainWindow()
    {
        InitializeComponent();
        AppVersionText.Text = $"App v{AppInfo.Version}";
        GameVersionText.Text = $"SC PU {GameData.Version}";
        // The Game.log chain (shards, blueprint session) is pumped by the shared feed's
        // DispatcherTimer, so it already raises on the UI thread - no marshaling, the same
        // contract App.xaml.cs and the overlay follow. Dispatcher.Invoke/BeginInvoke here is
        // reserved for genuinely background sources (ContractScanner, MarketDataService).
        // F14: the shard folded into the SESSION chip, so a shard join/leave repaints that chip
        // rather than a chip of its own.
        if (App.Shards != null) App.Shards.Changed += UpdateSessionChip;
        UpdateSessionChip();
        UpdateLocationChip();
        // LOCATION chip (F14): LocationTracker raises off the shared feed's DispatcherTimer
        // (UI thread), but BeginInvoke keeps this safe if a replay path ever raises elsewhere -
        // the same belt the overlay's own Locations subscription wears.
        if (App.Locations != null)
            App.Locations.Changed += () => Dispatcher.BeginInvoke(UpdateLocationChip);
        if (App.GameLog != null)
        {
            // UpdateLocationChip rides the session flips too (2026-08-04): its lamp folds
            // the process probe in, so game start/exit repaints it, not only a move.
            App.GameLog.StateChanged += () => { UpdateSessionChip(); UpdateLocationChip(); RefreshBlueprintTrackingLine(); };
            // The ungated belt (2026-08-17): GameLogSession swallows the feed's flip while the
            // log monitor is detached, and with the game closed no location event fires either -
            // without this, the chip could hold its live cyan through an exit in that state.
            // The same flip also drives the distance gate (D3, 2026-08-17): every player-relative
            // distance this window renders withdraws with the session, so the three market
            // surfaces repaint through the same fan-out a snapshot publish uses. Each is a no-op
            // unless its page or host is actually on screen.
            App.GameLogFeed.SessionLiveChanged += live => Dispatcher.BeginInvoke(() =>
            {
                UpdateLocationChip();
                OnMarketDataChanged();
                // The scan cards' "Best refinery" tie-break also folds the gate, but it lives
                // behind one-shot bindings on a record - only a container rebuild re-reads it
                // (this repaints the overlay's scan cards too; they share FilteredScanResults).
                _vm?.RepaintScanResults();
                Logger.Info($"[UI] distance gate: {(live ? "live" : "withheld, no session")}");
            });
            // Channel switches (LIVE <-> PTU/EPTU/etc, issue #28) don't flip IsSessionLive, so they
            // don't fire StateChanged - the SESSION chip needs its own trigger to pick up the new
            // ChipSuffix on the next Game.log channel resolve.
            App.GameLogFeed.ChannelChanged += _ => UpdateSessionChip();
            // Republished from the shared GameLogFeed (Task 5): the watcher's own diagnostic text
            // ("Waiting for file to appear: ...", "Error opening: ...") becomes the SESSION chip's
            // tooltip while it is in its "no log" state (app review, Task 10). Cached even while not
            // in that state so the very first no-log render has real text instead of the fallback.
            App.GameLog.StatusChanged += s =>
            {
                _lastGameLogStatus = s;
                if (_sessionChipNoLog) SessionChip.ToolTip = s;
            };
            App.GameLog.HandleDetected += h => { UpdateOperatorIdentity(h); RefreshApprovedTools(); RefreshOwnerTools(); };
            // Auto-mark import (a single mark, or a bulk pass from Import owned from logs) refreshes
            // the Blueprint Library's owned count + nav live. Same feed, same UI-thread contract as
            // StateChanged above - moved here from App.xaml.cs's OnStartup wiring (app review, Task 9:
            // that composition-root file no longer casts to the concrete view).
            App.GameLog.Marked += m => RefreshBlueprintOwnership();
            App.GameLog.BulkOwnershipChanged += () => RefreshBlueprintOwnership();
        }
        // SESSION chip click-through (app review, Task 10): only its "no log" state is clickable, so
        // the hover tint's entry and the navigation are gated on the flag UpdateSessionChip maintains -
        // the normal monitoring/offline states keep no click affordance. Hover mirrors the app's
        // existing chip-hover idiom (NetworkPage's SubTab/GroupChip: HighlightBrush on enter, back to
        // Bg2NavBrush on leave); the chip's own Background is that same Bg2NavBrush at rest.
        // MouseLeave resets UNCONDITIONALLY (review fix): if _sessionChipNoLog flips to false while the
        // chip is hovered (Star Citizen's log path resolves mid-hover), a leave gated on the CURRENT flag
        // would skip the reset and strand the chip tinted/looking-clickable indefinitely - Bg2NavBrush is
        // the correct rest background in every non-hover case regardless of state, so resetting it
        // unconditionally is always safe. UpdateSessionChip's non-no-log branch also resets Background
        // unconditionally, so the same flip is covered even if it happens while the mouse never leaves.
        SessionChip.MouseEnter += (_, _) =>
        {
            if (_sessionChipNoLog) SessionChip.Background = (System.Windows.Media.Brush)FindResource("HighlightBrush");
        };
        SessionChip.MouseLeave += (_, _) =>
        {
            SessionChip.Background = (System.Windows.Media.Brush)FindResource("Bg2NavBrush");
        };
        SessionChip.MouseLeftButtonUp += (_, _) =>
        {
            if (!_sessionChipNoLog) return;
            Logger.Info("[UI] Session chip: opened Settings (no Game.log)");
            OpenSettingsGameTab();
        };
        UpdateOperatorIdentity();
        RefreshApprovedTools();
        RefreshOwnerTools();
        NexusApp.Services.GatePreview.Changed += () => Dispatcher.Invoke(OnGatePreviewChanged);
        App.ContractBoxVisibilityChanged += v => Dispatcher.Invoke(() => ApplyContractBoxVisible(v));
        // When an OCR scan first pairs with a log-detected haul, confirm it with a green flash of
        // the yellow contract box (mirrors the RS scan-success flash). No popup - toasts are removed
        // app-wide by design. HaulTracker.ContractPaired fires from ApplyAndNotify, which has two
        // raiser paths, both already UI-thread by the time they get here: the OCR path
        // (ApplyContractDetails, reached via App's own Dispatcher.Invoke around it) and the ordinary
        // Game.log path (TryApplyPending, reached via Ingest off the shared GameLogFeed, whose
        // DispatcherTimer sourcing is documented UI-thread at GameLogFeed.cs - "Events are raised
        // from the watcher's DispatcherTimer, i.e. on the UI thread"). No extra wrap needed here
        // (moved from App.xaml.cs's OnStartup wiring, app review Task 9; the Task 5 marshaling rule
        // already treats a same-thread re-wrap as redundant).
        App.Hauls.ContractPaired += h => FlashContractIndicator();
        // Keeps the price surfaces current as fetch cycles land. Fired on a worker thread;
        // BeginInvoke (not Invoke) matches the SettingsPage market subscription, since
        // Market.Dispose only drains an in-flight cycle for up to 3s.
        App.Market.Changed += () => Dispatcher.BeginInvoke(OnMarketDataChanged);
        InitCodexSellToggle();
        _vm = new MainViewModel();
        DataContext = _vm;
        _vm.OcrValueReceived    += v => { _overlay?.ReceiveOcrValue(v); _scanIndicator?.FlashGreen(); };
        _vm.OcrPhaseReceived    += p => _overlay?.ReceiveScanPhase(p);
        _vm.OcrProgressReceived += c => _overlay?.ReceiveScanProgress(c);

        // RS Decoder match choreography: the scan-result surfaces are data-bound, so the reveal
        // is driven here. Watch the derived best-match for the full/settle decision, and the
        // recent-scan list for a genuine new row. Both defer to Loaded priority so the bound
        // visuals have been generated before they are animated.
        _vm.PropertyChanged += OnScanVmPropertyChanged;
        _vm.ScanHistory.CollectionChanged += OnScanHistoryChanged;

        _scanChipTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        // The status-strip refresh tick: the WALLET chip's walk across the AGING boundary, since
        // age crossing 30 min raises no event. The MARKET pill left the strip on 2026-08-10 and
        // now lives only on the Trade page, which paints it from its own rebuild.
        _scanChipTimer.Tick += (_, __) => { UpdateWalletChip(); };
        _scanChipTimer.Start();
        UpdateWalletChip();
        // A confirmed capture, an untracked row or a manual set repaints the chip immediately
        // (WalletTracker raises off the feed thread; marshal like the other chip sources).
        if (App.Wallet != null)
            App.Wallet.Changed += () => Dispatcher.BeginInvoke(UpdateWalletChip);
        // A problem strip appears and goes with the connection state.
        if (App.Telemetry != null)
            App.Telemetry.StateChanged += () => Dispatcher.BeginInvoke(RefreshTelemetryStrip);
        // Pause/resume the RS auto-scan itself on the same signal - moved from App.xaml.cs's
        // OnForegroundRelevanceChanged (app review, Task 9), unwrapped exactly as it ran there
        // (that handler called SetScanForegroundActive directly, with no Dispatcher marshal).
        App.ForegroundRelevanceChanged += relevant => SetScanForegroundActive(relevant);

        KeyPopup.Closed += (_, __) => _keyPopupClosedAt = DateTime.UtcNow;

        // Ambient HUD glyphs: each always-populated tab carries its own signature looping animation, in the
        // spirit of the RS Decoder reticle. RS Decoder keeps its reticle and Network keeps its coverage donut.
        ReferenceGlyphHost.Content = Hud.AmbientGlyph(Hud.Ambient.SpectralAssay, 36);
        BlueprintGlyphHost.Content = Hud.AmbientGlyph(Hud.Ambient.Hologram, 46);
        WorkOrderGlyphHost.Content = Hud.AmbientGlyph(Hud.Ambient.OreConveyor, 38);

        // The empty-state reticle spins only when motion is allowed; under Reduce
        // Animations it reads as a static instrument.
        if (!Motion.Reduced && ReticleRing.RenderTransform is System.Windows.Media.RotateTransform rt)
        {
            var spin = new System.Windows.Media.Animation.DoubleAnimation(0, 360, TimeSpan.FromSeconds(9))
            { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever };
            rt.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty, spin);
        }

        // Nav is the Wrist-OS app dock (mock #31): static line glyphs in chamfered dock tiles, styled in
        // GameTheme (DockTile). The old animated NavIco rail glyphs were retired with the rail.
        StartOsClock();
        DockTiles.SizeChanged += (_, _) => PositionDockSelector(false);
        Loaded += (_, _) =>
        {
            AnimateDockIn();                         // staggered tile entrance
            PositionDockSelector(false);             // place the active selector once laid out
            Hud.PulseDot(VpRunDot, true);            // breathing viewport run dot; the Operations
                                                     // LIVE badge is driven by UpdateSessionChip
        };

        RestoreWindowPosition();
        ApplyUiScale();
        UiScaleService.Changed += ApplyUiScale;
        SetActivePage("command");
        Closing += (s, e) => { SaveWindowPosition(); _vm.StopScanner(); _listTicker?.Stop(); _scanChipTimer?.Stop(); _eggTimer?.Stop(); _scanIndicator?.Close(); _contractIndicator?.Close(); };
        SourceInitialized += HookCloseButton;

        // The Codex hologram pauses when the app loses focus and resumes when it regains it -
        // an unfocused window has no business burning CPU on an ambient render loop.
        Activated   += (_, _) => _codexHologram?.Resume();
        Deactivated += (_, _) => _codexHologram?.Pause();

        BuildHistoryFilterPills();
        _vm.PropertyChanged += (s, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.HistoryFilter))
                BuildHistoryFilterPills();
        };

        RestoreScanRegion();

        // Coalesced: LoadWorkOrders (SaveWorkOrder's reseed) clears + re-adds every order, firing one
        // Reset and N Add notifications for N orders - scheduling the rebuild itself (same
        // BeginInvoke+queued-flag idiom as ScheduleWorkOrderAnimations below) collapses that storm to a
        // single rebuild instead of running the full gallery pass N+1 times per save.
        _vm.WorkOrders.CollectionChanged += (s, e) => ScheduleWorkOrderRebuild();
        // The map's MY ORDERS layer (app review G11) is built from this collection, which the map
        // page itself cannot see. Null-safe on purpose: the map page is lazy and usually does not
        // exist yet, and when it is created it builds the layer from scratch anyway.
        _vm.WorkOrders.CollectionChanged += (_, _) => Dispatcher.BeginInvoke(() => _mapPage?.RefreshLiveLayers());

        WireNavBadgeUpdates();
        WireAcceptedRouteUpdates();

        Loaded += (s, e) => MaybeShowFirstRunWizard();
        Loaded += (s, e) => App.MaybeStartUpdateCheck();
    }

    // ── Close-button behaviour (issue #46) ────────────────────────────────────────────
    // Intercepted at WM_CLOSE rather than in Closing/OnClosing, and that is the whole trick.
    // WM_CLOSE arrives ONLY from the user: the X button, the system menu, Alt+F4. WPF's own
    // Window.Close() and Application.Current.Shutdown() raise Closing DIRECTLY without ever
    // posting WM_CLOSE, so every programmatic exit already in the app (the update installer, the
    // portable self-swap, the demo-profile restart, the theme restart) passes straight through
    // untouched. Cancelling in Closing would have caught all of those too and quietly broken
    // updating, and it would also have run the Closing handler above - stopping the scanner and
    // the tickers - every time the user merely hid the window.

    private const int WM_CLOSE = 0x0010;
    private TrayIcon? _tray;

    private void HookCloseButton(object? sender, EventArgs e)
    {
        var source = (System.Windows.Interop.HwndSource?)PresentationSource.FromVisual(this);
        source?.AddHook(CloseButtonHook);
    }

    private IntPtr CloseButtonHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_CLOSE) return IntPtr.Zero;
        switch (CloseAction.Parse(App.Settings?.Current?.CloseButtonAction))
        {
            case CloseBehaviour.Minimize:
                WindowState = WindowState.Minimized;
                handled = true;
                Logger.Info("[WIN] close button: minimized instead of exiting");
                break;
            case CloseBehaviour.Tray:
                HideToTray();
                handled = true;
                break;
            default:
                break;   // Exit: fall through to the default handler and really close
        }
        return IntPtr.Zero;
    }

    /// <summary>Hides the window and parks the app in the notification area. Hide() alone removes
    /// the taskbar button, so no ShowInTaskbar juggling is needed. The overlay is deliberately left
    /// alone: hiding the desktop window is exactly what a player does mid-session, and killing
    /// their in-game HUD at that moment would be the opposite of what they asked for.</summary>
    private void HideToTray()
    {
        EnsureTray();
        Hide();
        Logger.Info("[WIN] close button: hidden to tray");

        // Once ever. An app that vanishes with no explanation reads as a crash, and the user goes
        // looking in Task Manager rather than the notification area.
        if (App.Settings?.Current is { TrayHintShown: false } s)
        {
            _tray?.ShowHint("Nexus is still running",
                "Nexus is in the notification area. Click its icon to open it, or right-click for Exit.");
            s.TrayHintShown = true;
            App.Settings.Save();
        }
    }

    private void EnsureTray()
    {
        if (_tray != null) return;
        _tray = new TrayIcon("Nexus");
        _tray.OpenRequested += RestoreFromTray;
        // A real exit: Shutdown() never posts WM_CLOSE, so this cannot be re-intercepted above.
        _tray.ExitRequested += () =>
        {
            Logger.Info("[WIN] tray menu: exit");
            _tray?.Dispose();
            _tray = null;
            Application.Current.Shutdown();
        };
        _tray.Show();
    }

    private void RestoreFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        // Same foreground-lock workaround App.RestoreMainWindow uses: Activate() alone can be
        // ignored by Windows when another process holds focus.
        Topmost = true;
        Topmost = false;
        Activate();
        Logger.Info("[WIN] restored from tray");
    }

    /// <summary>Called when the user changes the setting, so turning the tray option OFF gives the
    /// icon back immediately instead of leaving a dead one in the notification area until restart.</summary>
    internal void OnCloseBehaviourChanged(CloseBehaviour behaviour)
    {
        if (behaviour != CloseBehaviour.Tray && _tray != null)
        {
            _tray.Dispose();
            _tray = null;
        }
    }

    // Applies the persisted App scale (issue #20): scales all window content via a
    // LayoutTransform on the root Grid, and raises the window minimums so the logical layout
    // never drops below its designed 900x600 floor. The window's own Width/Height are the
    // user's actual on-screen size and are left alone.
    private void ApplyUiScale()
    {
        var k = UiScaleService.AppScale;
        UiScaleService.ApplyTransform(RootLayout, k);
        // Popups render in their own PopupRoot HWND, a separate visual tree that does not inherit
        // RootLayout's LayoutTransform, so scale their content explicitly to match the window.
        // The suggest dropdown's width is recomputed against the scaled box each time it opens
        // (BlueprintSearch_TextChanged), so only the content transform is needed here.
        if (BlueprintSuggestPopup.Child is FrameworkElement suggestChild) UiScaleService.ApplyTransform(suggestChild, k);
        if (KeyPopup.Child is FrameworkElement keyChild) UiScaleService.ApplyTransform(keyChild, k);
        MinWidth = 900 * k;
        MinHeight = 600 * k;
        if (k != 1.0) Logger.Info($"[UI] Popup scale applied: {Math.Round(k * 100)}%");
    }

    // ── First-run welcome wizard ───────────────────────────────────────────────

    private bool _firstRunChecked;

    private void MaybeShowFirstRunWizard()
    {
        if (_firstRunChecked) return;
        _firstRunChecked = true;
        if (App.Settings.Current.FirstRunComplete) return;

        App.Settings.Current.FirstRunComplete = true;
        App.Settings.Save();

        ShowTutorial();
    }

    /// <summary>Runs the welcome tour. Always shows, regardless of FirstRunComplete -
    /// the first-run gate lives in MaybeShowFirstRunWizard, while Help can replay this.
    /// Launches the modeless anchored coach-mark tour (TourController).</summary>
    public void ShowTutorial()
    {
        var tour = new TourController(this, ResolveTutorialTarget, StartScanRegionSetup);
        tour.Start();
    }

    /// <summary>Navigates to the page/overlay a tour step needs and returns the element to anchor on
    /// (null = a centered, anchorless step).</summary>
    private FrameworkElement? ResolveTutorialTarget(TutorialTarget t) => t switch
    {
        TutorialTarget.SessionPill     => SessionChip,
        // F14: the BLUEPRINTS header chip moved to the Blueprint Library, so the tour's
        // blueprint step anchors on the Library dock tile instead.
        TutorialTarget.BlueprintsPill  => NavBlue,
        TutorialTarget.AppDock         => DockTiles,
        TutorialTarget.OperationsKpis  => OperationsKpiAnchor(),
        TutorialTarget.StarmapTile     => NavMap,
        TutorialTarget.RsDecoderTile   => NavScan,
        TutorialTarget.RefineryTile    => NavWork,
        TutorialTarget.TradeTile       => NavTrade,
        TutorialTarget.HaulingTile     => NavHauling,
        TutorialTarget.NetworkTile     => NavNetwork,
        TutorialTarget.OpenOverlay     => OverlayToggleBtn,
        TutorialTarget.OverlayHub      => PrepareOverlayForTutorial("hub")?.HubTarget,
        TutorialTarget.ScanToggle      => PrepareOverlayForTutorial("scan")?.ScanToggleTarget,
        TutorialTarget.ContractRegion  => PrepareOverlayForTutorial("hauling")?.ContractRegionTarget,
        _                              => null,
    };

    // The Operations step navigates to the dashboard first, then rings its KPI row.
    private FrameworkElement? OperationsKpiAnchor()
    {
        SetActivePage("command");   // lazily creates + refreshes the dashboard
        return _commandPage?.KpiRowTarget ?? _commandPage;
    }

    private void StartScanRegionSetup()
    {
        var selector = new RegionSelectorWindow();
        selector.RegionSelected += ApplyScanRegion;
        // Opens on this window's monitor (issue #6); the surface's NEXT MONITOR button reaches
        // any other screen (issue #36).
        selector.ShowOnMonitorOf(this);
    }

    /// <summary>Ensures the overlay is open, visible, and on the requested tab for the tour.</summary>
    private OverlayWindow? PrepareOverlayForTutorial(string tab = "scan")
    {
        EnsureOverlay();
        if (_overlay == null) return null;
        if (!_overlay.IsVisible) _overlay.Show();
        switch (tab)
        {
            case "hub": _overlay.ShowHubTabForTutorial(); break;
            case "hauling": _overlay.ShowHaulingTabForTutorial(); break;
            default: _overlay.ShowScanTabForTutorial(); break;
        }
        _overlay.UpdateLayout();
        return _overlay;
    }

    // ── Nav ──────────────────────────────────────────────────────────────────

    // Wired to BOTH Click and Checked on the dock tiles: Checked also fires when the
    // tile is selected through UI Automation (accessibility tools, scripted drivers),
    // which never raises Click. The _activePage guard makes the double dispatch on a
    // plain mouse click (Checked then Click) a no-op.
    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        // Checked fires for NavCommand's IsChecked="True" DURING InitializeComponent,
        // before the page elements exist - ignore until the window is up (the ctor's
        // explicit SetActivePage("command") sets the initial page).
        if (!IsLoaded) return;
        if (sender is System.Windows.Controls.RadioButton rb && rb.Tag is string page)
            SetActivePage(page);
    }

    private string? _activePage;

    private void SetActivePage(string page)
    {
        if (page == _activePage) return;
        _activePage = page;
        _otherConsentSeenThisVisit = false;

        PageCommand.Visibility    = page == "command"    ? Visibility.Visible : Visibility.Collapsed;
        PageScan.Visibility       = page == "scan"       ? Visibility.Visible : Visibility.Collapsed;
        PageBlueprints.Visibility = page == "blueprints" ? Visibility.Visible : Visibility.Collapsed;
        PageReference.Visibility  = page == "reference"  ? Visibility.Visible : Visibility.Collapsed;
        PageWorkOrders.Visibility = page == "workorders" ? Visibility.Visible : Visibility.Collapsed;
        PageNetwork.Visibility    = page == "network"    ? Visibility.Visible : Visibility.Collapsed;
        PageHauling.Visibility    = page == "hauling"    ? Visibility.Visible : Visibility.Collapsed;
        PageGuides.Visibility     = page == "guides"     ? Visibility.Visible : Visibility.Collapsed;
        PageTrade.Visibility      = page == "trade"      ? Visibility.Visible : Visibility.Collapsed;
        PageMap.Visibility        = page == "map"        ? Visibility.Visible : Visibility.Collapsed;
        PagePlanner.Visibility    = page == "planner"    ? Visibility.Visible : Visibility.Collapsed;
        PageGridStudio.Visibility = page == "gridstudio" ? Visibility.Visible : Visibility.Collapsed;
        PageAdmin.Visibility      = page == "admin"      ? Visibility.Visible : Visibility.Collapsed;
        PageSettings.Visibility   = page == "settings"   ? Visibility.Visible : Visibility.Collapsed;

        NavCommand.IsChecked  = page == "command";
        NavScan.IsChecked     = page == "scan";
        NavBlue.IsChecked     = page == "blueprints";
        NavRef.IsChecked      = page == "reference";
        NavWork.IsChecked     = page == "workorders";
        NavNetwork.IsChecked  = page == "network";
        NavHauling.IsChecked  = page == "hauling";
        NavGuides.IsChecked   = page == "guides";
        NavTrade.IsChecked    = page == "trade";
        NavMap.IsChecked      = page == "map";
        NavPlanner.IsChecked  = page == "planner";
        NavGridStudio.IsChecked = page == "gridstudio";
        NavAdmin.IsChecked    = page == "admin";
        NavSettings.IsChecked = page == "settings";

        // Viewport (Wrist-OS launched-app window): update the module path readout and replay the boot
        // flicker + scan sweep so switching modules reads like the OS launching the app.
        if (VpModule != null) VpModule.Text = $"module://nexus/{page}";
        PlayViewportSweep();
        PositionDockSelector(true);

        Title = page switch
        {
            "command"    => "Nexus - Operations",
            "scan"       => "Nexus - RS Signal Decoder",
            "blueprints" => "Nexus - Blueprint Library",
            "reference"  => "Nexus - Mining Codex",
            "workorders" => "Nexus - Refinery Tracker",
            "network"    => "Nexus - Blueprint Network",
            "hauling"    => "Nexus - Cargo Hauling",
            "guides"     => "Nexus - Mission Guides",
            "trade"      => "Nexus - Trade",
            "map"        => "Nexus - Starmap",
            "planner"    => "Nexus - Cargo Planner",
            "gridstudio" => "Nexus - Grid Studio",
            "admin"      => "Nexus - Admin",
            "settings"   => "Nexus - Settings",
            _            => "Nexus",
        };

        if (page == "blueprints") InitBlueprintBrowse();
        if (page == "reference") { BuildFilterPills(); BuildReferenceTree(staggerEntry: true); }
        if (page != "reference") _codexHologram?.Stop();   // leaving (or never on) the Codex - stop the ambient loop
        if (page != "command") _commandPage?.ResetEntrance();   // leaving (or never on) Operations - clear the entrance flag so it replays next open
        if (page == "workorders") RebuildWorkOrderList();
        if (page == "command") { InitCommandPage(); _commandPage?.PlayEntrance(); }
        if (page == "network") InitNetworkPage();
        if (page == "hauling") InitHaulingPage();
        if (page == "guides") InitGuidesPage();
        if (page == "trade") InitTradePage();
        if (page == "map") InitMapPage();
        if (page == "planner") InitPlannerPage();
        if (page == "gridstudio") InitGridStudioPage();
        if (page == "admin") InitAdminPage();
        if (page == "settings") InitSettingsPage();
        RefreshMarketConsent();
        UpdateNavBadges();

        AnimatePageIn(page switch
        {
            "command"    => PageCommand,
            "scan"       => PageScan,
            "blueprints" => PageBlueprints,
            "reference"  => PageReference,
            "workorders" => PageWorkOrders,
            "network"    => PageNetwork,
            "hauling"    => PageHauling,
            "guides"     => PageGuides,
            "trade"      => PageTrade,
            "map"        => PageMap,
            "admin"      => PageAdmin,
            "settings"   => PageSettings,
            _            => (FrameworkElement?)null,
        });
    }

    // ── Market data consent strip ────────────────────────────────────────────
    // Every price-capable surface (RS Decoder, Mining Codex, Refinery Tracker, Trade, and the MAP
    // tab's trade layer) shares one host above the page stage, so the one-time question is asked
    // once no matter which of them the user opens first.
    private bool _marketConsentLogged;   // "shown" logged once per session, not on every page switch

    /// <summary>
    /// Fills or clears the market data consent host for the current page. Called by SetActivePage
    /// on every page switch and by the strip's own buttons, so answering collapses it immediately.
    /// The gate itself is pure (MarketNotice.ShouldShowConsent): unanswered consent only, never in
    /// the demo profile.
    /// </summary>
    private void RefreshMarketConsent()
    {
        if (MarketConsentHost == null) return;

        // "map" joins the list (B7): the MAP tab's TRADE layer is gated on exactly the same consent,
        // and until now it was the only gated surface that could not answer the question in place -
        // it just pointed at Settings while every sibling offered one click.
        var show = MarketNotice.IsPriceSurface(_activePage)
                   && MarketNotice.ShouldShowConsent(App.Settings.Current.MarketDataEnabled, AppPaths.IsDemoProfile);
        if (!show)
        {
            MarketConsentHost.Content = null;
            MarketConsentHost.Visibility = Visibility.Collapsed;
            RefreshTelemetryStrip();
            return;
        }

        if (!_marketConsentLogged)
        {
            _marketConsentLogged = true;
            Logger.Info("[NET] market consent strip shown");
        }

        var enable = Hud.StripButton(MarketNotice.ConsentEnable);
        enable.Click += (_, _) =>
        {
            App.Settings.Current.MarketDataEnabled = true;
            App.Settings.Save();
            Logger.Info("[NET] market consent: enabled");
            App.Market.MaybeAutoRefresh();
            // One consent covers both feeds now, so the SCT half has to go live on the same click
            // rather than waiting for the first hourly tick to notice.
            App.KickSctFetch("market consent");
            RefreshMarketConsent();
            RefreshCodexPrices();
            // Same fan-out reason as RefreshCodexPrices below: answering "Turn on" while standing on
            // TRADE has to repaint that page too, or all three of its flows keep showing the
            // "Turn on live market data..." message until the fetch's Changed lands.
            if (_activePage == "trade") _tradePage?.Refresh();
            // MAP needs the identical treatment for the identical reason: its TRADE layer and the
            // gated hint under SELECTION both read the consent flag, and neither repaints on its own.
            if (_activePage == "map") _mapPage?.Refresh();
        };
        var decline = Hud.StripButton(MarketNotice.ConsentDecline);
        decline.Click += (_, _) =>
        {
            App.Settings.Current.MarketDataEnabled = false;
            App.Settings.Save();
            Logger.Info("[NET] market consent: declined");
            RefreshMarketConsent();
            RefreshCodexPrices();
        };
        // Both buttons are ghost StripButtons by design (mock review ruling): the accent
        // "Turn on" from the mock is deliberately NOT copied.
        MarketConsentHost.Content = Hud.NoticeStrip(MarketNotice.ConsentEyebrow, MarketNotice.ConsentBody,
                                                    new[] { enable, decline }, onDismiss: null);
        MarketConsentHost.Visibility = Visibility.Visible;
        _otherConsentSeenThisVisit = true;
        RefreshTelemetryStrip();
        // Both answers call RefreshCodexPrices, so answering "Turn on" while standing on the Codex
        // rebuilds the dossier with its price block as soon as a snapshot exists (a cached one
        // right away, a first-ever fetch when the cycle publishes) without the user having to
        // leave and re-enter the page. The decoder line needs no equivalent: it repaints on its
        // next decode.
    }

    // ── Game telemetry strips ────────────────────────────────────────────────
    // A market or update consent strip showed during this page visit. Cleared by SetActivePage.
    private bool _otherConsentSeenThisVisit;
    private bool _telemetryConsentLogged;
    private readonly HashSet<TelemetryState> _telemetryProblemsShown = new();       // logged once per state per app run
    private readonly HashSet<TelemetryState> _telemetryProblemsDismissed = new();   // for this app run only

    /// <summary>
    /// Fills or clears the telemetry strip host: the one-time consent question, or a problem that
    /// the player must correct in the game. Operations and the market strip's pages. Called at the end
    /// of RefreshMarketConsent (so also on every page switch), on a connection state change and by
    /// the strip's own buttons. TelemetryNotice.StripFor holds the gate.
    /// </summary>
    private void RefreshTelemetryStrip()
    {
        if (TelemetryStripHost == null) return;

        // Operations hosts its own update-check question (CommandPage). Read on arrival, so it
        // still counts after the player answers it there.
        if (_activePage == "command"
            && UpdateNotice.ShouldShowConsentStrip(App.Settings.Current.UpdateCheckEnabled, AppPaths.IsDemoProfile))
            _otherConsentSeenThisVisit = true;

        var state = App.Telemetry.State;
        var choice = TelemetryNotice.StripsShowOn(_activePage)
            ? TelemetryNotice.StripFor(App.Settings.Current.TelemetryEnabled, AppPaths.IsDemoProfile,
                  _otherConsentSeenThisVisit, state, _telemetryProblemsDismissed.Contains(state))
            : TelemetryStrip.None;

        if (choice == TelemetryStrip.Consent)
        {
            if (!_telemetryConsentLogged)
            {
                _telemetryConsentLogged = true;
                Logger.Info("[TEL] consent strip shown");
            }

            var enable = Hud.StripButton(TelemetryNotice.ConsentEnable);
            enable.Click += (_, _) => AnswerTelemetryConsent(true);
            var decline = Hud.StripButton(TelemetryNotice.ConsentDecline);
            decline.Click += (_, _) => AnswerTelemetryConsent(false);
            TelemetryStripHost.Content = Hud.NoticeStrip(TelemetryNotice.ConsentEyebrow, TelemetryNotice.ConsentBody,
                                                         new[] { enable, decline }, onDismiss: null);
        }
        else if (choice == TelemetryStrip.Problem && TelemetryNotice.ProblemStrip(state) is { } problem)
        {
            if (_telemetryProblemsShown.Add(state)) Logger.Info($"[TEL] problem strip shown {state}");

            var open = Hud.StripButton(TelemetryNotice.OpenSettings);
            open.Click += (_, _) => OpenSettingsGameTab();
            TelemetryStripHost.Content = Hud.NoticeStrip(problem.Eyebrow, problem.Body, new[] { open }, onDismiss: () =>
            {
                _telemetryProblemsDismissed.Add(state);
                Logger.Info($"[TEL] problem strip dismissed {state}");
                RefreshTelemetryStrip();
            }, danger: problem.Red);
        }
        else
        {
            TelemetryStripHost.Content = null;
            TelemetryStripHost.Visibility = Visibility.Collapsed;
            return;
        }
        // Under the market strip, that strip's bottom margin is already the gap.
        var top = MarketConsentHost.Visibility == Visibility.Visible ? 0 : 16;
        TelemetryStripHost.Margin = new Thickness(20, top, 20, 0);
        TelemetryStripHost.Visibility = Visibility.Visible;
    }

    private void AnswerTelemetryConsent(bool enabled)
    {
        App.Settings.Current.TelemetryEnabled = enabled;
        App.Settings.Save();
        Logger.Info(enabled ? "[TEL] consent on" : "[TEL] consent off");
        if (enabled) App.Telemetry.Refresh();   // connect now, not at the next check
        RefreshTelemetryStrip();
    }

    // Brief holographic page-in (fade + rise) played whenever a tab becomes active, extending the
    // RS-decoder/reticle motion language to every page.
    private static void AnimatePageIn(FrameworkElement? page)
    {
        if (page == null) return;
        if (Motion.Reduced) { page.Opacity = 1; page.RenderTransform = null; return; }
        var ease = Motion.Reveal;   // exact mock page-reveal bezier (0.2,0.8,0.2,1)
        var slide = new System.Windows.Media.TranslateTransform(0, 12);
        page.RenderTransform = slide;
        page.BeginAnimation(UIElement.OpacityProperty,
            new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(Motion.PageFadeMs)) { EasingFunction = ease });
        slide.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
            new System.Windows.Media.Animation.DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(Motion.PageRiseMs)) { EasingFunction = ease });
    }

    // OS status-bar clock (Wrist-OS, mock #31): ticks the HH:mm:ss readout once a second.
    private System.Windows.Threading.DispatcherTimer? _osClockTimer;
    private void StartOsClock()
    {
        void Tick() { if (OsClock != null) OsClock.Text = DateTime.Now.ToString(App.Settings.Current.Clock24Hour ? "HH:mm:ss" : "h:mm:ss tt"); }
        Tick();
        _osClockTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _osClockTimer.Tick += (_, _) => Tick();
        _osClockTimer.Start();
    }

    // Wrist-OS launch fx: on each page switch, redraw the amber underline beneath the viewport title
    // bar with a quick left-to-right draw, so opening a module reads as a deliberate page change
    // without a full-height scan band wiping across the content.
    private void PlayViewportSweep()
    {
        if (VpUnderlineT == null) return;
        if (Motion.Reduced)
        {
            VpUnderlineT.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, null);
            VpUnderlineT.ScaleX = 1;
            return;
        }
        VpUnderlineT.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty,
            new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(300)) { EasingFunction = Motion.SlideOut });
    }

    // The currently-checked dock tile (the active module), or null during very early init.
    private System.Windows.Controls.RadioButton? ActiveDockTile()
    {
        if (NavCommand.IsChecked == true)  return NavCommand;
        if (NavScan.IsChecked == true)     return NavScan;
        if (NavWork.IsChecked == true)     return NavWork;
        if (NavRef.IsChecked == true)      return NavRef;
        if (NavBlue.IsChecked == true)     return NavBlue;
        if (NavNetwork.IsChecked == true)  return NavNetwork;
        if (NavHauling.IsChecked == true)  return NavHauling;
        if (NavGuides.IsChecked == true)   return NavGuides;
        if (NavTrade.IsChecked == true)    return NavTrade;
        if (NavMap.IsChecked == true)      return NavMap;
        if (NavPlanner.IsChecked == true)  return NavPlanner;
        if (NavGridStudio.IsChecked == true) return NavGridStudio;
        if (NavAdmin.IsChecked == true)    return NavAdmin;
        if (NavSettings.IsChecked == true) return NavSettings;
        return null;
    }

    // Slide the single amber selector bar to the active dock tile (mock #31's layoutId bar). Re-runs on
    // page switch, dock resize, and load; defers until the tile is laid out so the math is valid.
    private void PositionDockSelector(bool animated)
    {
        var tile = ActiveDockTile();
        if (tile == null || DockTiles == null || DockSelector == null || DockSelectorT == null) return;
        if (!tile.IsLoaded || tile.ActualHeight < 1)
        {
            Dispatcher.BeginInvoke(new Action(() => PositionDockSelector(animated)),
                System.Windows.Threading.DispatcherPriority.Loaded);
            return;
        }
        const double inset = 7;
        double top = tile.TransformToVisual(DockTiles).Transform(new System.Windows.Point(0, 0)).Y;
        double targetY = top + inset;
        DockSelector.Height = Math.Max(8, tile.ActualHeight - inset * 2);
        DockSelector.Opacity = 1;
        if (animated && !Motion.Reduced)
        {
            DockSelectorT.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
                new System.Windows.Media.Animation.DoubleAnimation(targetY, TimeSpan.FromMilliseconds(280))
                { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } });
        }
        else
        {
            DockSelectorT.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, null);
            DockSelectorT.Y = targetY;
        }
    }

    // Staggered entrance for the dock tiles on first show (slide in from the left + fade).
    private void AnimateDockIn()
    {
        if (DockTiles == null) return;
        if (Motion.Reduced) return;   // reduce animations: tiles just appear, no staggered slide
        int i = 0;
        foreach (var child in DockTiles.Children)
        {
            if (child is FrameworkElement fe)
            {
                var begin = TimeSpan.FromMilliseconds(70 + i * 45);
                var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
                var tt = new System.Windows.Media.TranslateTransform(-12, 0);
                fe.RenderTransform = tt;
                fe.Opacity = 0;
                fe.BeginAnimation(UIElement.OpacityProperty,
                    new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(300)) { BeginTime = begin, EasingFunction = ease });
                tt.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty,
                    new System.Windows.Media.Animation.DoubleAnimation(-12, 0, TimeSpan.FromMilliseconds(340)) { BeginTime = begin, EasingFunction = ease });
                i++;
            }
        }
    }

    private SettingsPage? _settingsPage;
    private void InitSettingsPage()
    {
        if (_settingsPage == null)
        {
            _settingsPage = new SettingsPage(ShowLogMonitor, ShowAppLogMonitor);
            PageSettings.Children.Add(_settingsPage);
        }
    }

    /// <summary>Navigate to Settings > Game (the Game.log path controls). Used by the SESSION
    /// chip's no-log click-through and the custom-channel notice on Operations (issue #28).
    /// Navigation only - each caller logs its own accurate context line before calling this,
    /// since a shared log line here would misdescribe whichever caller didn't originate it.</summary>
    public void OpenSettingsGameTab()
    {
        SetActivePage("settings");
        _settingsPage?.SwitchToGameTab();
    }

    /// <summary>Re-evaluate the Settings GAME tab's needs-attention pip (issue #28). The
    /// custom-folder notice can be acknowledged from Operations, which is a different page, and
    /// SettingsPage is built once and kept - nothing re-runs its refresh on navigation - so the
    /// acknowledging view calls this. No-op until Settings has been opened at least once: the page's
    /// own constructor computes the pip from current state.</summary>
    public void RefreshSettingsGameDot() => _settingsPage?.RefreshGameDot();

    private CommandPage? _commandPage;
    private void InitCommandPage()
    {
        if (_commandPage == null)
        {
            _commandPage = new CommandPage(SetActivePage, _vm);   // dashboard drills via SetActivePage; reads last scan from _vm
            PageCommand.Children.Add(_commandPage);
        }
        _commandPage.Refresh();
    }

    // Semantic status brushes for the header telemetry chips, looked up once from the palette
    // theme (OkBrush/DangerBrush/WarnBrush) instead of each chip painter allocating its own
    // Color.FromRgb literal (which had silently drifted from the palette's OkColor/DangerColor
    // tokens - review finding: status-chip green/red duplicated the theme tokens with mismatching
    // hex values). Single-theme app, no runtime palette swap, so one lookup per brush is enough.
    private readonly System.Windows.Media.Brush _chipOkBrush     = (System.Windows.Media.Brush)Application.Current.FindResource("OkBrush");
    private readonly System.Windows.Media.Brush _chipDangerBrush = (System.Windows.Media.Brush)Application.Current.FindResource("DangerBrush");
    private readonly System.Windows.Media.Brush _chipWarnBrush   = (System.Windows.Media.Brush)Application.Current.FindResource("WarnBrush");

    // SESSION chip's third state (app review: "Game.log health is invisible on the main window").
    // True while the effective Game.log path resolves to nothing - the identical condition
    // SettingsPage's GAME tab pip computes - which is orthogonal to whether Star Citizen is
    // running: a broken path with the game open would otherwise show a falsely reassuring green
    // "monitoring" while blueprint/hauling/shard tracking silently gets nothing. Only this state
    // makes the chip clickable.
    private bool _sessionChipNoLog;
    // Latest text from the shared Game.log tail's StatusChanged (via App.GameLog, which
    // republishes it - Task 5's GameLogFeed note), shown as the chip's tooltip only while
    // _sessionChipNoLog is true; the normal states keep the chip's static tooltip.
    private string? _lastGameLogStatus;
    private const string SessionChipDefaultTooltip = "Star Citizen session tracking (always on)";

    // Live SESSION telemetry chip in the header status strip: tracking is always on, so this confirms a
    // live game session (green, monitoring) vs Star Citizen being closed / shut down (red, offline). "Live"
    // is read from Game.log freshness (process-based - unchanged), so the chip flips off shortly after
    // the player exits the game. A third state (amber, "no log") is orthogonal to that: it fires whenever
    // the effective Game.log PATH resolves to nothing, regardless of whether Star Citizen is running, and
    // takes over the dot/text/tooltip and the chip's click affordance (app review: the old two-state
    // read let a broken path with the game open show a falsely reassuring green "monitoring").
    private void UpdateSessionChip()
    {
        if (App.GameLog == null || SessionChipText == null) return;
        bool live = App.GameLog.IsSessionLive;
        var brush = live ? _chipOkBrush : _chipDangerBrush;   // process-based; also drives the LED mirrors below

        _sessionChipNoLog = string.IsNullOrWhiteSpace(App.Settings.Current.GameLogPath)
            && !System.IO.File.Exists(GameLogWatcher.FindGameLog());

        if (_sessionChipNoLog)
        {
            SessionChipText.Text = "no log";
            SessionDot.Fill = _chipWarnBrush;
            SessionChipText.Foreground = _chipWarnBrush;
            Hud.PulseDot(SessionDot, false);
            SessionChip.ToolTip = _lastGameLogStatus ?? SessionChipDefaultTooltip;
            SessionChip.Cursor = Cursors.Hand;
        }
        else
        {
            // F14: the shard IS the live value ("US-E · 042") - it is parsed FROM Game.log and
            // cannot exist without a live session, so it is session metadata, not a peer chip.
            // StatusChips.SessionValue drops it from the offline state, where a last-seen shard
            // would dress a dead reading as current status, and carries no "monitoring" word
            // (cut, since the breathing green dot already says alive).
            var s = App.Shards?.Current;
            var shard = s is null ? null : StatusChips.ShardText(s.Region, s.Instance, s.Channel);
            SessionChipText.Text = StatusChips.SessionValue(
                live, GameChannels.ChipSuffix(App.GameLogFeed.ActiveChannel), shard);
            SessionDot.Fill = brush;
            SessionChipText.Foreground = brush;
            Hud.PulseDot(SessionDot, live);   // the green LED gently flashes while a session is live
            SessionChip.ToolTip = shard is null
                ? SessionChipDefaultTooltip
                : $"{SessionChipDefaultTooltip}\nShard: {shard}";
            SessionChip.Cursor = Cursors.Arrow;
            // Unconditional reset (review fix): if _sessionChipNoLog just flipped false while the chip
            // was hovered and mid-hover-tint, this resync keeps Background from staying stuck on
            // HighlightBrush - MouseLeave's own unconditional reset (above) covers the mirror case
            // (flip happens while the mouse is never over the chip at all).
            SessionChip.Background = (System.Windows.Media.Brush)FindResource("Bg2NavBrush");
        }
        // F14: the two dock mirrors this method used to paint (OpsLiveDot on the Operations tile,
        // LinkDot on the identity foot) are gone - one session lamp per viewport, and this chip is it.
    }

    // LOCATION telemetry chip (F14, new): where Game.log last placed the player - the gate for
    // every distance the app renders (Codex, work orders, Trade ranking, map marker, overlay route
    // bands), which until this chip had no global lamp. Cyan breathing when a place is known AND a
    // session is live (cyan = the app's live-location identity, reserved); with no live session
    // behind the reading it dims GREY and says "Last known" (2026-08-17 ruling, superseding the
    // 2026-08-04 red - LastKnownLocation never clears, so known-ness alone kept the chip cyan
    // after the game closed); dim "unknown" otherwise. Label over resolution: App.Player.Label is
    // the log's own words even when the catalog cannot place them, which is the honest thing for
    // a chip that SAYS rather than MEASURES (PlayerPlace's rule).
    private LocationLamp? _locationChipLamp;
    private void UpdateLocationChip()
    {
        if (LocationChipText == null) return;
        var label = App.Player?.Label;
        bool known = !string.IsNullOrWhiteSpace(label);
        // A jurisdiction reading names whose SPACE the player crossed into, not where they stand
        // (live pass, 2026-08-01: the chip read "Crusader Industries" at Crusader). Shown
        // dim with a "space" qualifier and NO cyan pulse - the cyan live treatment is the chip's
        // claim that the app knows the player's place, and a jurisdiction is not one.
        bool coarse = known && App.Player!.LabelIsJurisdiction;
        // The FEED's process probe, not GameLogSession's gated read: the latter goes false when
        // the log monitor is stopped while the game still runs, and this chip's location keeps
        // updating live off the feed in exactly that state.
        bool live = App.GameLogFeed?.IsSessionLive == true;
        var lamp = StatusChips.LocationLampState(known, coarse, live);
        // One wording rule for every location surface (2026-08-17): offline SAYS "Last known".
        LocationChipText.Text = StatusChips.LocationText(label, coarse, live);
        // The value is width-capped (long outpost names trim at 136px so the line never outgrows
        // the operator name above it) - the tooltip always carries the full text.
        LocationChipText.ToolTip = lamp switch
        {
            LocationLamp.Unknown => null,
            LocationLamp.Offline => $"{label} - the last known reading. Star Citizen is not running.",
            LocationLamp.Coarse => $"{label} jurisdiction - the area the game last reported, not a specific place. Opening any inventory in game pins it down.",
            _ => label,
        };
        // Offline is dim grey like every offline idiom (2026-08-17 ruling, supersedes the
        // 2026-08-04 red): red stays reserved for the broken session trunk.
        var brush = lamp == LocationLamp.Live ? Hud.Br("CyanBrush") : Hud.Br("FgDimBrush");
        LocationChipText.Foreground = brush;
        LocationDot.Fill = brush;
        // Pulse and log only on lamp flips: restarting the Forever breathe on every location
        // raise snapped the dot back to full brightness on ticks that changed nothing (the same
        // guard the overlay HUB LED and the ORIGIN chip's redress already carry).
        if (_locationChipLamp != lamp)
        {
            _locationChipLamp = lamp;
            Hud.PulseDot(LocationDot, lamp == LocationLamp.Live);
            Logger.Info($"[UI] dock location: {(known ? LocationChipText.Text : "unknown")}"
                + (lamp == LocationLamp.Offline ? " (game offline)" : ""));
        }
    }

    // Dock-foot identity: show the detected RSI handle, or fall back to CITIZEN when no handle
    // has been detected from the Game.log yet. (The avatar box is a static "SC" badge.)
    private void UpdateOperatorIdentity(string? handle = null)
    {
        if (OperatorName == null) return;
        handle = string.IsNullOrWhiteSpace(handle) ? App.Settings.Current.DetectedRsiHandle : handle;
        OperatorName.Text = string.IsNullOrWhiteSpace(handle) ? "CITIZEN" : handle.Trim();
    }

    private System.Windows.Threading.DispatcherTimer? _scanChipTimer;
    // WALLET telemetry chip (2026-08-06: replaces AUTO-SCAN in the strip; the combined
    // scanner state lives on in the overlay HUB rail). The dot follows the balance source: green
    // and breathing while live data is live, amber when the screen reader is set up, red when
    // neither is. The value follows the wallet state: plain while live or tracking, amber aging or
    // held, red impossible, dim not-set/offline/waiting. It is the exact estimate; money never
    // wears cyan. Refreshed on the light 1.5s timer (the AGING boundary and the screen reader
    // settings raise no event) plus Wallet.Changed for instant capture flips.
    private readonly BalanceRoll _walletRoll = new();

    private void UpdateWalletChip()
    {
        var w = App.Wallet;
        if (w == null) return;
        var state = WalletDisplay.State(w.HasAnchor, w.Estimate, w.AnchorUtc,
                                        DateTime.UtcNow, App.GameLogFeed.IsSessionLive, App.Telemetry.WalletFeed);
        _walletRoll.Show(w.Estimate, WalletChipText, v => WalletChipText.Text = WalletDisplay.HeaderValue(v));
        var dim = (System.Windows.Media.Brush)FindResource("FgDimBrush");
        var tone = WalletDisplay.DotTone(App.Telemetry.IsLive, App.WalletScreenReaderReady);
        WalletDot.Fill = tone switch
        {
            WalletDotTone.Live => _chipOkBrush,
            WalletDotTone.ScreenReader => _chipWarnBrush,
            _ => _chipDangerBrush,
        };
        WalletChipText.Foreground = state switch
        {
            WalletUiState.Current or WalletUiState.Live => (System.Windows.Media.Brush)FindResource("FgBrush"),
            WalletUiState.Aging or WalletUiState.Held => _chipWarnBrush,
            WalletUiState.Impossible => _chipDangerBrush,
            _ => dim,
        };
        var provenance = w.HasAnchor
            ? WalletDisplay.Provenance(w.AnchorSource, w.AnchorUtc, DateTime.UtcNow, App.Telemetry.IsLive)
            : WalletDisplay.CardHint;
        WalletChip.ToolTip = provenance + "\n" + WalletDisplay.DotSourceText(tone);
        Hud.PulseDot(WalletDot, WalletDisplay.Pulses(tone));
    }

    // The pill is a shortcut to the surface that explains it: mouse only, like every other control.
    private void WalletChip_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        InteractionLog.Click("wallet status pill", WalletChip);
        SetActivePage("trade");
    }

    // The strip's fade-out mask, detached whenever the strip fits (2026-08-16): unconditional,
    // the mask half-faded the LAST chip whenever the strip merely ended inside the band, and the
    // wallet value dissolving mid-number read as a defect. The decision is pure and tested
    // (StatusChips.StripFades); this fold only measures. Fires on both elements: the panel
    // resizes when chip text changes, the border when the window does. The panel's left margin
    // is walked off the clip width because the panel's ActualWidth excludes its own margin.
    private System.Windows.Media.Brush? _chipStripFade;

    private void ChipStrip_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        _chipStripFade ??= ChipStripClip.OpacityMask;
        bool fades = StatusChips.StripFades(ChipStrip.ActualWidth,
            ChipStripClip.ActualWidth - ChipStrip.Margin.Left - ChipStrip.Margin.Right);
        ChipStripClip.OpacityMask = fades ? _chipStripFade : null;
    }

    /// <summary>Keeps the dock's Refinery and Hauling count badges live. Wired in the constructor to
    /// the same two signals Operations listens to (app review): before this, UpdateNavBadges ran only
    /// from SetActivePage, so accepting a contract or finishing a refine left the dock badges stale
    /// until the user happened to change pages. Unlike the page subscriptions this one has no
    /// IsVisible guard - the dock rail is always on screen, whichever page is active.</summary>
    private void WireNavBadgeUpdates()
    {
        if (App.Hauls != null)
            App.Hauls.Changed += () => Dispatcher.BeginInvoke(UpdateNavBadges);
        _vm.WorkOrders.CollectionChanged += (_, _) => Dispatcher.BeginInvoke(UpdateNavBadges);
    }

    // Count badges on the Refinery and Hauling rail items. F14 rule: a badge counts what you can
    // ACT ON right now. The Refinery badge switched from all-non-complete orders (which made it a
    // permanent fixture - an always-on badge stops informing) to ready-to-collect, the same
    // definition the overlay's REFINERY tab badge already used; before this the two disagreed
    // whenever anything was mid-refine. Queue size stays on the labeled Operations surfaces.
    private void UpdateNavBadges()
    {
        int orders = App.Data.GetWorkOrders().FindAll(o => o.Status == WorkOrderStatus.ReadyToCollect).Count;
        NavWorkBadge.Text = orders > 0 ? orders.ToString() : "";
        NavWorkPill.Visibility = orders > 0 ? Visibility.Visible : Visibility.Collapsed;

        int hauls = App.Hauls?.ActiveHauls.Count ?? 0;
        NavHaulBadge.Text = hauls > 0 ? hauls.ToString() : "";
        NavHaulPill.Visibility = hauls > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void InitNetworkPage()
    {
        if (_networkPage == null)
        {
            _networkPage = new NetworkPage(App.Network, App.Settings);
            PageNetwork.Children.Add(_networkPage);
        }
        _networkPage.Refresh();
    }

    private HaulingPage? _haulingPage;
    private void InitHaulingPage()
    {
        if (_haulingPage == null)
        {
            _haulingPage = new HaulingPage();
            PageHauling.Children.Add(_haulingPage);
        }
        _haulingPage.Refresh();
    }

    // Mission Guides: lazily built on first visit, so nothing decodes until the page is opened.
    private GuidesPage? _guidesPage;
    private void InitGuidesPage()
    {
        if (_guidesPage == null)
        {
            _guidesPage = new GuidesPage();
            PageGuides.Children.Add(_guidesPage);
            // The return leg of MapPage.OpenGuideRequested (app review G7b): a guide card's place
            // strip opens that place on the Starmap, so the two features reference each other in
            // both directions instead of one. Same SetActivePage-then-call path a dock click takes.
            _guidesPage.ShowOnMapRequested += id => { SetActivePage("map"); _mapPage?.ShowObject(id); };
        }
        _guidesPage.Activate();
    }

    private TradePage? _tradePage;
    private void InitTradePage()
    {
        if (_tradePage == null)
        {
            _tradePage = new TradePage();
            PageTrade.Children.Add(_tradePage);
            // Pinned-route forwarding (Task 10): keep the map's planner-route overlay in sync
            // with whatever TradePage has pinned, no matter which of the two pages the user is
            // currently standing on. Subscribed once, here, at construction time.
            _tradePage.PinnedRouteChanged += PushPinnedRouteToMap;
            // ...and to the overlay's TRADE tab, which is the surface actually on screen while the
            // route is being flown (app review). Same event, same forwarding shape.
            _tradePage.PinnedRouteChanged += PushPinnedRoutesToOverlay;
            // The return leg of the map's own SEND TO PLANNER (app review G7b): a route leg's
            // terminal name opens that stop on the Starmap.
            _tradePage.ShowOnMapRequested += id => { SetActivePage("map"); _mapPage?.ShowObject(id); };
            // Overlay planner sync (overlay planner spec, 2026-08-02): the TradePage-side half of
            // the wiring in EnsureOverlay above, attached here at construction time for the same
            // reason PinnedRouteChanged is - the overlay may not exist yet, so every call below is
            // null-guarded. The initial SetPlannerBudget push mirrors EnsureOverlay's own initial
            // push, covering the case where the overlay already exists when TradePage shows up.
            _tradePage.SharedTradeSettingsChanged += () => _overlay?.OnSharedTradeSettingsChanged();
            _tradePage.SessionBudgetChanged += budget => _overlay?.SetPlannerBudget(budget);
            _overlay?.SetPlannerBudget(_tradePage.CurrentSessionBudget);
        }
        _tradePage.Refresh();
    }

    // Starmap (Task 10): lazy singleton like GuidesPage/TradePage, built once and re-activated
    // on every visit. Cross-page jumps (guide/planner/prices) route through SetActivePage plus
    // the target page's own Init*Page, the same path a dock click takes, so the target page
    // exists and is freshly activated before the follow-up call lands on it.
    private MapPage? _mapPage;
    private void InitMapPage()
    {
        if (_mapPage == null)
        {
            _mapPage = new MapPage(_vm.AllResources, () => _vm.WorkOrders.ToList());
            // M-2: SetActivePage already dispatches the target page's Init*Page (see the page ==
            // "guides"/"trade" branches below), synchronously, so the field it populates is ready
            // for the follow-up call the moment SetActivePage returns - no separate Init call needed.
            _mapPage.OpenGuideRequested += id => { SetActivePage("guides"); _guidesPage?.ShowGuideById(id); };
            _mapPage.OpenPlannerRequested += (startTid, destTid) => { SetActivePage("trade"); _tradePage?.SendRouteFromMap(startTid, destTid); };
            _mapPage.OpenPricesRequested += tid => { SetActivePage("trade"); _tradePage?.ShowPricesForTerminal(tid); };
            _mapPage.OpenCodexResourceRequested += ore => NavigateToResource(ore);
            PageMap.Children.Add(_mapPage);
        }
        _mapPage.Activate();
        PushPinnedRouteToMap();   // catches a route pinned on TradePage before the map page ever existed
    }

    // Mirrors the accepted routes onto the map's planner-route overlay. Either page can initialize
    // first, so this is safe to call (and is called) before both exist: the map side is
    // null-guarded, and InitMapPage re-runs it on every visit to pick up a route the
    // PinnedRouteChanged subscription above missed while the map page was gone.
    private void PushPinnedRouteToMap()
    {
        var routes = AcceptedRoutesNow;
        // Sell-only pins (null buy terminal) draw no map leg - a leg needs two ends, and the
        // player's end is wherever they currently are, which the map's own marker already shows.
        var legs = routes.Where(r => r.BuyTerminalId is not null)
            .Select(r => (r.BuyTerminalId!.Value, r.SellTerminalId)).ToList();
        if (legs.Count == 0) _mapPage?.ClearPlannerRoute();
        else _mapPage?.SetPlannerRoutes(legs);
    }

    /// <summary>The accepted routes, read from settings rather than through TradePage (code review
    /// fix, 2026-08-09). TradePage.PinnedRoutes IS AppSettings.PinnedRoutes, but TradePage is a
    /// lazy singleton: going through it meant that until the user happened to open the desktop
    /// Trade page at least once, both push helpers below saw a null page, treated it as "no routes"
    /// and pushed an EMPTY list - so a restart with routes already accepted showed the overlay
    /// CARGO tab and the map's route legs blank, while Cargo Hauling (which always read settings
    /// directly) showed them. Settings is the single source of truth for all three.</summary>
    private static IReadOnlyList<AcceptedRoute> AcceptedRoutesNow => App.Settings.Current.PinnedRoutes;

    // Accepted-route corrections arriving from the live Game.log feed (code review fix,
    // 2026-08-09). AcceptedRouteTracker is the only writer of a route's lifecycle fields and it
    // runs on the feed thread, so each on-screen reader has to be told: the overlay CARGO tab is
    // what the player is looking at while standing at the kiosk, the map drops the leg of a route
    // the sell just closed, Trade's ACCEPT ROUTE chip un-golds for that same closed route, and
    // Cargo Hauling repaints when it is the active page (it rebuilds from settings on every page
    // entry anyway, so an inactive page needs nothing here).
    private void WireAcceptedRouteUpdates()
    {
        if (App.AcceptedRoutes == null) return;
        App.AcceptedRoutes.RoutesChanged += () => Dispatcher.BeginInvoke(new Action(() =>
        {
            PushPinnedRoutesToOverlay();
            PushPinnedRouteToMap();
            if (_activePage == "hauling") _haulingPage?.Refresh();
            if (_activePage == "trade") _tradePage?.RefreshPinChips();
        }));
    }

    private CargoPlannerPage? _plannerPage;
    private void InitPlannerPage()
    {
        if (_plannerPage == null)
        {
            _plannerPage = new CargoPlannerPage();
            PagePlanner.Children.Add(_plannerPage);
        }
        _plannerPage.OnShown();
    }

    private GridStudioPage? _gridStudioPage;
    private void InitGridStudioPage()
    {
        if (_gridStudioPage == null)
        {
            _gridStudioPage = new GridStudioPage();
            PageGridStudio.Children.Add(_gridStudioPage);
        }
        _gridStudioPage.OnShown();
    }

    // Ends all embedded browser viewports (Cargo Planner + Grid Studio + Starmap) so the portable
    // self-swap can rename Web\cargo and Web\map files without msedgewebview2 holding them open.
    public void ShutdownWebViewsForUpdate()
    {
        Logger.Info("[UPDATE] closing embedded browser views before the swap");
        _plannerPage?.ShutdownWebViewForUpdate();
        _gridStudioPage?.ShutdownWebViewForUpdate();
        _mapPage?.ShutdownWebViewForUpdate();
        // Operations hosts its own WebView2 for the system view (redesign 2026-08-10). It holds
        // file handles under the app directory exactly like the other three, so a portable swap
        // that skipped it would fail to replace those files.
        _commandPage?.ShutdownWebViewForUpdate();
    }

    private AdminPage? _adminPage;
    private void InitAdminPage()
    {
        if (_adminPage == null)
        {
            _adminPage = new AdminPage(ShowLogMonitor, ShowAppLogMonitor);
            PageAdmin.Children.Add(_adminPage);
        }
        _adminPage.Refresh();
    }

    // Approved-list gated tabs (Grid Studio dev tool, and the Cargo Planner until it is ship-ready)
    // show when the detected RSI handle is on the approved contributor list. Re-evaluated at
    // startup and whenever a handle is detected from Game.log.
    private void RefreshApprovedTools()
    {
        var approved = NexusApp.Services.AccessGate.IsApprovedActive;
        NavGridStudio.Visibility = approved ? Visibility.Visible : Visibility.Collapsed;
        NavPlanner.Visibility = approved ? Visibility.Visible : Visibility.Collapsed;
    }

    // Owner-only Admin tab. Deliberately gated on the preview-BLIND owner check: The owner
    // must never be able to preview themselves out of the way back (Exit preview lives there).
    private void RefreshOwnerTools()
    {
        NavAdmin.Visibility = NexusApp.Services.OwnerGate.IsOwnerReal ? Visibility.Visible : Visibility.Collapsed;
    }

    // Preview flips what the gates report; the UI must tell the same story: re-gate the dock,
    // drop cached pages that captured gate state at build time so they rebuild honestly, and
    // if the page being viewed just vanished from the dock, land back on Operations.
    private void OnGatePreviewChanged()
    {
        try
        {
            RefreshApprovedTools();
            RefreshOwnerTools();
            // Dispose the embedded WebView2 controls before dropping the pages (same call
            // ShutdownWebViewsForUpdate makes for the swap path) - otherwise Children.Clear() drops
            // the only references to CargoPlannerPage/GridStudioPage while their native WebView2
            // control/process is still alive, leaking it until the whole app exits.
            _plannerPage?.ShutdownWebViewForUpdate();
            _gridStudioPage?.ShutdownWebViewForUpdate();
            _plannerPage = null; PagePlanner.Children.Clear();
            _gridStudioPage = null; PageGridStudio.Children.Clear();
            // The two cached pages were just cleared; if one of them is what the user is looking
            // at, land back on Operations regardless of the new gate state (a cleared page is
            // blank either way, and a BetaTester preview keeps the approved gate open).
            if (_activePage == "planner" || _activePage == "gridstudio")
                SetActivePage("command");
        }
        catch (Exception ex) { Logger.Error("[UI] admin: preview transition failed", ex); }
    }

    // ── RS Scan ──────────────────────────────────────────────────────────────

    private void RsInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _vm.LookupCommand.Execute(null);
            _vm.RsInput = "";
        }
    }

    private void HistoryItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is ScanHistoryEntry entry)
            _vm.RunScanNoHistory(entry.Rs);
    }

    // ── RS Decoder match choreography ─────────────────────────────────────────
    // The scan card, other-matches list, and recent-scan rail are all data-bound, so their reveal
    // is animated from the code-behind once WPF has generated the templated visuals. The tracker
    // gates the full reveal to a genuinely changed best match; a same-value rescan just settles.

    private readonly NexusApp.Services.ScanMotionTracker _scanMotion = new();
    private int? _lastRecentRs;   // top recent-scan row already revealed - dedupes cart/rebuild churn

    // ── RS Decoder deposit composition (G3) ───────────────────────────────────
    // Own cache instance (not shared with the overlay). Bar/rows/motion come from ScanCardComposition,
    // shared verbatim with the overlay so both surfaces stay in lockstep.
    private readonly NexusApp.Services.CompositionCache _composition = new(App.Data.GetCompositionForResource);
    private string? _expandedName;            // the single expanded OTHER MATCHES card (survives cart rebuilds)
    private FrameworkElement? _openRows;      // its live rows element, refreshed on each rebuild

    private void OnScanVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainViewModel.BestMatch)) return;
        var name = _vm.BestMatch?.Resource?.Name;
        // A filter pill flip is not a new scan: record the hero swap so the next real scan still
        // gates correctly, but play no reveal and keep the expanded card open (issue #34).
        if (_vm.ResultsRebuildIsFilterFlip) { _scanMotion.Sync(name); return; }
        bool full = _scanMotion.ShouldChoreograph(name);
        // A genuinely new best match starts the OTHER MATCHES collapsed; a cart-toggle rebuild
        // (same match) keeps the open card open so its rows re-render in place, never re-animated.
        if (full) { _expandedName = null; _openRows = null; }
        // Defer: the ContentControl/ItemsControl content is regenerated during layout, so the
        // card parts and other-match containers do not exist until after this notification.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (full) PlayScanChoreography(name!);
            else if (!string.IsNullOrEmpty(name)) SettleScanResults();
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    // A new scan inserts one row at the top of ScanHistory (the visible list is then rebuilt).
    // Animate only that single new row - never the whole rebuilt list - and only when it actually
    // surfaces at the top under the active filter and is not a cart/rebuild echo of the same row.
    private void OnScanHistoryChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset) { _lastRecentRs = null; return; }
        if (e.Action != System.Collections.Specialized.NotifyCollectionChangedAction.Add || e.NewStartingIndex != 0) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (Motion.Reduced) return;
            if (_vm.FilteredScanHistory.Count == 0 || _vm.ScanHistory.Count == 0) return;
            int topRs = _vm.FilteredScanHistory[0].Rs;
            if (topRs != _vm.ScanHistory[0].Rs) return;   // the new scan was filtered out - nothing new to reveal
            if (topRs == _lastRecentRs) return;           // same top as last time (e.g. cart refresh rebuild)
            _lastRecentRs = topRs;
            if (RecentScansList.ItemContainerGenerator.ContainerFromIndex(0) is UIElement row)
                FadeRise(row);
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    // Full match reveal (frozen values, Item 3): hero fade+rise, the two corner brackets contracting
    // in from 8px outside, the rarity swatch wiping open, and the other-matches list cascading.
    private void PlayScanChoreography(string name)
    {
        Logger.Info($"[UI] Scan: match choreography ({name})");
        if (Motion.Reduced) return;

        FadeRise(BestMatchHost);   // hero card: fade 0-1 + rise 12px, 200ms, settle

        // Corner brackets: the ChamferPanel draws two L-brackets (top-right + bottom-left) grouped in
        // PART_Brackets. Each contracts diagonally in from 8px outside its resting corner while the
        // bracket layer fades 0.4 -> 1 (250ms, settle).
        if (FindByName(BestMatchHost, "PART_Brackets") is Grid brackets)
        {
            brackets.BeginAnimation(UIElement.OpacityProperty,
                new System.Windows.Media.Animation.DoubleAnimation(0.4, 1, System.TimeSpan.FromMilliseconds(250))
                { EasingFunction = Motion.Settle });
            var dur = System.TimeSpan.FromMilliseconds(250);
            foreach (UIElement child in brackets.Children)
            {
                if (child is not Border b) continue;
                double dx = b.HorizontalAlignment == HorizontalAlignment.Right ? 8 : -8;
                double dy = b.VerticalAlignment == VerticalAlignment.Top ? -8 : 8;
                var t = new System.Windows.Media.TranslateTransform(dx, dy);
                b.RenderTransform = t;
                t.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty,
                    new System.Windows.Media.Animation.DoubleAnimation(dx, 0, dur) { EasingFunction = Motion.Settle });
                t.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
                    new System.Windows.Media.Animation.DoubleAnimation(dy, 0, dur) { EasingFunction = Motion.Settle });
            }
        }

        // Rarity swatch: ScaleX 0 -> 1 wiping open from the left edge (300ms, ease-out).
        if (FindByName(BestMatchHost, "RaritySwatch") is FrameworkElement swatch)
        {
            var scale = new System.Windows.Media.ScaleTransform(0, 1);
            swatch.RenderTransformOrigin = new Point(0, 0.5);
            swatch.RenderTransform = scale;
            scale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty,
                new System.Windows.Media.Animation.DoubleAnimation(0, 1, System.TimeSpan.FromMilliseconds(300))
                { EasingFunction = Motion.SlideOut });
        }

        // Other matches: reuse the dossier cascade (200ms each / 40ms stagger / 12px rise, cap 8).
        if (FindItemsHost(OtherMatchesList) is Panel host)
            CascadeIn(host.Children, maxAnimated: 8);
    }

    // Same-match rescan: no full reveal, just a quiet settle on the hero card
    // (120ms, opacity 0.55 -> 1) - the idiom shared with the Codex filter rebuild.
    private void SettleScanResults()
    {
        if (Motion.Reduced) return;
        BestMatchHost.BeginAnimation(UIElement.OpacityProperty,
            new System.Windows.Media.Animation.DoubleAnimation(0.55, 1, System.TimeSpan.FromMilliseconds(120))
            {
                EasingFunction = new System.Windows.Media.Animation.QuadraticEase
                { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut },
            });
    }

    // Single-element fade 0-1 + rise 12px, 200ms settle - the CascadeIn treatment for one element.
    private static void FadeRise(UIElement el)
    {
        if (Motion.Reduced) return;
        var slide = new System.Windows.Media.TranslateTransform(0, 12);
        el.RenderTransform = slide;
        el.Opacity = 0;
        var dur = System.TimeSpan.FromMilliseconds(200);
        el.BeginAnimation(UIElement.OpacityProperty,
            new System.Windows.Media.Animation.DoubleAnimation(0, 1, dur) { EasingFunction = Motion.Settle });
        slide.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
            new System.Windows.Media.Animation.DoubleAnimation(12, 0, dur) { EasingFunction = Motion.Settle });
    }

    // One-shot border color flash: amber -> cyan (peak at 45%) -> resting, 400ms, ease-out. Animates the Color of
    // a per-card SolidColorBrush clone (the caller must never pass a shared/frozen resource brush). FillBehavior.Stop
    // + resting base value means the stroke settles back to its resting color once the flash ends.
    private static void FlashBorder(System.Windows.Media.SolidColorBrush target, System.Windows.Media.Color resting)
    {
        var amber = System.Windows.Media.Color.FromRgb(0xFF, 0xB2, 0x3E);
        var cyan  = System.Windows.Media.Color.FromRgb(0x7F, 0xE9, 0xE0);
        var anim = new System.Windows.Media.Animation.ColorAnimationUsingKeyFrames
        {
            Duration = System.TimeSpan.FromMilliseconds(Motion.FlashMs),
            FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop,
        };
        anim.KeyFrames.Add(new System.Windows.Media.Animation.EasingColorKeyFrame(amber, System.Windows.Media.Animation.KeyTime.FromPercent(0.0)));
        anim.KeyFrames.Add(new System.Windows.Media.Animation.EasingColorKeyFrame(cyan, System.Windows.Media.Animation.KeyTime.FromPercent(0.45)) { EasingFunction = Motion.SlideOut });
        anim.KeyFrames.Add(new System.Windows.Media.Animation.EasingColorKeyFrame(resting, System.Windows.Media.Animation.KeyTime.FromPercent(1.0)) { EasingFunction = Motion.SlideOut });
        target.Color = resting;
        target.BeginAnimation(System.Windows.Media.SolidColorBrush.ColorProperty, anim);
    }

    // Status-chip cross-dissolve (frozen: 150ms - 75ms out, swap, 75ms in). The outgoing chip fades out over the
    // first half then removes itself; the incoming chip fades in over the second half.
    private static void CrossfadePill(FrameworkElement outgoing, FrameworkElement incoming)
    {
        var half = System.TimeSpan.FromMilliseconds(75);
        incoming.Opacity = 0;
        var fadeOut = new System.Windows.Media.Animation.DoubleAnimation(1, 0, half) { EasingFunction = Motion.SlideOut };
        fadeOut.Completed += (_, _) => { if (outgoing.Parent is Panel p) p.Children.Remove(outgoing); };
        var fadeIn = new System.Windows.Media.Animation.DoubleAnimation(0, 1, half) { BeginTime = half, EasingFunction = Motion.Settle };
        outgoing.BeginAnimation(UIElement.OpacityProperty, fadeOut);
        incoming.BeginAnimation(UIElement.OpacityProperty, fadeIn);
    }

    // Walk the visual tree for a named element. The scan card's parts live inside a DataTemplate,
    // so they are reachable only after generation, by name, rather than as compiled fields.
    private static DependencyObject? FindByName(DependencyObject root, string name)
    {
        int n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement fe && fe.Name == name) return child;
            if (FindByName(child, name) is { } found) return found;
        }
        return null;
    }

    // The panel that hosts an ItemsControl's generated item containers (for CascadeIn).
    private static Panel? FindItemsHost(DependencyObject root)
    {
        int n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is Panel p && p.IsItemsHost) return p;
            if (FindItemsHost(child) is { } found) return found;
        }
        return null;
    }

    // ── RS Decoder deposit composition (G3) ───────────────────────────────────
    // Frozen values: docs/superpowers/specs/2026-07-11-overlay-pass-values.md ("Part G additions").
    // Shared bar/rows/motion builders live in ScanCardComposition; only the per-surface expand
    // orchestration lives here (hero always open; other-matches tap-to-expand, one at a time).

    // Hero (BEST MATCH) composition: bar + CAN CONTAIN rows OPEN by default (it is the best match).
    // Built static/open - the hero card's lock-on FadeRise (PlayScanChoreography) carries the 200ms
    // fade+rise entrance, so the rows never animate separately. No-composition ores show no bar/rows.
    private void HeroComposition_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not StackPanel host || host.DataContext is not MatchResult m) return;
        host.Children.Clear();
        var parts = _composition.Get(m.Resource.Name);
        if (parts.Count == 0) return;

        host.Children.Add(ScanCardComposition.BuildBar(parts));
        var rows = ScanCardComposition.BuildExpandRows(parts);
        rows.Opacity = 1;   // open + static; the hero FadeRise animates the whole card
        host.Children.Add(rows);
    }

    // ── Market data fan-out ───────────────────────────────────────────────────
    // Single UI-thread landing point for a published snapshot: every price surface this window
    // owns refreshes from here, so the service keeps exactly one subscriber.
    private void OnMarketDataChanged()
    {
        RefreshHeroMarket();
        RefreshCodexPrices();
        RefreshWorkOrderSells();
    }

    // The MARKET (TRADE DATA) status pill left the top strip on 2026-08-10. It now lives only on
    // the Trade page (TradePage.cs, _uexPill), which is where the data it describes is used: the
    // strip carried it on every page, including ones with nothing to do with trading.

    // Rebuilds the Codex only while it is the page on screen; from anywhere else the prices are
    // picked up by SetActivePage's own BuildReferenceTree when the user next opens the Codex.
    // The rebuild is ours, not the user's, so the open dossier is carried across it: the dossier
    // is the Codex's only price surface (amendment 2026-07-27), and an hourly publish that threw
    // the reader back to the first ore would be the feature working against itself.
    private void RefreshCodexPrices()
    {
        if (_activePage != "reference") return;
        BuildReferenceTree(staggerEntry: false, preserveSelection: (_selectedRefCard?.Tag as Resource)?.Name);
    }

    // Rebuilds the work order gallery only while it is the page on screen (Task 12), same gating
    // as RefreshCodexPrices above; from anywhere else the new sell lines are picked up by
    // SetActivePage's own RebuildWorkOrderList call when the user next opens Refinery Tracker.
    private void RefreshWorkOrderSells()
    {
        if (_activePage == "workorders") RebuildWorkOrderList();
    }

    // ── RS Decoder live sell line (market data, Task 9) ────────────────────────
    // One line under the hero card: the best REFINED sell UEX has for this resource, with its age
    // or (when stale) the patch it was captured in - data honesty means a price never renders
    // without one of the two. Refined and not raw because UEX's raw ore-sales dataset has had no
    // community reports since patch 4.8 (amendment 2026-07-27). Silent (hairline included) unless
    // market data is on, a snapshot has landed, there is a best match, and UEX has a priced row.
    private StackPanel? _heroMarketHost;

    private void HeroMarket_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not StackPanel host) return;
        _heroMarketHost = host;
        // New decodes recreate the template (and re-fire Loaded), but a page switch away just
        // unloads this instance - drop the reference so Changed does not fill a detached panel.
        host.Unloaded += (_, _) => { if (_heroMarketHost == host) _heroMarketHost = null; };
        FillHeroMarket(host);
    }

    // Re-fills the hero market line whenever a fetch cycle publishes a new snapshot. A no-op
    // between decodes or while another page is active, when the field is null.
    private void RefreshHeroMarket()
    {
        if (_heroMarketHost is { } host) FillHeroMarket(host);
    }

    private void FillHeroMarket(StackPanel host)
    {
        host.Children.Clear();
        if (App.Settings.Current.MarketDataEnabled != true) return;
        if (App.Market.Snapshot is not { } snap) return;
        if (_vm.BestMatch is not { } m) return;
        // The synthetic salvage card has no UEX commodity; skipping keeps the mapping-miss
        // guard log honest for real gaps (issue #34).
        if (m.IsSalvage) return;

        var hit = MarketQueries.BestRefinedSell(snap, m.Resource.Name);
        if (hit is null) return;   // no priced row for this resource: render nothing, not a blank line

        host.Children.Add(new Border
        {
            Height = 1, Background = Hud.Br("NavBorderBrush"), Margin = new Thickness(0, 0, 0, 6),
        });

        var ageText = hit.Stale
            ? MarketNotice.PatchTag(hit.GameVersion)
            : MarketNotice.FormatAge(DateTime.UtcNow - hit.ModifiedUtc);
        var line = new TextBlock { FontSize = 12 };
        SellLineRuns(line, MarketNotice.DecoderLabel, hit, ageText);
        host.Children.Add(line);

        // The withheld note (D3, 2026-08-17): the line above carries no distance while the game
        // is closed, and this pane is one the picked mock gives the explanation to. Only when a
        // sell line actually rendered - an empty host stays empty.
        if (!App.GameLogFeed.IsSessionLive)
            host.Children.Add(new TextBlock
            {
                Text = "Distances return when a session is live.", FontSize = 10.5,
                FontStyle = FontStyles.Italic, Foreground = Hud.Br("FgDimBrush"),
                Margin = new Thickness(0, 3, 0, 0),
            });
    }

    // The mock renders every one-line sell surface SEGMENTED (mock .sellline: label dim, value
    // gold, terminal name Fg, age dim), and the first implementation flattened it to one brush
    // (ruling 2026-07-27, live run 5). The runs are composed from MarketNotice's own parts,
    // which the full-line formatters are also built from, so the rendered text and the string the
    // copy tests pin can never drift. A STALE line still drops to dim as a whole, so staleness
    // never has to be read off one segment's colour.
    private static void SellLineRuns(TextBlock line, string label, PriceHit hit, string ageText)
    {
        var dim = Hud.Br("FgDimBrush");
        line.Inlines.Add(new System.Windows.Documents.Run(label) { Foreground = dim });
        line.Inlines.Add(new System.Windows.Documents.Run(" " + MarketNotice.PriceValue(hit.Display))
        { Foreground = hit.Stale ? dim : Hud.Br("GoldBrush") });
        line.Inlines.Add(new System.Windows.Documents.Run(" " + MarketNotice.AtTerminal(hit.TerminalName))
        { Foreground = hit.Stale ? dim : Hud.Br("FgBrush") });
        // The last of the four PriceHit surfaces to get the terminal id back (app review). This is a
        // single decode line rather than a table row, so it takes the overlay's cramped variant: a
        // real distance or nothing, never a bare system name.
        if (PriceLocationLabel.DistanceOnly(hit.TerminalId, App.Market.Snapshot?.Terminals.Rows,
                                            App.Map, App.Player.MeasureFrom(App.GameLogFeed.IsSessionLive)) is { } away)
            line.Inlines.Add(new System.Windows.Documents.Run($"  ({away})") { Foreground = dim });
        line.Inlines.Add(new System.Windows.Documents.Run(" " + MarketNotice.AgePart(ageText)) { Foreground = dim });
    }

    // OTHER MATCHES composition: bar + collapsed rows, tap-to-expand. Idempotent - clears and
    // rebuilds on every (re)generation, honouring the current _expandedName so the open card
    // survives a cart-toggle rebuild without re-animating. No-composition cards stay inert.
    private void OtherMatchComposition_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not StackPanel host || host.DataContext is not MatchResult m) return;
        host.Children.Clear();
        var parts = _composition.Get(m.Resource.Name);

        if (parts.Count == 0)
        {
            if (FindCardPanel(host) is { } bare) bare.Cursor = Cursors.Arrow;
            return;
        }
        if (FindCardPanel(host) is { } card) card.Cursor = Cursors.Hand;

        host.Children.Add(ScanCardComposition.BuildBar(parts));
        var rows = ScanCardComposition.BuildExpandRows(parts);
        bool expanded = string.Equals(m.Resource.Name, _expandedName, StringComparison.OrdinalIgnoreCase);
        rows.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        host.Children.Add(rows);
        if (expanded) { _openRows = rows; rows.Opacity = 1; }   // static on rebuild, no re-entrance
    }

    // Card tap: toggle the composition rows (200ms fade+rise on expand; Reduced snaps). Bubbling
    // MouseLeftButtonDown, so the "Add" button (which handles its own click) never reaches here.
    // One card open at a time - opening a new one collapses the previously open one.
    private void OtherMatchCard_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement card || card.DataContext is not MatchResult m) return;
        if (FindByName(card, "CompositionHost") is not StackPanel { Children.Count: >= 2 } host) return;
        var rows = (FrameworkElement)host.Children[1];
        var name = m.Resource.Name;

        InteractionLog.Click($"scan composition {name}", card);

        if (string.Equals(name, _expandedName, StringComparison.OrdinalIgnoreCase))
        {
            ScanCardComposition.CollapseRows(rows);
            _expandedName = null;
            _openRows = null;
            return;
        }

        if (_expandedName != null && _openRows != null) ScanCardComposition.CollapseRows(_openRows); // one open at a time
        ScanCardComposition.ExpandRows(rows, animate: !Motion.Reduced);
        _expandedName = name;
        _openRows = rows;
    }

    // The ChamferPanel card root that owns a composition host (walk up the visual tree).
    private static FrameworkElement? FindCardPanel(DependencyObject from)
    {
        var d = from;
        while (d != null)
        {
            if (d is ChamferPanel cp) return cp;
            d = System.Windows.Media.VisualTreeHelper.GetParent(d);
        }
        return null;
    }

    // ── Overlay ──────────────────────────────────────────────────────────────

    /// <summary>Creates and wires the overlay window if it doesn't exist yet (without changing its visibility).</summary>
    private void EnsureOverlay()
    {
        if (_overlay != null) return;
        _overlay = new OverlayWindow(_vm);
        _overlay.ScanRegionSelected  += ApplyScanRegion;
        _overlay.BoxVisibilityToggled += visible =>
        {
            _boxVisible = visible;
            if (_scanIndicator == null) return;
            Logger.Info($"[WIN] scan-indicator {(visible ? "shown" : "hidden")}");
            if (visible) _scanIndicator.Show();
            else         _scanIndicator.Hide();
        };
        _overlay.ContractRegionSelected += ApplyContractRegion;
        // Route the overlay toggle through the single source; ApplyContractBoxVisible (subscribed to
        // App.ContractBoxVisibilityChanged) does the actual show/hide so every surface stays in sync.
        _overlay.ContractBoxVisibilityToggled += App.SetContractBoxVisible;
        _overlay.Hidden += () => _vm.PauseScanner();
        _overlay.Shown  += () => _vm.ResumeScanner();

        // Pinned trade routes (2026-08-01). Either side can come into existence first - the
        // overlay is lazy and so is TradePage - so the wiring lives here, where the overlay is
        // known to exist, and the push below catches routes pinned before it did. The per-card
        // close routes back through TradePage so one owner still holds the pin list; the Refresh
        // repaints the PIN chip on the planner row that card came from.
        _overlay.UnpinRouteRequested += pin =>
        {
            _tradePage?.UnpinRoute(pin);
            // Repaint the chips, do NOT Refresh(): that rebuilds the planner, the sell flow and the
            // price browser to dim one chip, and the planner rebuild alone re-ranks ~2,600 rows and
            // replays 25 rows of entrance cascade. Same reasoning as the PIN chip's own click.
            if (_activePage == "trade") _tradePage?.RefreshPinChips();
        };

        // Overlay planner (overlay planner spec, 2026-08-02). Same shape as the pin wiring above:
        // both sides are lazy, so the overlay-side subscriptions live here (the TradePage-side
        // half lives at InitTradePage, mirroring PinnedRouteChanged) and the initial budget push
        // below catches a session budget that existed before the overlay did.
        _overlay.PinRouteRequested += route =>
        {
            // Guarantee the pin owner exists before routing (task review finding, 2026-08-02): a
            // PLANNER card in the overlay ranks off App.Market alone, so a PIN click here could
            // land before the user ever opened the desktop Trade page, and the null-conditional
            // below would silently drop it (nothing saved, PushPinnedRoutesToOverlay pushing back
            // an empty list). InitTradePage is the same single-entry construction point
            // SetActivePage("trade") already uses; only called when _tradePage does not exist yet
            // so an already-constructed page never pays for another Refresh() on every pin click.
            // It does not touch PageTrade.Visibility (SetActivePage alone owns that), so building
            // the page here never shows it or switches away from whatever page is active.
            if (_tradePage == null) InitTradePage();
            _tradePage!.PinRoute(route);
            if (_activePage == "trade") _tradePage.RefreshPinChips();
            // No explicit overlay push: PinRoute's own PinnedRouteChanged (a toggle always
            // changes the list) already runs PushPinnedRoutesToOverlay, subscribed at InitTradePage.
        };
        _overlay.TradeSettingsChangedByOverlay += () => _tradePage?.ResyncSharedTradeSettings();
        _overlay.SetPlannerBudget(_tradePage?.CurrentSessionBudget);

        PushPinnedRoutesToOverlay();
    }

    private void PushPinnedRoutesToOverlay()
        => _overlay?.SetPinnedRoutes(AcceptedRoutesNow);

    private void ToggleOverlay_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            EnsureOverlay();

            if (!_overlay!.IsVisible)
                _overlay.Show();
            else
                _overlay.Hide();
        }
        catch (Exception ex)
        {
            // Log BEFORE the dialog (live find, 2026-08-02: an overlay build error showed
            // only the dialog and left nexus.log blind, so the diagnostic snapshot had nothing).
            Logger.Error("[WIN] overlay toggle failed - discarding the instance", ex);
            MessageBox.Show($"Overlay error:\n\n{ex.GetType().Name}: {ex.Message}\n\n{ex.StackTrace}",
                            "Overlay Error", MessageBoxButton.OK, MessageBoxImage.Error);
            // Cheap hardening only (low-priority finding, needs a double fault to matter): log a
            // Close() failure distinctly instead of letting it vanish into this catch block. If
            // Close() itself throws, OverlayWindow.OnClosed may not run to completion, leaving the
            // broken instance's App-level static-event subscriptions (Market/GameLog/Hauls/Shards/
            // OverlayGhostMode) alive even though _overlay is set to null right below.
            try { _overlay?.Close(); }
            catch (Exception closeEx) { Logger.Error("[WIN] overlay Close() failed while discarding a broken instance", closeEx); }
            _overlay = null;
        }
    }

    private void ApplyScanRegion(NexusApp.Models.ScanRegion r)
    {
        // Diagnostic for multi-monitor capture (issue #6): logs the stored region and the system
        // DPI. On a monitor whose scale differs from the primary, these coords won't line up with
        // the BitBlt screen-grab, which pins detection to the primary monitor.
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this);
        Logger.Info($"[SCAN] scan region set ({r.X},{r.Y}) {r.Width}x{r.Height}; main-window monitor DPI {dpi.DpiScaleX:0.##}x");

        App.Settings.Current.ScanRegion = r;
        App.Settings.Save();
        _vm.SetScanRegion(r);
        ShowScanIndicator(r);
    }

    private void RestoreScanRegion()
    {
        var r = App.Settings.Current.ScanRegion;
        if (r == null) return;
        _vm.SetScanRegion(r);
        ShowScanIndicator(r);
    }

    private void ShowScanIndicator(NexusApp.Models.ScanRegion r)
    {
        if (_scanIndicator == null)
        {
            _scanIndicator = new ScanIndicatorWindow();
            if (_boxVisible) { Logger.Info("[WIN] scan-indicator shown"); _scanIndicator.Show(); }
        }
        _scanIndicator.SetRegion(r);   // indicator positions itself in physical pixels (issue #6)
    }

    // ── Cargo-contract region (independent of the RS region above) ───────────────
    // The contract path uses its OWN settings key, OCR service, and a SEPARATE yellow
    // ScanIndicatorWindow - it never touches _scanIndicator / OcrService / the RS region.
    private void ApplyContractRegion(NexusApp.Models.ScanRegion r)
    {
        App.Settings.Current.ContractRegion = r;
        App.Settings.Save();
        App.ContractOcr.SetRegion(r.X, r.Y, r.Width, r.Height);
        EnsureContractIndicator();
        _contractIndicator!.SetRegion(r);   // positions itself in physical pixels (issue #6)
    }

    /// <summary>Flash the yellow contract box green to confirm an OCR scan paired with a haul (no-op if hidden).</summary>
    public void FlashContractIndicator() => _contractIndicator?.FlashGreen();

    // Shows/hides the yellow contract indicator. Subscribed to App.ContractBoxVisibilityChanged so it
    // runs no matter which surface flipped the box (overlay, Cargo Hauling page).
    private void ApplyContractBoxVisible(bool visible)
    {
        _contractBoxVisible = visible;
        EnsureContractIndicator();
        if (_contractIndicator == null) return;
        Logger.Info($"[WIN] contract-indicator {(visible ? "shown" : "hidden")}");
        if (visible) _contractIndicator.Show();
        else         _contractIndicator.Hide();
    }

    /// <summary>Pause/resume the RS auto-scan when neither Nexus nor Star Citizen is the foreground window.</summary>
    public void SetScanForegroundActive(bool relevant)
    {
        if (relevant) _vm.ResumeForBackground();
        else          _vm.PauseForBackground();
    }

    // Creates the yellow cargo-contract indicator on first use; a distinct ScanIndicatorWindow
    // instance from the magenta _scanIndicator. Restores any saved region and shows it if toggled on.
    private void EnsureContractIndicator()
    {
        if (_contractIndicator != null) return;
        _contractIndicator = new ScanIndicatorWindow(System.Windows.Media.Color.FromArgb(255, 255, 209, 0));   // clear gold/yellow
        if (App.Settings.Current.ContractRegion is { } saved) _contractIndicator.SetRegion(saved);
        if (_contractBoxVisible) { Logger.Info("[WIN] contract-indicator shown"); _contractIndicator.Show(); }
    }

    // Main-window focus changes round out the tab-out picture: if a user is pulled from the game
    // and the main window (not the overlay) gained focus, an [WIN] main activated line shows it.
    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        Logger.Info("[WIN] main window activated (gained focus)");
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        Logger.Info("[WIN] main window deactivated (lost focus)");
    }

    // ── Shopping ─────────────────────────────────────────────────────────────

    private void ShowShopping_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new ShoppingDialog(_vm) { Owner = this };
        dlg.ShowDialog();
    }

    // ── Window chrome ────────────────────────────────────────────────────────

    private void Help_Click(object sender, RoutedEventArgs e)
    {
        var help = new HelpDialog { Owner = this };
        help.ShowDialog();
        if (help.TutorialRequested) ShowTutorial();
    }
    private void About_Click(object sender, RoutedEventArgs e)
    {
        new AboutDialog { Owner = this }.ShowDialog();
    }

    private LogMonitorWindow? _logMonitor;

    // BETA: opens (or re-surfaces) the floating Game.log monitor - kept modeless and un-owned
    // so it can float over the game while you play. Reached from Settings → Game.log.
    public void ShowLogMonitor()
    {
        if (_logMonitor == null)
        {
            // Drives the shared App.GameLog session; the toast + Blueprint Library refresh
            // are wired centrally in App, so no seed names / callback are passed here.
            _logMonitor = new LogMonitorWindow();
            _logMonitor.Closed += (_, _) => _logMonitor = null;
        }
        if (_logMonitor.WindowState == WindowState.Minimized) _logMonitor.WindowState = WindowState.Normal;
        _logMonitor.Show();
        _logMonitor.Activate();
    }

    private AppLogMonitorWindow? _appLogMonitor;

    // Opens (or re-surfaces) the Nexus app-log monitor - Settings → Diagnostics. Modeless so it can
    // float beside the app while a bug is reproduced; its Save-snapshot button bundles a bug report.
    public void ShowAppLogMonitor()
    {
        if (_appLogMonitor == null)
        {
            _appLogMonitor = new AppLogMonitorWindow();
            _appLogMonitor.Closed += (_, _) => _appLogMonitor = null;
        }
        if (_appLogMonitor.WindowState == WindowState.Minimized) _appLogMonitor.WindowState = WindowState.Normal;
        _appLogMonitor.Show();
        _appLogMonitor.Activate();
    }

    // Called by the beta Game.log importer after it auto-marks ownership, so the
    // Blueprint page's owned count + nav reflect the change immediately.
    public void RefreshBlueprintOwnership()
    {
        if (!_bpInit) return;            // not visited yet - it'll read current ownership on first open
        UpdateOwnedCount();
        RenderBlueprintNav();
        // Rebuild the manifest landing so its "You own X of Y blueprints" line, percentage and
        // category bars reflect the new count live. Only when the landing is showing - if a single
        // blueprint's detail is open (_detailBpName != null) it has no manifest count, and rebuilding
        // would replace the detail the user is reading.
        if (_detailBpName == null) ShowBlueprintLanding();
    }

    // Blueprint Library → "Import owned from logs…": scans the configured Game.log + its logbackups
    // for blueprints already received and marks them owned. Shares the advanced monitor's exact flow
    // (BlueprintImportFlow), so both surfaces preview, confirm and report identically. (Beta)
    private async void BlueprintImportFromLogs_Click(object sender, RoutedEventArgs e)
    {
        var path = App.GameLog.StartPath();
        var prev = BpImportBtn.Content;
        BpImportBtn.IsEnabled = false;
        BpImportBtn.Content = "Scanning…";
        var result = await BlueprintImportFlow.RunAsync(this, path);
        BpImportBtn.Content = prev;
        BpImportBtn.IsEnabled = true;

        if (result.Refused)
        {
            MessageBox.Show(this, result.Status, "Import owned blueprints", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (result.FilesScanned == 0)
        {
            MessageBox.Show(this,
                "Couldn't find a Star Citizen Game.log to scan. Set its location in Settings, then try again.",
                "Import owned blueprints", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (result.Applied) RefreshBlueprintOwnership();   // reflect the new ownership in the count + nav
    }

    // Blueprint Library → "Import from SCMDB…": reads a scmdb.net blueprint-tracking export and
    // marks recognized, completed blueprints owned (issue #3). FILE IMPORT ONLY - mirrors the
    // Game.log import's shape via the small ScmdbImportFlow rather than touching that flow;
    // RefreshBlueprintOwnership fires via App.GameLog.BulkOwnershipChanged (wired in the ctor),
    // same path the Game.log import already uses.
    private void BlueprintImportFromScmdb_Click(object sender, RoutedEventArgs e) => ScmdbImportFlow.Run(this);

    // Mirrors AppSettings.cs's own default property values (WindowLeft/Top/Width/Height) - the
    // rectangle a fresh install (or a saved rect that lands on no connected display) restores to.
    private static readonly Rect DefaultWindowRect = new(100, 100, 1280, 820);

    // Clamps the persisted rect onto the currently connected desktop before applying it: a window
    // last positioned on a second monitor that has since been disconnected, undocked, or resized
    // would otherwise restore fully or mostly off-screen with no in-app recovery path (mouse-only,
    // no menu bar). DIP-level clamping via SystemParameters is sufficient here - unlike the overlay,
    // MainWindow is a normal taskbar window with no Win32 physical-px positioning of its own.
    private void RestoreWindowPosition()
    {
        var s = App.Settings.Current;
        double left = s.WindowLeft, top = s.WindowTop, width = s.WindowWidth, height = s.WindowHeight;

        var virtualScreen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                                      SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        // Math.Max guards a corrupted/negative saved width or height, which Rect's constructor
        // would otherwise throw on.
        var saved = new Rect(left, top, Math.Max(width, 0), Math.Max(height, 0));

        Rect restore;
        if (!virtualScreen.IntersectsWith(saved))
        {
            // Saved rect intersects no connected display at all - fall back to the shipped
            // defaults rather than opening off-screen.
            restore = DefaultWindowRect;
            Logger.Info("[WIN] Main window position reset to defaults (saved rect off every display)");
        }
        else
        {
            // Clamp saved.Width/saved.Height (already Math.Max(.., 0)-guarded above), not the raw
            // width/height locals - a negative saved size (corrupted settings.json) still passes
            // IntersectsWith via its zero-area saved rect, and re-reading the raw negative value
            // here fed a negative Height/Width into the new Rect below, throwing ArgumentException
            // out of the MainWindow constructor (an unhandled startup crash) instead of clamping.
            double clampedWidth = Math.Min(saved.Width, virtualScreen.Width);
            double clampedHeight = Math.Min(saved.Height, virtualScreen.Height);
            double clampedLeft = Math.Clamp(left, virtualScreen.Left, virtualScreen.Left + virtualScreen.Width - clampedWidth);
            double clampedTop = Math.Clamp(top, virtualScreen.Top, virtualScreen.Top + virtualScreen.Height - clampedHeight);
            restore = new Rect(clampedLeft, clampedTop, clampedWidth, clampedHeight);
            if (clampedLeft != left || clampedTop != top || clampedWidth != width || clampedHeight != height)
                Logger.Info("[WIN] Main window position clamped onto the visible desktop");
        }

        Left = restore.Left; Top = restore.Top;
        Width = restore.Width; Height = restore.Height;
    }

    private void SaveWindowPosition()
    {
        App.Settings.Current.WindowLeft = Left; App.Settings.Current.WindowTop = Top;
        App.Settings.Current.WindowWidth = Width; App.Settings.Current.WindowHeight = Height;
        App.Settings.Save();
    }

}
