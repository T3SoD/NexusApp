using System.IO;
using System.Xml;
using System.Xml.Linq;

namespace NexusApp.Services.Telemetry;

/// <summary>The telemetry options that the game saved for the player.</summary>
public sealed record TelemetryProfile(bool Enabled, string? Passphrase)
{
    // The generated text would contain the passphrase, which must never reach a log.
    public override string ToString() =>
        $"TelemetryProfile {{ Enabled = {Enabled}, HasPassphrase = {!string.IsNullOrEmpty(Passphrase)} }}";
}

/// <summary>Reads the telemetry options from the game profile. Read only.</summary>
public static class GameProfileReader
{
    private static readonly TelemetryProfile Off = new(false, null);

    public static string ProfilePath(string buildRoot) =>
        Path.Combine(buildRoot, "user", "client", "0", "Profiles", "default", "attributes.xml");

    // The game leaves an attribute out while it has its default value, so a missing one means off.
    public static TelemetryProfile Parse(string xml)
    {
        var attributes = XDocument.Parse(xml).Descendants("Attr").ToList();
        string? Value(string name) => attributes
            .FirstOrDefault(a => (string?)a.Attribute("name") == name)?.Attribute("value")?.Value.Trim();

        var passphrase = Value("GameTelemetryPassphrase");
        return new(Value("GameTelemetryEnabled") == "1", string.IsNullOrEmpty(passphrase) ? null : passphrase);
    }

    /// <summary>A missing or unreadable file means off. The file is opened so that the game can
    /// write or replace it at the same time.</summary>
    public static TelemetryProfile Read(string buildRoot)
    {
        try
        {
            var path = ProfilePath(buildRoot);
            if (!File.Exists(path)) return Off;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return Parse(reader.ReadToEnd());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException)
        {
            return Off;
        }
    }
}
