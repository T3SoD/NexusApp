using NexusApp.Services.Telemetry;
using Xunit;

namespace NexusApp.Tests;

public class TelemetryLogLinesTests
{
    private const string Prefix = "<2026-12-24T10:00:00.000Z> [Notice] <GameTelemetry> ";

    [Fact]
    public void ServerRunningLineGivesThePort()
    {
        Assert.True(TelemetryLogLines.TryParseServerRunning(
            Prefix + "Local services server is running on 127.0.0.1:2942", out var port));
        Assert.Equal(2942, port);
    }

    [Fact]
    public void OtherHostIsRejected() =>
        Assert.False(TelemetryLogLines.TryParseServerRunning(
            Prefix + "Local services server is running on 0.0.0.0:2942", out _));

    [Fact]
    public void UnrelatedLineIsRejected() =>
        Assert.False(TelemetryLogLines.TryParseServerRunning(
            Prefix + "Client connected (id=1 total=1)", out _));
}
