using System.IO;
using NexusApp.Services.Telemetry;
using Xunit;

namespace NexusApp.Tests;

public class GameProfileReaderTests
{
    private static string Xml(string attributes) =>
        $"<Attributes Version=\"30\"><Attr name=\"AudioVolume\" value=\"0.5\"/>{attributes}</Attributes>";

    [Fact]
    public void ParseReadsEnabledAndPassphrase()
    {
        var profile = GameProfileReader.Parse(Xml(
            "<Attr name=\"GameTelemetryEnabled\" value=\"1\"/>" +
            "<Attr name=\"GameTelemetryPassphrase\" value=\"alpha-bravo-charlie\"/>"));

        Assert.Equal(new TelemetryProfile(true, "alpha-bravo-charlie"), profile);
    }

    [Fact]
    public void ProfileToStringHidesThePassphrase()
    {
        var text = new TelemetryProfile(true, "alpha-bravo-charlie").ToString();

        Assert.DoesNotContain("alpha", text);
        Assert.Contains("Enabled = True", text);
        Assert.Contains("HasPassphrase = True", text);
    }

    // The game leaves an attribute out while it has its default value.
    [Fact]
    public void MissingAttributesMeanOff() =>
        Assert.Equal(new TelemetryProfile(false, null), GameProfileReader.Parse(Xml("")));

    [Fact]
    public void EnabledZeroMeansOff() =>
        Assert.False(GameProfileReader.Parse(Xml("<Attr name=\"GameTelemetryEnabled\" value=\"0\"/>")).Enabled);

    [Fact]
    public void MissingFileMeansOff()
    {
        var root = Path.Combine(Path.GetTempPath(), "nexus-no-game-" + Path.GetRandomFileName());

        Assert.Equal(new TelemetryProfile(false, null), GameProfileReader.Read(root));
    }
}
