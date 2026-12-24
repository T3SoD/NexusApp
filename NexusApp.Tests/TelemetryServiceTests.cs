using System.IO;
using NexusApp.Services;
using NexusApp.Services.Telemetry;
using Xunit;

namespace NexusApp.Tests;

// The service runs on its own task, but no test waits for real time. Rig holds the clock and the
// delay. The service asks for a new delay only when it has handled everything that came before, so
// that request is the signal that the assertions can run.
// This class and GrpcTelemetryFrameSourceTests write the same lines to the shared log, so they do not
// run at the same time.
[Collection("Telemetry log")]
public class TelemetryServiceTests
{
    private const string Passphrase = "alpha-bravo-charlie";
    private const string ServerLine = "<GameTelemetry> Local services server is running on 127.0.0.1:2942";
    private const string ServerLineOtherPort = "<GameTelemetry> Local services server is running on 127.0.0.1:3100";
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(30);   // only ends a hung test
    // Past the grace of a starting game, plus the hold of a new state and one check.
    private static readonly TimeSpan PastGrace = TelemetryDoctor.ConnectGrace + TimeSpan.FromSeconds(2);
    private static TimeSpan Sec(double seconds) => TimeSpan.FromSeconds(seconds);

    private sealed class FakeConnection(int port, string passphrase, DateTime openedUtc, CancellationToken ct)
        : IAsyncEnumerable<TelemetryFrame>, IAsyncEnumerator<TelemetryFrame>
    {
        private readonly object _gate = new();
        private readonly Queue<(TelemetryFrame? Frame, Exception? Error)> _script = new();
        private TaskCompletionSource<bool>? _waiting;

        public int Port { get; } = port;
        public string Passphrase { get; } = passphrase;
        public DateTime OpenedUtc { get; } = openedUtc;
        public bool Cancelled => ct.IsCancellationRequested;
        public TelemetryFrame Current { get; private set; } = null!;

        public void Emit(TelemetryFrame frame) => Add(frame, null);
        public void Fail(Exception error) => Add(null, error);
        public void End() => Add(null, null);

        private void Add(TelemetryFrame? frame, Exception? error)
        {
            lock (_gate)
            {
                _script.Enqueue((frame, error));
                if (_waiting is not { } waiting) return;
                _waiting = null;
                Play(waiting);
            }
        }

        private void Play(TaskCompletionSource<bool> next)
        {
            var (frame, error) = _script.Dequeue();
            if (frame is not null) Current = frame;
            if (error is not null) next.TrySetException(error);
            else next.TrySetResult(frame is not null);
        }

        public ValueTask<bool> MoveNextAsync()
        {
            var next = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_gate)
            {
                if (_script.Count > 0) Play(next);
                else _waiting = next;
            }
            ct.Register(() => next.TrySetCanceled(ct));
            return new ValueTask<bool>(next.Task);
        }

