using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace NexusApp.Services.Telemetry;

/// <summary>Keeps one read-only connection to the telemetry service of the game while the player
/// allows it, and publishes the connection state and the aUEC balance.
///
/// One background loop does all the work: it reads frames, and every half second it checks the
/// consent, the game process and the game profile. The clock and the delay are injected, so tests
/// control time. State and both events reach subscribers through post, on the UI thread.</summary>
public sealed class TelemetryService : IDisposable
{
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan StateHold = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan FrozenAfter = TimeSpan.FromSeconds(5);
    // The game sends about 20 frames a second, also in menus, so a long silence means a dead connection.
    private static readonly TimeSpan SilenceLimit = TimeSpan.FromSeconds(30);
    // The process check reports "not running" for about 2 s when the Game.log tail is pointed at a
    // file again, so a shorter absence does not end the game session.
    private static readonly TimeSpan GameCloseGrace = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan BusyRetry = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan LongestRetry = TimeSpan.FromSeconds(30);

    private readonly Func<bool?> _consent;
    private readonly Func<bool> _isDemo;
    private readonly Func<bool> _gameRunning;
    private readonly Func<string?> _buildRoot;
    private readonly Func<string, TelemetryProfile> _readProfile;
    private readonly bool _profileIsFile;
    private readonly Func<int, ITelemetryFrameSource> _sourceFactory;
    private readonly Func<int, bool> _portOwnedByGame;
    private readonly Func<DateTime> _utcNow;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly Action<Action> _post;
    private readonly GameLogSubscription? _sub;
    private readonly CancellationTokenSource _stop = new();

    // Shared between the loop and the UI thread, guarded by _gate.
    private readonly object _gate = new();
    private bool _started, _disposed, _feedValueThisSession;
    private int? _serverPort;   // from the "server is running" line of the current game session
    private string? _serverRoot;   // the build root whose Game.log had that line
    private bool _portNotOwned;  // the last check found that the game does not own that port
    private bool _serverLineForgotten;  // the next dial must not wait for a retry of the old line
    private TelemetryState _state = TelemetryState.NotAsked;
    private DateTime? _lastFrameUtc;
    private TaskCompletionSource _wake = NewSignal();

    // Everything below belongs to the loop.
    private string? _root;   // the build root that the current connection is for
    private bool _wasOn, _gameMissing, _everConnected;
    private volatile bool _gameOpen;   // the UI thread reads it
    private DateTime _gameStart, _gameMissingSince;

    private bool _profileStale = true, _profileEnabled, _hasPassphrase;
    private (string Root, DateTime Written) _profileSeen;

    private CancellationTokenSource? _connection;
    private IAsyncEnumerator<TelemetryFrame>? _frames;
    private Task<bool>? _next;
    private DateTime _heardAt;   // the dial, then each frame, repeated ones included
    private bool _connected, _inPlay, _hasBalance;
    private ulong _sequence;
    private DateTime _sequenceSince;
    private long? _lastBalance;

    // The passphrase itself is never kept. A keyed hash is enough to see that it changed.
    private readonly byte[] _markKey = RandomNumberGenerator.GetBytes(32);
    private byte[]? _dialledMark;
    private bool _refused;
    private bool _stoppedAtGate, _notOwnedLogged;
    private TimeSpan _nextRetry = FirstRetry, _retryWait, _loggedWait;
    private DateTime _retryFrom;

    private TelemetryState _raw = TelemetryState.NotAsked, _posted = TelemetryState.NotAsked;
    private DateTime _rawSince;
    private string? _loggedFault;

    public TelemetryService(Func<bool?> consent, Func<bool> isDemo, Func<bool> gameRunning, Func<string?> buildRoot,
        GameLogFeed? feed = null, Func<string, TelemetryProfile>? readProfile = null,
        Func<int, ITelemetryFrameSource>? sourceFactory = null, Func<DateTime>? utcNow = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null, Action<Action>? post = null,
        Func<int, bool>? portOwnedByGame = null, Func<int, int, bool>? connectionOwnedByGame = null)
    {
        _consent = consent;
        _isDemo = isDemo;
        _gameRunning = gameRunning;
        _buildRoot = buildRoot;
        _readProfile = readProfile ?? GameProfileReader.Read;
        _profileIsFile = readProfile is null;
        _sourceFactory = sourceFactory ?? (port => new GrpcTelemetryFrameSource(port, connectionOwnedByGame));
        _portOwnedByGame = portOwnedByGame ?? LoopbackPortOwner.OwnedByGame;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _delay = delay ?? Task.Delay;
        _post = post ?? (a => System.Windows.Application.Current?.Dispatcher.BeginInvoke(a));
        // Replay is on because the line is written at game start, which can be before Nexus starts.
        _sub = feed?.Subscribe(e => IngestLogLine(e.Raw, e.IsReplay), includeReplay: true, onLogReset: ForgetServerLine,
            onStarted: (_, replayed) => { if (replayed) ForgetServerLine(); });
    }

