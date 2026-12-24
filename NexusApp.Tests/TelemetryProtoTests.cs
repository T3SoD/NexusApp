using Xunit;

namespace NexusApp.Tests;

public class TelemetryProtoTests
{
    [Fact]
    public void GeneratedTypesExistAndBalanceDefaultsToZero()
    {
        var f = new Sc.Game.Telemetry.V1.TelemetryStreamResponse { Actor = new() { State = new() } };
        Assert.Equal(0, f.Actor.State.UecBalance);
        Assert.False(f.Actor.State.HasOperatorMode);
    }
}