        public IAsyncEnumerator<TelemetryFrame> GetAsyncEnumerator(CancellationToken cancellationToken = default) => this;
        public ValueTask DisposeAsync() => default;
    }

    private sealed class FakeSource(Func<string, CancellationToken, FakeConnection> open) : ITelemetryFrameSource
    {
        public IAsyncEnumerable<TelemetryFrame> ReadAsync(string passphrase, CancellationToken ct) => open(passphrase, ct);
    }

    private sealed class Rig : IDisposable
    {
        private readonly object _gate = new();
        private readonly SemaphoreSlim _armed = new(0);
        private TaskCompletionSource _tick = null!;
        private DateTime _tickDue;
        private DateTime _now = new(2026, 12, 24, 10, 0, 0, DateTimeKind.Utc);
        private ulong _sequence;

        /// <summary>Feeds the "server is running" line before the start: without it the service does not dial.</summary>
        public bool GameLogHasServerLine = true;
        public volatile bool Demo;
        public volatile bool GameRunning = true;
        public volatile TelemetryProfile Profile = new(true, Passphrase);
        public volatile string? BuildRoot;
        public volatile Action<FakeConnection>? OnConnect;
        public volatile Action<Action> Post = a => a();
        public volatile Func<int, bool> PortOwnedByGame = _ => true;
        public List<int> OwnerChecks { get; } = new();
        private volatile object? _consent = true;
        private int _profileReads;

        public bool? Consent { set => _consent = value; }
        public int ProfileReads => Volatile.Read(ref _profileReads);
        public List<FakeConnection> Connections { get; } = new();
        public List<TelemetryState> States { get; } = new();
        public List<(long Balance, DateTime Utc, bool First)> Balances { get; } = new();
        public TelemetryService Service { get; }

        public Rig(string? realProfileRoot = null)
        {
            BuildRoot = realProfileRoot ?? @"C:\test-game";
            Service = new TelemetryService(
                consent: () => (bool?)_consent,
                isDemo: () => Demo,
                gameRunning: () => GameRunning,
                buildRoot: () => BuildRoot,
                readProfile: realProfileRoot is not null ? null : _ =>
                {
                    Interlocked.Increment(ref _profileReads);
                    return Profile;
                },
                sourceFactory: port => new FakeSource((passphrase, ct) =>
                {
                    var connection = new FakeConnection(port, passphrase, Now, ct);
                    OnConnect?.Invoke(connection);
                    lock (Connections) Connections.Add(connection);
                    return connection;
                }),
                utcNow: () => Now,
                delay: Delay,
                post: a => Post(a),
                portOwnedByGame: port =>
                {
                    OwnerChecks.Add(port);
                    return PortOwnedByGame(port);
                });
            Service.StateChanged += () => States.Add(Service.State);
            Service.BalanceChanged += (balance, utc, first) => Balances.Add((balance, utc, first));
        }

        public DateTime Now
        {
            get { lock (_gate) return _now; }
            set { lock (_gate) _now = value; }
        }

        public int ConnectionCount { get { lock (Connections) return Connections.Count; } }
        public FakeConnection Last { get { lock (Connections) return Connections[^1]; } }

        private Task Delay(TimeSpan length, CancellationToken ct)
        {
            var tick = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            ct.Register(() => tick.TrySetCanceled(ct));
            lock (_gate)
            {
                _tick = tick;
                _tickDue = _now + length;
            }
            _armed.Release();
            return tick.Task;
        }

        public void Start()
        {
            if (GameLogHasServerLine) Service.IngestLogLine(ServerLine);
            Service.Start();
            WaitUntilIdle();
        }

        private void WaitUntilIdle() => Assert.True(_armed.Wait(Guard), "The service did not ask for its next delay.");

        // Ends the current delay with no time passed: the service handles what is waiting.
        public void Settle()
        {
            TaskCompletionSource tick;
            lock (_gate) tick = _tick;
            tick.TrySetResult();
            WaitUntilIdle();
        }

        // Moves the clock and ends each delay at the moment it is due.
        public void Advance(TimeSpan by)
        {
            var end = Now + by;
            while (true)
            {
                lock (_gate)
                {
                    if (_tickDue > end) break;
                    if (_tickDue > _now) _now = _tickDue;
                }
                Settle();
            }
            Now = end;
        }

        public void Emit(long balance, bool inPlay = true, bool sameSequence = false)
        {
            if (!sameSequence) _sequence++;
            Last.Emit(new TelemetryFrame(_sequence, inPlay, HasActor: true, balance));
            Settle();
        }

        public void GoLive(long balance = 500_000)
        {
            Start();
            Emit(balance);
            Advance(Sec(1.5));
            Assert.Equal(TelemetryState.Live, Service.State);
        }

        public void Dispose() => Service.Dispose();
    }

    [Fact]
    public void InertWithoutConsent()
    {
        using var rig = new Rig { Consent = null };
        rig.Start();
        rig.Advance(Sec(5));

        Assert.Equal(0, rig.ConnectionCount);
        Assert.Equal(0, rig.ProfileReads);
        Assert.Equal(TelemetryState.NotAsked, rig.Service.State);
    }

    [Fact]
    public void InertInDemoProfile()
    {
        using var rig = new Rig { Demo = true };
        rig.Start();
        rig.Advance(Sec(5));

        Assert.Equal(0, rig.ConnectionCount);
        Assert.Equal(0, rig.ProfileReads);
        Assert.Equal(TelemetryState.Off, rig.Service.State);
    }

    [Fact]
    public void GoesLiveOnAFrameWithABalance()
    {
        using var rig = new Rig();
        rig.Start();
        var received = rig.Now;
        rig.Emit(500_000);

        Assert.Equal((500_000L, received, true), Assert.Single(rig.Balances));   // the balance is not held
        rig.Advance(Sec(0.5));
        Assert.False(rig.Service.IsLive);

        rig.Advance(Sec(1));
        Assert.Equal(TelemetryState.Live, Assert.Single(rig.States));
        Assert.True(rig.Service.IsLive);
        Assert.Equal(WalletFeed.Live, rig.Service.WalletFeed);
        Assert.Equal(received, rig.Service.LastFrameUtc);
        Assert.Single(rig.Balances);
        Assert.Equal(Passphrase, rig.Last.Passphrase);
    }

    [Fact]
    public void SameBalanceIsNotRaisedTwice()
    {
        using var rig = new Rig();
        rig.Start();
        rig.Emit(500_000);
        rig.Emit(500_000);
        rig.Emit(500_000);

        Assert.Single(rig.Balances);
    }

    [Fact]
    public void SecondChangeIsNotFirstOfConnection()
    {
        using var rig = new Rig();
        rig.Start();
        rig.Emit(500_000);
        rig.Emit(499_735);

        Assert.Equal(new[] { (500_000L, true), (499_735L, false) }, rig.Balances.Select(b => (b.Balance, b.First)));
    }

    [Fact]
    public void ZeroBalanceIsIgnored()
    {
        using var rig = new Rig();
        rig.GoLive();
        rig.Emit(0);
        rig.Advance(Sec(1.5));

        Assert.Equal(TelemetryState.ConnectedNoCharacter, rig.Service.State);
        Assert.Equal(WalletFeed.Waiting, rig.Service.WalletFeed);
        Assert.Equal(500_000, Assert.Single(rig.Balances).Balance);
    }

    [Fact]
    public void RefusalReadsTheProfileAgainOnce()
    {
        using var rig = new Rig { OnConnect = c => c.Fail(new TelemetryRefusedException()) };
        rig.Start();

        Assert.Equal(2, rig.ProfileReads);   // the game start, then the refusal: no time has passed
        rig.Advance(Sec(60));
        Assert.Equal(1, rig.ConnectionCount);
        Assert.Equal(TelemetryState.Refused, rig.Service.State);
    }

    [Fact]
    public void NewPassphraseReconnects()
    {
        using var rig = new Rig { OnConnect = c => c.Fail(new TelemetryRefusedException()) };
        rig.Start();
        rig.Advance(Sec(5));
        Assert.Equal(TelemetryState.Refused, rig.Service.State);

        rig.OnConnect = null;
        rig.Profile = new TelemetryProfile(true, "delta-echo-foxtrot");
        rig.Advance(Sec(5));

        Assert.Equal(2, rig.ConnectionCount);
        Assert.Equal("delta-echo-foxtrot", rig.Last.Passphrase);
        Assert.Equal(TelemetryState.Connecting, rig.Service.State);
    }

    [Fact]
    public void BusyWaitsAtLeastTwoSeconds()
    {
        using var rig = new Rig { OnConnect = c => c.Fail(new TelemetryBusyException()) };
        rig.Start();
        rig.Advance(Sec(1.5));
        Assert.Equal(1, rig.ConnectionCount);

        rig.Advance(Sec(0.5));
        Assert.Equal(2, rig.ConnectionCount);
    }

    [Fact]
    public void RetryDoublesToThirtySeconds()
    {
        using var rig = new Rig { OnConnect = c => c.Fail(new IOException()) };
        rig.Start();
        rig.Advance(Sec(1 + 2 + 4 + 8 + 16 + 30 + 30));

        var opened = rig.Connections.Select(c => c.OpenedUtc).ToList();
        var waits = opened.Skip(1).Zip(opened, (next, previous) => (next - previous).TotalSeconds);
        Assert.Equal(new double[] { 1, 2, 4, 8, 16, 30, 30 }, waits);
    }

    [Fact]
    public void RetryResetsAfterAFrame()
    {
        using var rig = new Rig { OnConnect = c => c.Fail(new IOException()) };
        rig.Start();
        rig.Advance(Sec(1 + 2));
        rig.OnConnect = null;
        rig.Advance(Sec(4));
        Assert.Equal(4, rig.ConnectionCount);

        rig.Emit(500_000);
        rig.Last.Fail(new IOException());
        rig.Settle();
        rig.Advance(Sec(0.5));
        Assert.Equal(4, rig.ConnectionCount);
        rig.Advance(Sec(0.5));
        Assert.Equal(5, rig.ConnectionCount);
    }

    [Fact]
    public void FrozenAfterFiveSecondsInPlay()
    {
        using var rig = new Rig();
        rig.Start();
        rig.Emit(500_000);
        var lastNew = rig.Now;
        rig.Advance(Sec(4.5));
        rig.Emit(500_000, sameSequence: true);   // the game sends the same frame again
        Assert.Equal(TelemetryState.Live, rig.Service.State);

        rig.Advance(Sec(2));
        Assert.Equal(TelemetryState.Frozen, rig.Service.State);
        Assert.Equal(WalletFeed.Held, rig.Service.WalletFeed);
        Assert.Equal(lastNew, rig.Service.LastFrameUtc);

        rig.Emit(500_000);
        rig.Advance(Sec(1.5));
        Assert.Equal(TelemetryState.Live, rig.Service.State);
    }

    [Fact]
    public void StillFrameInMenuIsNotFrozen()
    {
        using var rig = new Rig();
        rig.Start();
        rig.Emit(500_000, inPlay: false);
        rig.Advance(Sec(10));
        rig.Emit(500_000, inPlay: false, sameSequence: true);
        rig.Advance(Sec(2));

        Assert.Equal(TelemetryState.Live, Assert.Single(rig.States));
    }

    [Fact]
    public void StreamEndGivesReconnecting()
    {
        using var rig = new Rig { OnConnect = null };
        rig.GoLive();
        rig.Last.End();
        rig.Settle();
        rig.Advance(Sec(1.5));
        Assert.Equal(TelemetryState.Reconnecting, rig.Service.State);
        Assert.Equal(WalletFeed.Held, rig.Service.WalletFeed);
        Assert.Equal(2, rig.ConnectionCount);

        rig.Emit(500_000);
        Assert.Equal(new[] { (500_000L, true), (500_000L, true) }, rig.Balances.Select(b => (b.Balance, b.First)));
    }

    [Fact]
    public void StateHoldsOneSecondBeforePublish()
    {
        using var rig = new Rig();
        rig.GoLive();
        rig.States.Clear();

        rig.Emit(0);
        rig.Advance(Sec(0.5));
        rig.Emit(500_000);
        rig.Advance(Sec(3));

        Assert.Empty(rig.States);
        Assert.Equal(TelemetryState.Live, rig.Service.State);
    }

    [Fact]
    public void RefreshStartsWhenConsentTurnsOn()
    {
        using var rig = new Rig { Consent = false };
        rig.Start();
        rig.Advance(Sec(2));
        Assert.Equal(0, rig.ConnectionCount);

        rig.Consent = true;
        rig.Service.Refresh();

        // No delay ends here, so only Refresh can cause the connection.
        Assert.True(SpinWait.SpinUntil(() => rig.ConnectionCount == 1, Guard));
    }

    [Fact]
    public void RefreshStopsWhenConsentTurnsOff()
    {
        using var rig = new Rig();
        rig.GoLive();
        var connection = rig.Last;

        rig.Consent = false;
        rig.Service.Refresh();
        Assert.True(SpinWait.SpinUntil(() => connection.Cancelled, Guard));

        rig.Advance(Sec(1.5));
        Assert.Equal(TelemetryState.Off, rig.Service.State);
        rig.Advance(Sec(60));
        Assert.Equal(1, rig.ConnectionCount);
    }

    [Fact]
    public void ConsentOffIsPublishedAtOnce()
    {
        using var rig = new Rig();
        rig.GoLive();
        using var raised = new ManualResetEventSlim();
        rig.Service.StateChanged += raised.Set;

        rig.Consent = false;
        rig.Service.Refresh();

        // The clock stands still, so a state that is held cannot be published.
        Assert.True(raised.Wait(TimeSpan.FromSeconds(10)));
        Assert.Equal(TelemetryState.Off, rig.Service.State);
    }

    // The balance belongs to the game of the old folder. The wallet of the new channel must not get it.
    [Fact]
    public void ChangedBuildRootEndsTheConnection()
    {
        using var rig = new Rig();
        rig.GoLive();
        var old = rig.Last;

        rig.BuildRoot = @"C:\other-game";
        old.Emit(new TelemetryFrame(100, InPlay: true, HasActor: true, 499_735));   // before the service sees the change
        rig.Settle();
        Assert.True(old.Cancelled);
        Assert.False(rig.Service.ServerRunningLineSeen);

        rig.Advance(Sec(5));
        Assert.Equal(1, rig.ConnectionCount);
        Assert.Equal(TelemetryState.Connecting, rig.Service.State);   // not Reconnecting: a new start
        Assert.Equal(WalletFeed.None, rig.Service.WalletFeed);
        Assert.Equal(500_000, Assert.Single(rig.Balances).Balance);

        rig.Service.IngestLogLine(ServerLineOtherPort);
        rig.Advance(Sec(0.5));
        Assert.Equal(2, rig.ConnectionCount);
        Assert.Equal(3100, rig.Last.Port);
    }

    // The log of the new folder can be read before the next check sees that the folder changed.
    [Fact]
    public void ServerLineOfTheNewBuildRootIsKept()
    {
        using var rig = new Rig();
        rig.GoLive();
        var old = rig.Last;

        rig.BuildRoot = @"C:\other-game";
        rig.Service.IngestLogLine(ServerLineOtherPort);
        rig.Advance(Sec(1));

        Assert.True(old.Cancelled);
        Assert.Equal(2, rig.ConnectionCount);
        Assert.Equal(3100, rig.Last.Port);
    }

    [Fact]
    public void BuildRootInOtherLetterCaseKeepsTheConnection()
    {
        using var rig = new Rig();
        rig.GoLive();
        rig.BuildRoot = @"c:\TEST-GAME";
        rig.Emit(499_735);
        rig.Advance(Sec(2));

        Assert.Equal(1, rig.ConnectionCount);
        Assert.False(rig.Last.Cancelled);
        Assert.Equal(2, rig.Balances.Count);
    }

    [Fact]
    public void PortComesFromTheLogLine()
    {
        using var rig = new Rig { OnConnect = c => c.Fail(new IOException()) };
        rig.Start();
        Assert.Equal(2942, rig.Last.Port);

        rig.Service.IngestLogLine(ServerLineOtherPort);
        Assert.True(rig.Service.ServerRunningLineSeen);
        rig.Advance(Sec(1));
        Assert.Equal(3100, rig.Last.Port);
    }

    [Fact]
    public void NothingIsLoggedButTransitions()
    {
        // Other tests write to the same log at the same time, so the amount is one that only this test uses.
        const long balance = 738_264_915;
        var start = TestFiles.ReadSharedLines(Logger.LogPath).Length;
        using (var rig = new Rig())
        {
            rig.GoLive(balance);
            rig.Last.Fail(new IOException(Passphrase));
            rig.Settle();
            rig.Advance(Sec(1.5));
            rig.Last.Fail(new TelemetryRefusedException());
            rig.Settle();
            rig.Advance(Sec(1.5));
        }

        var lines = TestFiles.ReadSharedLines(Logger.LogPath);
        if (lines.Length < start) start = 0;   // the logger started a new file during the test
        var log = string.Join("\n", lines.Skip(start));
        Assert.Contains("[TEL] state Live", log);
        Assert.Contains("[TEL] retry in 1s", log);
        Assert.Contains("[TEL] refused, reading the profile again", log);
        Assert.DoesNotContain("738264915", log);
        Assert.DoesNotContain("738,264,915", log);
        Assert.DoesNotContain(Passphrase, log);
    }

    [Fact]
    public void GameCloseResetsTheSession()
    {
        using var rig = new Rig();
        rig.GoLive();
        rig.Service.IngestLogLine(ServerLineOtherPort);
        var connection = rig.Last;

        rig.GameRunning = false;
        rig.Advance(Sec(5));
        Assert.True(connection.Cancelled);
        Assert.Equal(TelemetryState.WaitingForGame, rig.Service.State);
        Assert.False(rig.Service.ServerRunningLineSeen);
        Assert.Equal(WalletFeed.None, rig.Service.WalletFeed);

        rig.GameRunning = true;
        rig.Service.IngestLogLine(ServerLine);
        rig.Advance(Sec(2));
        Assert.Equal(TelemetryState.Connecting, rig.Service.State);   // not Reconnecting: a new session
        Assert.Equal(2942, rig.Last.Port);
    }

    // The process check reports "not running" for a moment when the log tail is pointed at a file again.
    [Fact]
    public void ShortProcessMissKeepsTheConnection()
    {
        using var rig = new Rig();
        rig.GoLive();
        rig.GameRunning = false;
        rig.Advance(Sec(2));
        rig.GameRunning = true;
        rig.Advance(Sec(5));

        Assert.Equal(1, rig.ConnectionCount);
        Assert.False(rig.Last.Cancelled);
        Assert.DoesNotContain(TelemetryState.WaitingForGame, rig.States);
    }

    [Fact]
    public void SilentConnectionIsTriedAgain()
    {
        using var rig = new Rig();
        rig.Start();
        var silent = rig.Last;
        rig.Advance(Sec(29));
        Assert.Equal(1, rig.ConnectionCount);

        rig.Advance(Sec(3));
        Assert.True(silent.Cancelled);
        Assert.Equal(2, rig.ConnectionCount);
    }

    // Silent is not frozen: a frozen stream still sends the same frame again.
    [Fact]
    public void SilentConnectionAfterAMenuFrameIsClosed()
    {
        using var rig = new Rig();
        rig.Start();
        rig.Emit(500_000, inPlay: false);
        var silent = rig.Last;
        rig.Advance(Sec(29));
        Assert.False(silent.Cancelled);
        Assert.Equal(TelemetryState.Live, rig.Service.State);

        rig.Advance(Sec(3));
        Assert.True(silent.Cancelled);
        Assert.Equal(TelemetryState.Reconnecting, rig.Service.State);
        Assert.Equal(2, rig.ConnectionCount);
    }

    [Fact]
    public void SilentConnectionAfterAnInPlayFrameIsClosed()
    {
        using var rig = new Rig();
        rig.Start();
        rig.Emit(500_000);
        var silent = rig.Last;
        rig.Advance(Sec(32));

        Assert.True(silent.Cancelled);
        Assert.Equal(TelemetryState.Reconnecting, rig.Service.State);
        Assert.Equal(2, rig.ConnectionCount);
    }

    [Fact]
    public void FrozenStreamKeepsTheConnection()
    {
        using var rig = new Rig();
        rig.Start();
        rig.Emit(500_000);
        for (var i = 0; i < 8; i++)
        {
            rig.Advance(Sec(5));
            rig.Emit(500_000, sameSequence: true);
        }

        Assert.Equal(TelemetryState.Frozen, rig.Service.State);
        Assert.Equal(1, rig.ConnectionCount);
        Assert.False(rig.Last.Cancelled);
    }

    [Fact]
    public void NoBalanceAfterConsentIsWithdrawn()
    {
        using var rig = new Rig();
        rig.GoLive();
        rig.Consent = false;
        rig.Last.Emit(new TelemetryFrame(100, InPlay: true, HasActor: true, 499_735));   // before the service sees the change
        rig.Service.Refresh();
        rig.Settle();
        rig.Emit(499_000);

        Assert.Equal(500_000, Assert.Single(rig.Balances).Balance);
        Assert.True(rig.Last.Cancelled);
    }

    // The UI thread can be busy, so a balance can wait in its queue while the player switches telemetry off.
    [Fact]
    public void QueuedBalanceIsDroppedAfterConsentIsWithdrawn()
    {
        using var rig = new Rig();
        rig.GoLive();
        var queue = new List<Action>();
        rig.Post = queue.Add;
        rig.Emit(499_735);
        var queued = Assert.Single(queue);

        rig.Consent = false;
        queued();

        Assert.Equal(500_000, Assert.Single(rig.Balances).Balance);
    }

    [Fact]
    public void ClockStepBackDoesNotStopRetries()
    {
        using var rig = new Rig { OnConnect = c => c.Fail(new IOException()) };
        rig.Start();
        rig.Now -= TimeSpan.FromHours(1);
        rig.Settle();
        rig.Advance(Sec(1.5));

        Assert.Equal(2, rig.ConnectionCount);
    }

    [Fact]
    public void NoServiceNeedsTheGraceAndNoServerLine()
    {
        using var rig = new Rig { GameLogHasServerLine = false, OnConnect = c => c.Fail(new IOException()) };
        rig.Start();
        rig.Advance(TelemetryDoctor.ConnectGrace);
        Assert.Equal(TelemetryState.Connecting, rig.Service.State);
        rig.Advance(Sec(2));
        Assert.Equal(TelemetryState.NoService, rig.Service.State);

        rig.Service.IngestLogLine(ServerLine);
        rig.Advance(Sec(2));
        Assert.Equal(TelemetryState.Connecting, rig.Service.State);
    }

    // Another program can listen on the port, so the passphrase goes out only after the game says
    // that its service runs there.
    [Fact]
    public void NoDialWithoutTheServerLine()
    {
        using var rig = new Rig { GameLogHasServerLine = false };
        rig.Start();
        rig.Advance(PastGrace);

        Assert.True(rig.ProfileReads > 0);   // the state still needs the profile
        Assert.Equal(0, rig.ConnectionCount);
        Assert.Equal(TelemetryState.NoService, rig.Service.State);
    }

    [Fact]
    public void DialsWhenTheServerLineArrives()
    {
        using var rig = new Rig { GameLogHasServerLine = false };
        rig.Start();
        rig.Advance(Sec(60));
        Assert.Equal(0, rig.ConnectionCount);

        rig.Service.IngestLogLine(ServerLineOtherPort);
        rig.Advance(Sec(0.5));
        Assert.Equal(1, rig.ConnectionCount);
        Assert.Equal(3100, rig.Last.Port);
        Assert.Equal(Passphrase, rig.Last.Passphrase);
    }

    [Fact]
    public void ServerLineFromAnEarlierGameDoesNotUnlock()
    {
        using var rig = new Rig();
        rig.GoLive();
        rig.GameRunning = false;
        rig.Advance(Sec(5));
        rig.GameRunning = true;
        rig.Advance(PastGrace);

        Assert.Equal(1, rig.ConnectionCount);
        Assert.Equal(TelemetryState.NoService, rig.Service.State);
    }

    // With the game closed, the replay at app start reads the log of the last game.
    [Fact]
    public void ReplayedLineOfAClosedGameDoesNotUnlock()
    {
        using var rig = new Rig { GameLogHasServerLine = false, GameRunning = false };
        rig.Start();
        rig.Service.IngestLogLine(ServerLine, isReplay: true);
        rig.GameRunning = true;
        rig.Advance(Sec(60));

        Assert.False(rig.Service.ServerRunningLineSeen);
        Assert.Equal(0, rig.ConnectionCount);
    }

    [Fact]
    public void ReplayedLineOfTheRunningGameUnlocks()
    {
        using var rig = new Rig { GameLogHasServerLine = false };
        rig.Service.IngestLogLine(ServerLine, isReplay: true);
        rig.Start();

        Assert.Equal(1, rig.ConnectionCount);
    }

    // A re-pointed tail replays the log while the process check still reports "not running".
    [Fact]
    public void ReplayedLineDuringAShortProcessMissCounts()
    {
        using var rig = new Rig { GameLogHasServerLine = false };
        rig.Start();
        rig.GameRunning = false;
        rig.Advance(Sec(1));
        rig.Service.IngestLogLine(ServerLine, isReplay: true);
        rig.GameRunning = true;
        rig.Advance(Sec(1));

        Assert.Equal(1, rig.ConnectionCount);
    }

    // The game can write the line before the process check, which runs every 2 s, has seen the game.
    [Fact]
    public void LiveLineBeforeTheProcessCheckCounts()
    {
        using var rig = new Rig { GameLogHasServerLine = false, GameRunning = false };
        rig.Start();
        rig.Service.IngestLogLine(ServerLine);
        rig.Advance(Sec(1));
        Assert.Equal(0, rig.ConnectionCount);

        rig.GameRunning = true;
        rig.Advance(Sec(1));
        Assert.Equal(1, rig.ConnectionCount);
    }

    [Fact]
    public void NoDialWhenAnotherProcessOwnsThePort()
    {
        using var rig = new Rig { PortOwnedByGame = _ => false };
        rig.Start();
        rig.Advance(PastGrace);

        Assert.Equal(0, rig.ConnectionCount);
        Assert.False(rig.Service.ServerRunningLineSeen);
        Assert.Equal(TelemetryState.NoService, rig.Service.State);
        Assert.Equal(7, rig.OwnerChecks.Count);   // at 0, 1, 3, 7, 15, 31 and 61 s
    }

    [Fact]
    public void DialsWhenTheGameOwnsThePortAgain()
    {
        using var rig = new Rig { PortOwnedByGame = _ => false };
        rig.Start();
        rig.Advance(Sec(60));

        rig.PortOwnedByGame = _ => true;
        rig.Advance(Sec(2));
        Assert.Equal(1, rig.ConnectionCount);
        Assert.Equal(2942, rig.Last.Port);
        Assert.True(rig.Service.ServerRunningLineSeen);

        rig.Last.Fail(new IOException());   // the wait starts at 1 s again
        rig.Settle();
        rig.Advance(Sec(1));
        Assert.Equal(2, rig.ConnectionCount);
    }

    [Fact]
    public void OwnerIsCheckedBeforeEveryDial()
    {
        using var rig = new Rig { GameLogHasServerLine = false };
        rig.Service.IngestLogLine(ServerLineOtherPort);
        rig.Start();
        rig.Emit(500_000);
        rig.Last.End();
        rig.Settle();
        rig.PortOwnedByGame = _ => false;   // the service of the game died, and another program took the port
        rig.Advance(Sec(2));
        Assert.Equal(1, rig.ConnectionCount);

        rig.PortOwnedByGame = _ => true;
        rig.Advance(Sec(2));
        Assert.Equal(2, rig.ConnectionCount);
        Assert.Equal(new[] { 3100, 3100, 3100 }, rig.OwnerChecks);
    }

    [Fact]
    public void OwnerCheckThatThrowsIsTreatedAsNotOwned()
    {
        using var rig = new Rig { PortOwnedByGame = _ => throw new InvalidOperationException() };
        rig.Start();
        rig.Advance(PastGrace);
        Assert.Equal(0, rig.ConnectionCount);
        Assert.Equal(TelemetryState.NoService, rig.Service.State);

        rig.PortOwnedByGame = _ => true;
        rig.Advance(Sec(30));   // the longest wait between two checks
        Assert.Equal(1, rig.ConnectionCount);
    }

    [Fact]
    public void NotGameAtConnectTimeIsNotARefusal()
    {
        var start = TestFiles.ReadSharedLines(Logger.LogPath).Length;
        using var rig = new Rig { OnConnect = c => c.Fail(new TelemetryNotGameException()) };
        rig.Start();
        rig.Settle();
        Assert.False(rig.Service.ServerRunningLineSeen);

        rig.Advance(Sec(1 + 2 + 4 + 8));
        var opened = rig.Connections.Select(c => c.OpenedUtc).ToList();
        var waits = opened.Skip(1).Zip(opened, (next, previous) => (next - previous).TotalSeconds);
        Assert.Equal(new double[] { 1, 2, 4, 8 }, waits);

        rig.Advance(PastGrace);
        Assert.Equal(TelemetryState.NoService, rig.Service.State);
        Assert.DoesNotContain(TelemetryState.Refused, rig.States);

        // The refusal path writes this line where it asks for another read of the profile. The number of
        // reads cannot show it: the service asks an injected reader at every check.
        var log = TestFiles.ReadSharedLines(Logger.LogPath).Skip(start);
        Assert.DoesNotContain(log, l => l.Contains("[TEL] refused"));
    }

    [Fact]
    public void PortNotOwnedIsLoggedOncePerGameSession()
    {
        static int Count() => TestFiles.ReadSharedLines(Logger.LogPath).Count(l => l.Contains("[TEL] the game does not own the port"));
        using var rig = new Rig { PortOwnedByGame = _ => false };
        var before = Count();
        rig.Start();
        rig.Advance(Sec(5));
        rig.OnConnect = c => c.Fail(new IOException());
        rig.PortOwnedByGame = _ => true;
        rig.Advance(Sec(5));
        Assert.True(rig.ConnectionCount > 0);
        rig.PortOwnedByGame = _ => false;
        rig.Service.ForgetServerLine();
        rig.Service.IngestLogLine(ServerLine);
        rig.Advance(Sec(10));
        Assert.Equal(1, Count() - before);

        rig.GameRunning = false;
        rig.Advance(Sec(5));
        rig.GameRunning = true;
        rig.Service.IngestLogLine(ServerLine);
        rig.Advance(Sec(1));
        Assert.Equal(2, Count() - before);
    }

    [Fact]
    public void NewServerLineIsNotDelayedByAnOldWait()
    {
        using var rig = new Rig { PortOwnedByGame = _ => false };
        rig.Start();
        rig.Advance(Sec(62));   // the last check was at 61 s, so the next one is at 91 s

        rig.PortOwnedByGame = _ => true;
        rig.Service.ForgetServerLine();
        rig.Service.IngestLogLine(ServerLineOtherPort);
        rig.Advance(Sec(0.5));

        Assert.Equal(1, rig.ConnectionCount);
        Assert.Equal(3100, rig.Last.Port);
    }

    [Fact]
    public void DisposeCancelsTheConnection()
    {
        var rig = new Rig();
        rig.GoLive();
        rig.Dispose();
        rig.Dispose();

        // Dispose does not wait, so the cancellation arrives from another thread.
        Assert.True(SpinWait.SpinUntil(() => rig.Last.Cancelled, Guard));
    }

    // With the real reader the change is found from the write time of the file.
    [Fact]
    public void ProfileFileChangeIsNoticed()
    {
        var root = Path.Combine(Path.GetTempPath(), "nexus-telemetry-test-" + Path.GetRandomFileName());
        var file = GameProfileReader.ProfilePath(root);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        void Save(string passphrase, int minute)
        {
            File.WriteAllText(file, "<Attributes><Attr name=\"GameTelemetryEnabled\" value=\"1\"/>" +
                $"<Attr name=\"GameTelemetryPassphrase\" value=\"{passphrase}\"/></Attributes>");
            File.SetLastWriteTimeUtc(file, new DateTime(2026, 12, 24, 9, minute, 0, DateTimeKind.Utc));
        }

        try
        {
            using var rig = new Rig(root) { OnConnect = c => c.Fail(new TelemetryRefusedException()) };
            rig.Start();
            rig.Advance(Sec(2));
            Assert.Equal(TelemetryState.GameTelemetryOff, rig.Service.State);

            Save("one", 1);
            rig.Advance(Sec(5));
            Assert.Equal("one", Assert.Single(rig.Connections).Passphrase);

            Save("two", 2);
            rig.Advance(Sec(5));
            Assert.Equal(2, rig.ConnectionCount);
            Assert.Equal("two", rig.Last.Passphrase);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }
}
