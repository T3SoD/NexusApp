using System.Text.Json;
using NexusApp.Models;
using Xunit;

namespace NexusApp.Tests;

public class AppSettingsTelemetryTests
{
    [Fact]
    public void TelemetrySettingDefaultsToNeverAsked()
        => Assert.Null(new AppSettings().TelemetryEnabled);

    [Fact]
    public void TelemetrySettingRoundTrips()
    {
        var json = JsonSerializer.Serialize(new AppSettings { TelemetryEnabled = true });

        Assert.True(JsonSerializer.Deserialize<AppSettings>(json)!.TelemetryEnabled);
        Assert.Null(JsonSerializer.Deserialize<AppSettings>("{}")!.TelemetryEnabled);
    }
}
