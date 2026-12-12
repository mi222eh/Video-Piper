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
/// The concrete implementation (<c>AppUpdateService</c>) stays in the app layer
/// because it references Velopack.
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

    /// <summary>The version found by the last <see cref="CheckAsync"/> (null until an update is found).</summary>
    string? LatestVersion { get; }

    /// <summary>
    /// Set when the last <see cref="CheckAsync"/> failed: a Swedish message for the UI
    /// (known error classes are mapped, everything else falls back to the raw exception
    /// text). Null after a successful check.
    /// </summary>
    string? LastError { get; }

    /// <summary>
    /// Download progress (0–100) of the last <see cref="ApplyUpdateAsync"/> call;
    /// null when no download has started. Updated on the implementation's download thread.
    /// </summary>
    int? LastProgress { get; }
}