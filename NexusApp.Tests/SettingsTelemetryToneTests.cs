using System.Windows.Media;
using NexusApp.Services.Telemetry;
using NexusApp.Views;
using Xunit;

namespace NexusApp.Tests;

public class SettingsTelemetryToneTests
{
    [Theory]
    [InlineData(TelemetryTone.Grey, "#FF8693A0")]
    [InlineData(TelemetryTone.Amber, "#FFFFB23E")]
    [InlineData(TelemetryTone.Red, "#FFFF6B6B")]
    [InlineData(TelemetryTone.Green, "#FF66E6A6")]
    public void Each_tone_has_its_palette_colour(TelemetryTone tone, string expected)
    {
        Assert.Equal((Color)ColorConverter.ConvertFromString(expected), SettingsPage.TelemetryToneColor(tone));
    }
}
