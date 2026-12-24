using System.IO;

namespace NexusApp.Services;

/// <summary>
/// Minimal append-only file logger at %AppData%\NexusApp\logs\nexus.log. Local only -
/// nothing is ever sent anywhere. Logging must never throw, so every path is guarded.
///
/// Every Info/Error call site should lead its message with a bracketed domain tag (e.g.
/// "[UI] click: ..."), so the App Log Monitor's filter box and a diagnostic snapshot both read
/// as a breadcrumb trail. Sanctioned tags: [UI] (general interaction, incl. InteractionLog's own
/// Click/Toggle/Nav writes), [WIN] (app lifecycle: startup/shutdown/crash-class/DPI/relaunch),
/// [SCAN] (the RS decoder's background poll loop), [FG] (foreground-relevance pause/resume), and
/// [NET] (Blueprint Network). Ad-hoc tags already in production use, one per feature domain:
/// [CARGO] (Cargo Planner, Grid Studio, cargo review sign-off - the sanctioned tag for every
/// cargo/grid-studio surface, replacing any stray [UI] on that domain), [HAUL] (cargo hauling
/// tracker), [CONTRACT] (contract OCR scanner), [SHARD] (server/shard tracker), [UPDATE]
/// (auto-update service), [GameLog] (Game.log session tracking/blueprint import), [DATA] (seed
/// load of reference data, incl. the craft quality tables), [LOC] (global.ini localization
/// mapping), [WHERE] (LocationTracker's last-known-location signal - NOT [LOC], which is
/// already Game.log localization mapping and would collide in meaning), [TEL] (the game telemetry
/// connection), [WALLET] (the aUEC wallet and its screen reader), [LEDGER] (the session profit
/// ledger), and [MAP] (map geometry and player position). A new feature should reuse an existing
/// tag for its domain rather than inventing another one-off.
/// </summary>
public static class Logger
{
    private static readonly object _lock = new();

    // Default is %AppData%\NexusApp\logs\nexus.log. The NEXUS_LOG_PATH env var overrides it so the test
    // suite (which deliberately exercises error/rollback paths) can point the log at a temp file and never
    // write to, rotate, or delete the user's real diagnostic log.
    private static readonly string _path =
        Environment.GetEnvironmentVariable("NEXUS_LOG_PATH") is { Length: > 0 } custom
            ? custom
            : Path.Combine(AppPaths.LogsDir, "nexus.log");

    /// <summary>Absolute path of the app log file (for the in-app log monitor / diagnostic snapshot).</summary>
    public static string LogPath => _path;

    /// <summary>The one kept previous generation (rotated out), so crash evidence survives rotation.</summary>
    public static string PreviousLogPath => _path + ".1";

    // Footprint control: start the log fresh once it is older than 72h, with a runaway safety cap.
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(72);
    private const long MaxBytes = 5_000_000;

    public static void Info(string message) => Write("INFO", message, null);

    public static void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    private static void Write(string level, string message, Exception? ex)
    {
        // WriteTo does the real work; Write owns the "logging must never throw" guarantee.
        try { WriteTo(_path, level, message, ex, DateTime.UtcNow); }
        catch { /* logging must never throw */ }
    }

    // Testable core. <paramref name="nowUtc"/> drives BOTH the rotation age check and the
    // post-rotation creation-time stamp, so tests can force the 72h path deterministically.
    // Production callers pass DateTime.UtcNow (see Write).
    internal static void WriteTo(string path, string level, string message, Exception? ex, DateTime nowUtc)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {message}";
        if (ex != null) line += Environment.NewLine + ex;

        lock (_lock)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // Rotation: start fresh when the log is older than 72h (footprint control), or at the
            // ~5 MB runaway cap.
            bool rotated = false;
            if (File.Exists(path))
            {
                var fi = new FileInfo(path);
                if (nowUtc - fi.CreationTimeUtc > MaxAge || fi.Length > MaxBytes)
                {
                    // Keep ONE previous generation instead of deleting: crash evidence would
                    // otherwise vanish the moment the 72h window lapped it (a user launching a
                    // day after a crash would send an empty log). If a reader momentarily holds
                    // either file (snapshot build, AV), SKIP this rotation and retry on a later
                    // write: current evidence must never be sacrificed to footprint control,
                    // and no in-app reader holds a log handle for more than milliseconds.
                    try
                    {
                        File.Move(path, path + ".1", overwrite: true);
                        rotated = true;
                    }
                    catch { /* blocked by a transient reader: retry next write */ }
                }
            }
            File.AppendAllText(path, line + Environment.NewLine);
            // NTFS file-system tunneling re-applies a deleted file's ORIGINAL creation time when a
            // same-named file is recreated in the same folder within ~15s. Without overriding it, the
            // 72h age check stays permanently true after the first rotation - deleting and rewriting a
            // single line on every call, which pins the log to one ever-overwritten line. Stamp the
            // real creation time so rotation genuinely restarts the window (across app restarts too).
            if (rotated)
            {
                try { File.SetCreationTimeUtc(path, nowUtc); } catch { /* best-effort */ }
            }
        }
    }
}
