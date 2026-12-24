using System.IO;
using NexusApp.Services.Telemetry;
using Sc.Game.Telemetry.V1;
using Xunit;

namespace NexusApp.Tests;

public class TelemetrySourceScanTests
{
    private static TelemetryStreamResponse Response(GameState state, bool menuOpen) => new()
    {
        Header = new() { Sequence = 7 },
        Game = new() { State = state, MenuOpen = menuOpen },
        Actor = new() { State = new() { UecBalance = 500_000, PlayerName = "TESTHANDLE" } },
    };

    [Fact]
    public void AddressIsLoopbackOnly()
    {
        Assert.Equal("http://127.0.0.1:2942", GrpcTelemetryFrameSource.Address(2942));
        Assert.Equal("http://127.0.0.1:3100", GrpcTelemetryFrameSource.Address(3100));
        // Another port in its place would not be the port that the owner check looked at.
        Assert.Throws<ArgumentOutOfRangeException>(() => GrpcTelemetryFrameSource.Address(80));
        Assert.Throws<ArgumentOutOfRangeException>(() => GrpcTelemetryFrameSource.Address(70000));
    }

    [Fact]
    public void HeaderIsBearerCaseSensitive()
    {
        var entry = Assert.Single(GrpcTelemetryFrameSource.Headers("p"));
        Assert.Equal("authorization", entry.Key);
        Assert.Equal("Bearer p", entry.Value);
    }

    [Fact]
    public void MapTreatsMenuAndLoadingAsNotInPlay()
    {
        Assert.Equal(new TelemetryFrame(7, true, true, 500_000),
            GrpcTelemetryFrameSource.Map(Response(GameState.InGame, menuOpen: false)));
        Assert.False(GrpcTelemetryFrameSource.Map(Response(GameState.InGame, menuOpen: true)).InPlay);
        Assert.False(GrpcTelemetryFrameSource.Map(Response(GameState.Loading, menuOpen: false)).InPlay);
        Assert.Equal(new TelemetryFrame(0, false, false, 0),
            GrpcTelemetryFrameSource.Map(new TelemetryStreamResponse()));
    }

    [Fact]
    public void MapNeverReadsThePlayerName() =>
        Assert.DoesNotContain("TESTHANDLE",
            GrpcTelemetryFrameSource.Map(Response(GameState.InGame, menuOpen: false)).ToString());

    // The service definition also has methods that act on the game. The generated client carries
    // them, so this reads the source: the telemetry code must not name either one.
    [Fact]
    public void NoActionMethodIsReferenced() => AssertNotInSource("TriggerGameAction", "ListTriggerableActions");

    // The app never opens a handle on the game process.
    [Fact]
    public void NoProcessHandleIsOpened() =>
        AssertNotInSource("OpenProcess", "MainModule", "QueryFullProcessImageName", "ReadProcessMemory", ".Handle");

    private static void AssertNotInSource(params string[] forbidden)
    {
        var dir = new DirectoryInfo(Path.GetDirectoryName(typeof(TelemetrySourceScanTests).Assembly.Location)!);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "NexusApp", "NexusApp.csproj")))
            dir = dir.Parent;
        Assert.NotNull(dir);

        var files = Directory.GetFiles(Path.Combine(dir.FullName, "NexusApp", "Services", "Telemetry"),
            "*.cs", SearchOption.AllDirectories);
        Assert.Contains(files, f => Path.GetFileName(f) == "GrpcTelemetryFrameSource.cs");
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            foreach (var name in forbidden) Assert.DoesNotContain(name, text);
        }
    }
}
