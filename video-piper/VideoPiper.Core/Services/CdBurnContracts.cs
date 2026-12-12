using System.Collections;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace VideoPiper.Services;

/// <summary>A CD/DVD drive that can be used to burn a disc.</summary>
/// <param name="MediaState">
/// IMAPI <c>IMAPI_FORMAT2_DATA_MEDIA_STATE</c> value (1 = blank … 8 = no media);
/// -1 when the state could not be read. Mapped to <see cref="CdBurnState"/> by
/// <c>CdBurnHelpers.MapMediaState</c>.
/// </param>
public sealed record CdBurnDriveInfo(int Index, string Name, int MediaState);

/// <summary>
/// Burn-readiness of the drive/media, shown with a Swedish reason while not
/// <see cref="Ready"/>. Derived from the IMAPI media state (see
/// <c>CdBurnHelpers.MapMediaState</c>); the service's pre-flight check remains
/// the authoritative validation at burn start.
/// </summary>
public enum CdBurnState
{
    NoRecorder,
    NoMedia,
    UnsupportedMedia,
    DiscFull,
    DiscReadOnly,
    NotBlank,
    Ready,
}

/// <summary>
/// Progress of a burn: overall percent (0-100), a short Swedish phase label, the
/// current file name, and how many files have been confirmed written.
/// </summary>
public sealed record CdBurnProgress(double Percent, string Phase, string? CurrentFile, int TotalFiles, int CompletedFiles);

/// <summary>Outcome of a burn attempt.</summary>
public sealed record CdBurnResult(bool Success, string? Error);

/// <summary>
/// Contract for burning library audio files to a disc. View models depend on this interface.
/// </summary>
public interface ICdBurnService
{
    /// <summary>Lists the drives that can record a CD/DVD. Never throws.</summary>
    Task<IReadOnlyList<CdBurnDriveInfo>> ListDrivesAsync();

    /// <summary>
    /// Burns the given files to the selected drive. Never throws — failures are reported
    /// via <see cref="CdBurnResult.Error"/>. <paramref name="onProgress"/> fires on the COM
    /// thread; callers must marshal UI updates off it.
    /// </summary>
    Task<CdBurnResult> BurnAsync(
        int driveIndex,
        IReadOnlyList<string> audioFilePaths,
        string discTitle,
        Action<CdBurnProgress> onProgress,
        CancellationToken cancellationToken);
}

