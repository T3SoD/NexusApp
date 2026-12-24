using NexusApp.Services;
using NexusApp.Views;
using Xunit;

namespace NexusApp.Tests;

public class BalanceRollTests
{
    [Fact]
    public void StartsAtTheShownValueAndEndsAtTheTarget()
    {
        Assert.Equal(512_340, BalanceRoll.Value(512_340, 640_075, 0));
        Assert.Equal(640_075, BalanceRoll.Value(512_340, 640_075, 1));
    }

    [Theory]
    [InlineData(100_000, 250_000)]
    [InlineData(250_000, 100_000)]
    public void NeverLeavesTheRange(long from, long to)
    {
        foreach (var p in new[] { -0.01, 0, 0.1, 0.5, 0.9, 1, 1.02 })
            Assert.InRange(BalanceRoll.Value(from, to, p), Math.Min(from, to), Math.Max(from, to));
        Assert.Equal(from, BalanceRoll.Value(from, to, -0.01));
        Assert.Equal(to, BalanceRoll.Value(from, to, 1.02));
    }

    [Fact]
    public void AlwaysAWholeNumber()
    {
        // 10 to 11 has no whole number between the ends, so every frame must be one of them.
        for (int i = 0; i <= 100; i++)
            Assert.InRange(BalanceRoll.Value(10, 11, i / 100.0), 10L, 11L);
        Assert.Equal(typeof(long), BalanceRoll.Value(10, 11, 0.37).GetType());
    }

    [Fact]
    public void AFallDoesNotPassThroughZero()
    {
        for (int i = 0; i <= 100; i++)
            Assert.True(BalanceRoll.Value(800_000, 799_735, i / 100.0) >= 799_735);
    }

    [Fact]
    public void NewTargetStartsFromTheShownValue()
    {
        var state = new BalanceRollState();
        state.Show(100_000, GameChannel.Live, reduced: false, nowMs: 0);
        state.Show(200_000, GameChannel.Live, reduced: false, nowMs: 0);
        state.Advance(200);
        long midway = state.Shown!.Value;
        Assert.InRange(midway, 100_001, 199_999);

        state.Show(50_000, GameChannel.Live, reduced: false, nowMs: 200);
        Assert.Equal(midway, state.Shown);
        state.Advance(216);
        Assert.InRange(state.Shown!.Value, 50_000, midway);
        state.Advance(200 + Motion.CountUpMs);
        Assert.Equal(50_000, state.Shown);
        Assert.False(state.Running);
    }

    [Fact]
    public void AnUnchangedRefreshDoesNotDisturbARunningRoll()
    {
        var plain = new BalanceRollState();
        var refreshed = new BalanceRollState();
        foreach (var s in new[] { plain, refreshed })
        {
            s.Show(100_000, GameChannel.Live, reduced: false, nowMs: 0);
            s.Show(200_000, GameChannel.Live, reduced: false, nowMs: 0);
            s.Advance(200);
        }

        refreshed.Show(200_000, GameChannel.Live, reduced: false, nowMs: 200);
        plain.Advance(400);
        refreshed.Advance(400);

        Assert.True(refreshed.Running);
        Assert.Equal(plain.Shown, refreshed.Shown);
    }

    [Fact]
    public void ReducedMotionEndsARunningRollOnTheNextRefresh()
    {
        var state = new BalanceRollState();
        state.Show(100_000, GameChannel.Live, reduced: false, nowMs: 0);
        state.Show(200_000, GameChannel.Live, reduced: false, nowMs: 0);
        state.Show(200_000, GameChannel.Live, reduced: true, nowMs: 100);
        Assert.False(state.Running);
        Assert.Equal(200_000, state.Shown);
    }

    [Theory]
    [InlineData(null, 5_000L, true, false, true)]      // first value
    [InlineData(null, 5_000L, true, false, false)]     // no value to a value
    [InlineData(5_000L, null, true, false, false)]     // value to no value
    [InlineData(5_000L, 6_000L, true, false, true)]    // first, even with a previous value
    [InlineData(5_000L, 6_000L, true, true, false)]    // reduced motion
    [InlineData(5_000L, 5_000L, true, false, false)]   // unchanged
    public void NoRollFromOrToNoValue(long? previous, long? next, bool sameChannel, bool reduced, bool first) =>
        Assert.False(BalanceRoll.ShouldRoll(previous, next, sameChannel, reduced, first));

    [Fact]
    public void NoRollOnChannelChange()
    {
        Assert.False(BalanceRoll.ShouldRoll(5_000, 6_000, sameChannel: false, reduced: false, first: false));
        Assert.True(BalanceRoll.ShouldRoll(5_000, 6_000, sameChannel: true, reduced: false, first: false));

        var state = new BalanceRollState();
        state.Show(5_000, GameChannel.Live, reduced: false, nowMs: 0);
        state.Show(9_000, GameChannel.Ptu, reduced: false, nowMs: 0);
        Assert.False(state.Running);
        Assert.Equal(9_000, state.Shown);
    }
}
