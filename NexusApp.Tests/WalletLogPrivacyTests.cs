using System.IO;
using NexusApp.Services;
using Xunit;

namespace NexusApp.Tests;

// The app log ships whole inside the diagnostic snapshot, which players share, so the wallet lines
// must carry no amount and no screen text. The test log is shared with other tests and survives
// between runs, so each case reads only the lines written after it starts.
public class WalletLogPrivacyTests : IDisposable
{
    private readonly string _dir =
        Path.Combine(Path.GetTempPath(), "nexus-wallet-log-test-" + Path.GetRandomFileName());

    public WalletLogPrivacyTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private static int LogLineCount() =>
        File.Exists(Logger.LogPath) ? TestFiles.ReadSharedLines(Logger.LogPath).Count() : 0;

    private static string LogSince(int start) =>
        string.Join("\n", TestFiles.ReadSharedLines(Logger.LogPath).Skip(start)
                                   .Where(l => l.Contains("[WALLET]")));

    private ProfitTracker NewProfit() =>
        new(historyPath: Path.Combine(_dir, "profit_history.json"),
            channel: () => GameChannel.Live, flushScheduler: a => a());

    private WalletTracker NewWallet(ProfitTracker profit) =>
        new(profit, walletPath: Path.Combine(_dir, "wallet.json"),
            channel: () => GameChannel.Live, flushScheduler: a => a());

    private static DateTime U(int h, int m, int s) => new(2026, 7, 4, h, m, s, DateTimeKind.Utc);

    [Fact]
    public void ManualBalanceLineHasNoAmount()
    {
        using var profit = NewProfit();
        using var wallet = NewWallet(profit);
        var start = LogLineCount();

        wallet.SetManualBalance(7_654_321);

        var log = LogSince(start);
        Assert.Contains("[WALLET] manual balance set", log);
        Assert.DoesNotContain("7654321", log);
    }

    [Fact]
    public void ReconcileLinesHaveNoAmount()
    {
        using var profit = NewProfit();
        using var wallet = NewWallet(profit);
        var start = LogLineCount();

        wallet.OnBalanceCaptured(5_000_000, U(13, 0, 0), U(13, 0, 1));
        wallet.OnBalanceCaptured(4_876_543, U(13, 10, 0), U(13, 10, 1));

        var log = LogSince(start);
        Assert.Contains("reconcile recorded purchase", log);
        Assert.DoesNotContain("123457", log);
        Assert.DoesNotContain("4876543", log);
    }

    [Fact]
    public void CaptureGrabLineHasNoScreenText()
    {
        var now = U(13, 0, 0);
        using var capture = new WalletCapture(
            capture: () => Task.FromResult<string?>("TESTHANDLE 9,876,543 aUEC"),
            canCapture: () => true,
            utcNow: () => now,
            delay: ts => { now += ts; return Task.CompletedTask; });
        var start = LogLineCount();

        capture.OnLine(new GameLogEntry { Raw = WalletLogFixtures.TriggerLine, Category = LogCategory.Other });

        var log = LogSince(start);
        Assert.Contains("[WALLET] grab 1: read", log);
        Assert.DoesNotContain("9,876,543", log);
        Assert.DoesNotContain("9876543", log);
        Assert.DoesNotContain("TESTHANDLE", log);
    }
}
