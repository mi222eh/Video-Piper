#if WINDOWS
using Velopack;
using Velopack.Locators;
using Velopack.Logging;
#endif

namespace VideoPiper.Services;

/// <summary>Outcome of an app update check.</summary>
public enum AppUpdateCheckResult
{
    /// <summary>The update check is not available (the app is not Velopack-installed).</summary>
    NotAvailable,

    /// <summary>The app is up to date.</summary>
    UpToDate,

    /// <summary>A newer version is available.</summary>
    UpdateAvailable,

    /// <summary>The check failed (network or another error).</summary>
    Error,
}

/// <summary>
/// Contract for checking the app's own updates against the Velopack feed.
/// View models depend on this interface so it can be faked in tests.
/// </summary>
public interface IAppUpdateService
{
    /// <summary>
    /// Checks the Velopack update feed for a newer app version (read-only — nothing is
    /// ever installed automatically). Returns a result describing the outcome; when
    /// <see cref="AppUpdateCheckResult.UpdateAvailable"/> is returned,
    /// <see cref="LatestVersion"/> is set.
    /// </summary>
    Task<AppUpdateCheckResult> CheckAsync();

    /// <summary>
    /// Starts the Velopack update (download + apply) and restarts the app when done.
    /// Only ever called after the user explicitly chose to update. Never returns while
    /// the app exits.
    /// </summary>
    Task ApplyUpdateAsync();
}

/// <summary>
/// Velopack-based update check for the app itself. The app ships with a Velopack
/// update source (GitHub Releases) — this service only *checks* the feed and reports
/// the outcome; the update is applied only when the user clicks "Uppdatera nu"
/// (<see cref="ApplyUpdateAsync"/>), never automatically.
///
/// Non-Velopack installs (dotnet run, portable) have no update source: the locator
/// throws <see cref="NotInstalledException"/>, so checks no-op gracefully.
/// </summary>
public sealed class AppUpdateService : IAppUpdateService
{
    /// <summary>Velopack app id (must match the installer; see installer/velopack.py APP_ID).</summary>
    public const string AppId = "VideoPiper";

    /// <summary>
    /// Velopack update source: the GitHub Releases feed directory. The app is
    /// installed through Velopack, which checks this feed for its own updates.
    /// Velopack treats this URL as a base directory: it appends the feed file
    /// name (<c>releases.win.json</c>) to it, so the constant must NOT already
    /// end with the file name (doing so yields a doubled, 404-ing URL).
    /// When a release is uploaded (build_installer.py --upload), the feed file
    /// lands at <c>.../download/win/releases.win.json</c> — the URL Velopack
    /// builds from this base.
    /// </summary>
    public static string FeedUrl { get; set; } = "https://github.com/mi222eh/Video-Piper/releases/download/win/";

#if WINDOWS
    private static readonly IVelopackLocator Locator = Velopack.Locators.VelopackLocator.CreateDefaultForPlatform(new Velopack.Locators.DefaultProcessImpl(new Velopack.Logging.NullVelopackLogger()), new Velopack.Logging.NullVelopackLogger());

    private static UpdateManager CreateManager() => new UpdateManager(FeedUrl, new UpdateOptions(), Locator);
#endif

    /// <summary>
    /// Checks the feed for a newer version (read-only). Never throws: a missing
    /// (non-Velopack) install yields <see cref="AppUpdateCheckResult.NotAvailable"/>,
    /// a network/parse failure yields <see cref="AppUpdateCheckResult.Error"/>.
    /// </summary>
    public async Task<AppUpdateCheckResult> CheckAsync()
    {
#if WINDOWS
        try
        {
            // Not Velopack-installed (dotnet run / portable) -> no update source.
            if (Locator is not Velopack.Locators.VelopackLocator || !Velopack.Locators.VelopackLocator.IsCurrentSet)
            {
                return AppUpdateCheckResult.NotAvailable;
            }

            var manager = CreateManager();
            var info = await manager.CheckForUpdatesAsync();
            if (info is null)
            {
                return AppUpdateCheckResult.UpToDate;
            }

            LatestVersion = info.TargetFullRelease?.Version?.ToString();
            LastError = null;
            LastErrorDetail = null;
            return AppUpdateCheckResult.UpdateAvailable;
        }
        catch (Exception ex)
        {
            Log.For(typeof(AppUpdateService)).LogError(ex, "Uppdateringskontroll misslyckades");
            LastError = BuildUserMessage(ex);
            LastErrorDetail = ex;
            return AppUpdateCheckResult.Error;
        }
#else
        return await Task.FromResult(AppUpdateCheckResult.NotAvailable);
#endif
    }

    /// <summary>The version found by the last <see cref="CheckAsync"/> (null until an update is found).</summary>
    public string? LatestVersion { get; private set; }

    /// <summary>
    /// Set when the last <see cref="CheckAsync"/> failed: a Swedish message for
    /// the UI (known error classes are mapped, everything else falls back to the
    /// raw exception text), plus the raw exception for logging. Null after a
    /// successful check.
    /// </summary>
    public string? LastError { get; private set; }

    /// <summary>The raw exception behind <see cref="LastError"/> (null when no check failed).</summary>
    public Exception? LastErrorDetail { get; private set; }

    /// <summary>
    /// Download progress (0–100) of the last <see cref="ApplyUpdateAsync"/> call;
    /// null when no download has started. Updated on a background thread.
    /// </summary>
    public int? LastProgress { get; private set; }

    /// <summary>
    /// Applies the update found by the last check and restarts the app. Throws when no
    /// update was found — callers always check first (the UI only exposes the action
    /// after an update was found).
    /// </summary>
    public async Task ApplyUpdateAsync()
    {
#if WINDOWS
        if (Locator is not Velopack.Locators.VelopackLocator || !Velopack.Locators.VelopackLocator.IsCurrentSet)
        {
            throw new InvalidOperationException("Uppdatering kräver en Velopack-installation.");
        }

        var manager = CreateManager();
        var info = await manager.CheckForUpdatesAsync();
        if (info is null)
        {
            throw new InvalidOperationException("Ingen uppdatering hittades.");
        }

        await manager.DownloadUpdatesAsync(info, pct =>
        {
            LastProgress = Math.Clamp(pct, 0, 100);
        });
        manager.ApplyUpdatesAndRestart(info.TargetFullRelease, Array.Empty<string>());
#else
        await Task.CompletedTask;
        throw new InvalidOperationException("Uppdatering stöds inte på den här plattformen.");
#endif
    }

    /// <summary>
    /// Builds a Swedish, user-facing message for a failed check. Mapped (known)
    /// error classes get their Swedish message; anything else (feed/parse/HTTP
    /// failures — including a malformed feed) falls back to the trimmed
    /// exception text so a future feed problem is diagnosable instead of silent.
    /// </summary>
    private static string BuildUserMessage(Exception ex)
    {
        var mapped = UiErrors.FromException(ex, "okänt fel");
        if (mapped != "okänt fel")
        {
            return mapped;
        }

        var message = ex.Message.Trim();
        return string.IsNullOrEmpty(message)
            ? "Uppdateringskontroll misslyckades."
            : $"Uppdateringskontroll misslyckades: {message}";
    }
}