    public TelemetryState State { get { lock (_gate) return _state; } }
    public bool IsLive => State == TelemetryState.Live;
    public WalletFeed WalletFeed { get { lock (_gate) return TelemetryNotice.WalletFeedFor(_state, _feedValueThisSession); } }

    /// <summary>The game said in this session that its service runs. False while another process has the
    /// port, because the line is then no longer true.</summary>
    public bool ServerRunningLineSeen { get { lock (_gate) return _serverPort is not null && !_portNotOwned; } }

    /// <summary>When the last new frame arrived. The game can send an old frame again: that does not count.</summary>
    public DateTime? LastFrameUtc { get { lock (_gate) return _lastFrameUtc; } }

    /// <summary>State changed. A state is published after it holds for one second. Off and NotAsked are
    /// published at once.</summary>
    public event Action? StateChanged;

    /// <summary>(balance, utc, firstOfConnection). Raised at once, for a balance that is not zero and
    /// differs from the last one on this connection.</summary>
    public event Action<long, DateTime, bool>? BalanceChanged;

    public void Start()
    {
        lock (_gate)
        {
            if (_started || _disposed) return;
            _started = true;
        }
        _ = Task.Run(() => RunAsync(_stop.Token));
    }

    /// <summary>Applies a changed consent setting now, not at the next check. It wakes the loop, which owns
    /// the state, so the new state is published just after this returns.</summary>
    public void Refresh()
    {
        lock (_gate) _wake.TrySetResult();
    }

    internal void IngestLogLine(string raw, bool isReplay = false)
    {
        if (!TelemetryLogLines.TryParseServerRunning(raw, out var port)) return;
        // With the game closed, a replayed log is from an earlier game. _gameOpen also covers the short
        // time after the tail is pointed at a file, when the process check reports "not running".
        if (isReplay && !_gameOpen && !_gameRunning()) return;
        var root = _buildRoot();
        lock (_gate) (_serverPort, _serverRoot) = (port, root);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        _sub?.Dispose();
        _ = _stop.CancelAsync();   // the callbacks run elsewhere, so the UI thread does not wait
    }

