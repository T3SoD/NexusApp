using System.Globalization;
using System.Text.RegularExpressions;

namespace NexusApp.Services.Telemetry;

/// <summary>Game.log lines about the telemetry service of the game.</summary>
public static partial class TelemetryLogLines
{
    // Only the loopback address matches: Nexus never connects to another host.
    [GeneratedRegex(@"<GameTelemetry> Local services server is running on 127\.0\.0\.1:([0-9]{1,5})(?![0-9])")]
    private static partial Regex ServerRunning();

    public static bool TryParseServerRunning(string raw, out int port)
    {
        port = 0;
        var match = ServerRunning().Match(raw);
        return match.Success
            && int.TryParse(match.Groups[1].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out port)
            && port is >= 1024 and <= 65535;
    }
}
