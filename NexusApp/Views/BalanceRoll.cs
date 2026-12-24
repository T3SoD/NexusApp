using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using NexusApp.Services;

namespace NexusApp.Views;

/// <summary>
/// Rolls a wallet balance on screen from the value shown to the new value (Motion.CountUpMs,
/// Motion.Settle). Display only: the stored estimate is never touched. CountUp.cs is not used
/// for this because it restarts at zero, and a balance must never pass through zero.
///
/// One instance per balance readout, held by the surface and not by the element: several
/// surfaces rebuild their elements on every refresh, so each Show hands over the current
/// element and a running roll carries on into it.
/// </summary>
internal sealed class BalanceRoll
{
    private static readonly Stopwatch Clock = Stopwatch.StartNew();

    private BalanceRollState _state = new();
    private FrameworkElement? _owner;
    private Action<long?>? _write;
    private bool _ticking;

    /// <summary>The number to show at an eased progress of a roll. Never outside the two ends,
    /// whatever the easing returns.</summary>
    internal static long Value(long from, long to, double progress)
    {
        if (progress <= 0) return from;
        if (progress >= 1) return to;
        return (long)Math.Round(from + (to - (double)from) * progress);
    }

    /// <summary>True to roll from <paramref name="previous"/> to <paramref name="next"/>, false
    /// to show <paramref name="next"/> at once.</summary>
    internal static bool ShouldRoll(long? previous, long? next, bool sameChannel, bool reduced, bool first) =>
        !first && !reduced && sameChannel && previous is not null && next is not null && previous != next;

    /// <summary>Shows a balance in <paramref name="owner"/>. <paramref name="write"/> formats and
    /// sets the number; it runs now and then once per frame while a roll is in progress.</summary>
    public void Show(long? value, FrameworkElement owner, Action<long?> write)
    {
        if (!ReferenceEquals(owner, _owner))
        {
            if (_owner != null) _owner.Unloaded -= OnOwnerUnloaded;
            _owner = owner;
            _owner.Unloaded += OnOwnerUnloaded;
        }
        _write = write;
        _state.Show(value, App.GameLogFeed.ActiveChannel, Motion.Reduced, Clock.Elapsed.TotalMilliseconds);
        write(_state.Shown);
        SetTicking(_state.Running);
    }

    /// <summary>Ends a running roll on its target and releases the frame clock.</summary>
    public void Stop()
    {
        _state.Finish();
        SetTicking(false);
        _write?.Invoke(_state.Shown);
    }

    /// <summary>Forgets the shown value, so the next Show is immediate. For a readout that was off
    /// screen or absent: there is nothing on screen to roll from.</summary>
    public void Reset()
    {
        SetTicking(false);
        _write = null;
        _state = new BalanceRollState();
    }

    private void OnOwnerUnloaded(object sender, RoutedEventArgs e) => Stop();

    private void SetTicking(bool on)
    {
        if (on == _ticking) return;
        _ticking = on;
        if (on) CompositionTarget.Rendering += OnFrame;
        else CompositionTarget.Rendering -= OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        _state.Advance(Clock.Elapsed.TotalMilliseconds);
        _write?.Invoke(_state.Shown);
        SetTicking(_state.Running);
    }
}

/// <summary>The roll's state, with the time passed in so it runs without a dispatcher.</summary>
internal sealed class BalanceRollState
{
    private bool _first = true;
    private GameChannel _channel;
    private long _from;
    private long? _target;
    private double _startedMs;

    public long? Shown { get; private set; }
    public bool Running { get; private set; }

    public void Show(long? value, GameChannel channel, bool reduced, double nowMs)
    {
        bool sameChannel = channel == _channel;
        // A refresh that brings nothing new leaves a running roll alone.
        if (!_first && sameChannel && !reduced && value == _target) return;

        // A new target starts from the number on screen now, so an interrupted roll never jumps.
        bool roll = BalanceRoll.ShouldRoll(Shown, value, sameChannel, reduced, _first);
        _first = false;
        _channel = channel;
        _target = value;
        Running = roll;
        if (roll)
        {
            _from = Shown!.Value;
            _startedMs = nowMs;
        }
        else Shown = value;
    }

    public void Advance(double nowMs)
    {
        if (!Running) return;
        double t = (nowMs - _startedMs) / Motion.CountUpMs;
        if (t >= 1) Finish();
        else Shown = BalanceRoll.Value(_from, _target!.Value, Motion.Settle.Ease(Math.Max(0, t)));
    }

    public void Finish()
    {
        Running = false;
        Shown = _target;
    }
}