    internal void ForgetServerLine()
    {
        lock (_gate)
        {
            _serverPort = null;
            _portNotOwned = false;
            _serverLineForgotten = true;
        }
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private async Task RunAsync(CancellationToken stop)
    {
        Task? tick = null;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                Task wake;
                lock (_gate)
                {
                    if (_wake.Task.IsCompleted) _wake = NewSignal();
                    wake = _wake.Task;
                }
                var checkedAll = false;
                try
                {
                    // Without consent a waiting frame is not read, and Step closes the connection.
                    if (_next is { IsCompleted: true } && Consent() == true) TakeNext();
                    Step();
                    _loggedFault = null;
                    checkedAll = true;
                }
                catch (Exception ex)
                {
                    // The type only: a message can carry a value that must stay out of the log.
                    var fault = ex.GetType().Name;
                    if (fault != _loggedFault) Logger.Error($"[TEL] check failed ({fault})");
                    _loggedFault = fault;
                }
                // After a fault the next check waits for the delay, so a fault that stays cannot spin.
                var next = checkedAll ? _next : null;
                if (next is { IsCompleted: true }) continue;
                if (tick is null or { IsCompleted: true }) tick = _delay(Tick, stop);
                await Task.WhenAny(tick, wake, next ?? wake).ConfigureAwait(false);
            }
        }
        finally
        {
            Disconnect();
        }
    }

    // The demo profile must not connect, whatever the setting says.
    private bool? Consent() => _isDemo() ? false : _consent();

    // One check of everything that can change without a frame.
    private void Step()
    {
        var now = _utcNow();
        var consent = Consent();
        var running = _gameRunning();
        TrackGame(running, now);
        TrackRoot(now);

        var on = consent == true;
        if (on != _wasOn)
        {
            _wasOn = on;
            Disconnect();
            ForgetAttempts();
        }
        if (_frames is not null && Since(ref _heardAt, now) >= SilenceLimit) EndConnection(null);
        if (on && running && !_connected) Dial(now);
        Publish(consent, running, now);
    }

    private void TrackGame(bool running, DateTime now)
    {
        if (running)
        {
            _gameMissing = false;
            if (_gameOpen) return;
            _gameOpen = true;
            _notOwnedLogged = false;
            _gameStart = now;
            ForgetAttempts();
            return;
        }
        if (!_gameOpen) return;
        if (!_gameMissing)
        {
            _gameMissing = true;
            _gameMissingSince = now;
        }
        if (Since(ref _gameMissingSince, now) < GameCloseGrace) return;
        _gameOpen = false;
        _everConnected = false;
        Disconnect();
        ForgetServerLine();
        lock (_gate) _feedValueThisSession = false;
    }

    // Another build root is another game channel with its own wallet, so it starts like a new game.
    private void TrackRoot(DateTime now)
    {
        var root = _buildRoot();
        if (SameRoot(root, _root)) return;
        _root = root;
        if (_frames is not null) Logger.Info("[TEL] game folder changed, connection closed");
        _everConnected = false;
        _notOwnedLogged = false;
        _gameStart = now;
        Disconnect();
        ForgetAttempts();
        lock (_gate)
        {
            _feedValueThisSession = false;
            // The log of the new folder can be read before this check. Its line must stay.
            if (!SameRoot(_serverRoot, root)) ForgetServerLine();
        }
    }

    private static bool SameRoot(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private void ForgetAttempts()
    {
        _refused = false;
        _profileStale = true;
        ForgetWaits();
    }

    private void ForgetWaits()
    {
        _nextRetry = FirstRetry;
        _retryWait = _loggedWait = TimeSpan.Zero;
    }

    private void Dial(DateTime now)
    {
        var root = _root;
        TelemetryProfile? profile = _profileStale || ProfileCanDiffer(root) ? LoadProfile(root) : null;
        if (_frames is not null || !_profileEnabled || !_hasPassphrase) return;

        // Another local program can listen on the port. The passphrase goes out only after the game
        // itself says, in this session, that its service runs there, and only while the game owns it.
        int? serverPort;
        bool forgotten;
        lock (_gate)
        {
            serverPort = _serverPort;
            forgotten = _serverLineForgotten;
            _serverLineForgotten = false;
        }
        if (forgotten) ForgetWaits();
        if (serverPort is not { } port) return;

        if (_refused)
        {
            // The same passphrase would be refused again, so wait for the game to save another one.
            if (profile?.Passphrase is not { } saved || Mark(saved).AsSpan().SequenceEqual(_dialledMark)) return;
            _refused = false;
        }
        else if (Since(ref _retryFrom, now) < _retryWait) return;

        if (!GameOwnsPort(port))
        {
            ScheduleRetry(_nextRetry);
            return;
        }

        profile ??= LoadProfile(root);
        if (profile is { Enabled: true, Passphrase: { } passphrase }) Connect(port, passphrase, now);
    }

    private bool GameOwnsPort(int port)
    {
        bool owned;
        try { owned = _portOwnedByGame(port); }
        catch { owned = false; }   // not known is not enough to send the passphrase
        // Only after a stop at this check: a dial that fails later must keep its longer waits.
        if (owned && _stoppedAtGate) _nextRetry = FirstRetry;
        _stoppedAtGate = !owned;
        if (owned) lock (_gate) _portNotOwned = false;
        else NotePortNotOwned();
        return owned;
    }

    private void NotePortNotOwned()
    {
        lock (_gate) _portNotOwned = true;
        if (!_notOwnedLogged) Logger.Info("[TEL] the game does not own the port, no connection");
        _notOwnedLogged = true;
    }

    // A profile that is off is read at each check: the game can be part way through the file.
    private bool ProfileCanDiffer(string? root) =>
        !_profileIsFile || !_profileEnabled || !_hasPassphrase || root is null || _profileSeen != (root, WrittenUtc(root));

    private static DateTime WrittenUtc(string root)
    {
        try { return File.GetLastWriteTimeUtc(GameProfileReader.ProfilePath(root)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return default; }
    }

    private TelemetryProfile LoadProfile(string? root)
    {
        _profileStale = false;
        // The time is taken before the read, so a write during the read is seen at the next check.
        if (root is not null && _profileIsFile) _profileSeen = (root, WrittenUtc(root));
        var profile = root is null ? new TelemetryProfile(false, null) : _readProfile(root);
        _profileEnabled = profile.Enabled;
        _hasPassphrase = !string.IsNullOrEmpty(profile.Passphrase);
        return profile;
    }

    private byte[] Mark(string passphrase) => HMACSHA256.HashData(_markKey, Encoding.UTF8.GetBytes(passphrase));

    private void Connect(int port, string passphrase, DateTime now)
    {
        _dialledMark = Mark(passphrase);
        _heardAt = now;
        _lastBalance = null;
        _connection = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        _frames = _sourceFactory(port).ReadAsync(passphrase, _connection.Token).GetAsyncEnumerator(_connection.Token);
        _next = _frames.MoveNextAsync().AsTask();
    }

    private void Disconnect()
    {
        if (_frames is { } frames) _ = CloseAsync(frames, _next, _connection!);
        _frames = null;
        _next = null;
        _connection = null;
        _connected = _inPlay = _hasBalance = false;
    }

    // Not awaited by the loop: a slow close must not stop the checks.
    private static async Task CloseAsync(IAsyncEnumerator<TelemetryFrame> frames, Task<bool>? next, CancellationTokenSource connection)
    {
        try
        {
            await connection.CancelAsync().ConfigureAwait(false);
            if (next is not null) await next.ConfigureAwait(false);   // the source cannot close during a read
        }
        catch { /* a cancelled read ends with an exception */ }
        try { await frames.DisposeAsync().ConfigureAwait(false); }
        catch { /* the connection is already gone */ }
        connection.Dispose();
    }

    private void TakeNext()
    {
        var done = _next!;
        _next = null;
        if (done.IsCompletedSuccessfully && done.Result)
        {
            var frame = _frames!.Current;
            _next = _frames.MoveNextAsync().AsTask();
            OnFrame(frame);
        }
        else
        {
            EndConnection(done.Exception?.InnerException);
        }
    }

    private void EndConnection(Exception? error)
    {
        Disconnect();
        if (error is TelemetryRefusedException)
        {
            _refused = true;
            _profileStale = true;
            Logger.Info("[TEL] refused, reading the profile again");
            return;
        }
        // The source checks who has the other end of the open connection, before it sends the passphrase.
        if (error is TelemetryNotGameException) NotePortNotOwned();
        ScheduleRetry(error is TelemetryBusyException && _nextRetry < BusyRetry ? BusyRetry : _nextRetry);
    }

    private void ScheduleRetry(TimeSpan wait)
    {
        _retryFrom = _utcNow();
        _retryWait = wait;
        _nextRetry = _nextRetry * 2 < LongestRetry ? _nextRetry * 2 : LongestRetry;
        // The longest wait can repeat for hours, so only a changed wait is logged.
        if (_retryWait != _loggedWait) Logger.Info($"[TEL] retry in {(int)_retryWait.TotalSeconds}s");
        _loggedWait = _retryWait;
    }

    private void OnFrame(TelemetryFrame frame)
    {
        var now = _utcNow();
        var isNew = !_connected || frame.Sequence != _sequence;
        _connected = _everConnected = true;
        _heardAt = now;
        _nextRetry = FirstRetry;
        _loggedWait = TimeSpan.Zero;
        _sequence = frame.Sequence;
        _inPlay = frame.InPlay;
        if (isNew || !frame.InPlay) _sequenceSince = now;   // a still frame is normal in menus and loading
        if (isNew) lock (_gate) _lastFrameUtc = now;

        var balance = frame.HasActor ? frame.Balance : 0;
        _hasBalance = balance != 0;   // 0 means unknown
        if (balance == 0 || balance == _lastBalance) return;
        var first = _lastBalance is null;
        _lastBalance = balance;
        lock (_gate) _feedValueThisSession = true;
        // This can wait in the UI queue while the player switches telemetry off or changes the game folder.
        var root = _root;
        Post(() =>
        {
            if (Consent() == true && SameRoot(_buildRoot(), root)) BalanceChanged?.Invoke(balance, now, first);
        });
    }

    private void Publish(bool? consent, bool running, DateTime now)
    {
        var raw = TelemetryDoctor.Evaluate(new TelemetryInputs(consent, running, _profileEnabled, _hasPassphrase,
            ServerRunningLineSeen, _refused, _everConnected, FramesArriving: _connected,
            Frozen: _connected && _inPlay && Since(ref _sequenceSince, now) >= FrozenAfter,
            _hasBalance, SinceGameStart: Since(ref _gameStart, now)));
        if (raw != _raw)
        {
            _raw = raw;
            _rawSince = now;
        }
        if (raw == _posted) return;
        // The hold removes flicker. An answer from the player does not flicker and must show at once.
        if (raw is not (TelemetryState.Off or TelemetryState.NotAsked) && Since(ref _rawSince, now) < StateHold) return;
        _posted = raw;
        Logger.Info($"[TEL] state {raw}");
        Post(() =>
        {
            lock (_gate) _state = raw;
            StateChanged?.Invoke();
        });
    }

    private void Post(Action action) => _post(() =>
    {
        lock (_gate) if (_disposed) return;
        action();
    });

    // The PC clock can be set back. The interval then starts again, so no wait gets longer than planned.
    private static TimeSpan Since(ref DateTime start, DateTime now)
    {
        if (now < start) start = now;
        return now - start;
    }
}
