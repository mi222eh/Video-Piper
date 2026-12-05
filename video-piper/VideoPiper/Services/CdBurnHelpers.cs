using System.Globalization;

namespace VideoPiper.Services;

/// <summary>
/// Pure helpers for the CD-burn feature. Zero COM/Win32/Uno references so they can be
/// compiled into the MSTest project. The Windows implementation lives in CdBurnService.cs.
/// </summary>
internal static class CdBurnHelpers
{
    /// <summary>
    /// ISO9660-illegal characters plus a few extra characters that confuse older CD readers.
    /// </summary>
    private static readonly char[] IllegalCharacters =
    {
        '<', '>', ':', '"', '/', '\\', '|', '?', '*', ';', ',', '=', '+', '[', ']', '{', '}', '(', ')', '&', '%', '#', '@', '!', '^', '~', '`', '\'', '"' 
    };

    /// <summary>
    /// Sanitizes a disc title into a name that is safe for an ISO9660 volume label:
    /// strips characters the filesystem cannot represent, trims, uppercases, caps at
    /// <paramref name="maxLength"/> characters, and never returns an empty string
    /// (falls back to "MUSIC" when nothing usable remains).
    /// </summary>
    internal static string SanitizeDiscName(string? title, int maxLength = 32)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return "MUSIC";
        }

        var builder = new System.Text.StringBuilder(title.Length);
        foreach (var ch in title)
        {
            var isIllegal = char.IsControl(ch) || Array.IndexOf(IllegalCharacters, ch) >= 0;
            if (!isIllegal && ch >= ' ')
            {
                builder.Append(ch);
            }
        }

        var trimmed = builder.ToString().Trim();
        if (trimmed.Length == 0)
        {
            return "MUSIC";
        }

        // Collapse repeated whitespace so the label stays tidy.
        var collapsed = string.Join(' ', trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (collapsed.Length > maxLength)
        {
            collapsed = collapsed.Substring(0, maxLength).TrimEnd();
        }

        if (collapsed.Length == 0)
        {
            return "MUSIC";
        }

        return collapsed.ToUpperInvariant();
    }

    /// <summary>
    /// Formats a file size for display in Swedish: "0 B", "N kB", "N,N MB", "N,N GB".
    /// </summary>
    internal static string FormatFileSize(long bytes)
    {
        if (bytes <= 0)
        {
            return "0 B";
        }

        const long kb = 1024L;
        const long mb = 1024L * 1024L;
        const long gb = 1024L * 1024L * 1024L;

        if (bytes < kb)
        {
            return $"{bytes} B";
        }

        if (bytes < mb)
        {
            return $"{bytes / 1024.0:0} kB";
        }

        if (bytes < gb)
        {
            return string.Format(CultureInfo.GetCultureInfo("sv-SE"), "{0:0.0} MB", bytes / (double)mb);
        }

        return string.Format(CultureInfo.GetCultureInfo("sv-SE"), "{0:0.0} GB", bytes / (double)gb);
    }

    /// <summary>
    /// Free space in bytes on the drive containing <paramref name="dirPath"/>, or
    /// null when the drive is not ready or its state cannot be read.
    /// </summary>
    internal static long? GetAvailableFreeSpace(string dirPath)
    {
        try
        {
            var info = new DriveInfo(new DirectoryInfo(dirPath).Root.FullName);
            return info.IsReady ? info.AvailableFreeSpace : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// True when the drive containing <paramref name="dirPath"/> has at least
    /// <paramref name="requiredBytes"/> free. Fails closed when the drive state
    /// cannot be read — a staging copy that cannot be verified must not start.
    /// </summary>
    internal static bool HasEnoughFreeSpace(string dirPath, long requiredBytes)
    {
        if (requiredBytes <= 0)
        {
            return true;
        }

        return GetAvailableFreeSpace(dirPath) is { } free && free >= requiredBytes;
    }

    /// <summary>
    /// Maps an IMAPI <c>IMAPI_FORMAT2_DATA_MEDIA_STATE</c> value (as read from
    /// <c>IDiscFormat2Data.CurrentMediaStatus</c>) to a burn state and a Swedish
    /// reason. <see cref="CdBurnState.Ready"/> has an empty reason; unknown values
    /// (invalid or unreadable, i.e. 0/negative) are treated as unsupported media —
    /// a burn must not start on media whose state cannot be verified.
    /// </summary>
    internal static (CdBurnState State, string Reason) MapMediaState(int mediaState)
        => mediaState switch
        {
            1 => (CdBurnState.Ready, string.Empty),                    // BLANK
            2 => (CdBurnState.DiscFull, "Skivan kan inte skrivas till (slut på livslängd)."), // END_OF_LIFE
            3 => (CdBurnState.DiscFull, "Skivan är full."),             // DISC_FULL
            4 => (CdBurnState.DiscReadOnly, "Skivan är skrivskyddad."), // READ_ONLY
            5 => (CdBurnState.NotBlank, "Skivan är inte tom – den innehåller redan data."),
            6 => (CdBurnState.UnsupportedMedia, "Skivan stöds inte för data-CD-bränning."),
            7 => (CdBurnState.UnsupportedMedia, "Media stöds inte av den här upptagaren."),
            8 => (CdBurnState.NoMedia, "Ingen skiva i upptagaren."),
            _ => (CdBurnState.UnsupportedMedia, "Media i upptagaren stöds inte för brännning."),
        };

    // ── Red Book (audio CD) geometry ─────────────────────────────────────────
    // A Red Book audio CD stores 588 samples per "frame" (2352 bytes = 588 × 2ch ×
    // 2byte PCM @ 44.1 kHz). 75 frames = 1 second. The lead-out area begins at
    // LBA 11250 + total audio frames (the TOC/lead-out reserve); media capacity is
    // reported by the drive (CD-R ≈ 702.5 MiB = 359,868 user sectors).

    /// <summary>Red Book: samples (per channel) in one CD frame.</summary>
    internal const int CdSamplesPerFrame = 588;

    /// <summary>Red Book: PCM bytes per CD frame (588 samples × 2 channels × 16-bit).</summary>
    internal const int CdBytesPerFrame = 2352;

    /// <summary>Red Book: frames per second (44 100 Hz ÷ 588).</summary>
    internal const int CdFramesPerSecond = 75;

    /// <summary>Red Book: seconds per minute.</summary>
    internal const int CdSecondsPerMinute = 60;

    /// <summary>Red Book: minimum track length is 1 second (75 frames).</summary>
    internal const int CdMinTrackFrames = 75;

    /// <summary>Red Book: the first user-data sector (track 01 pregap base).</summary>
    internal const int CdFirstUserSector = 0;

    /// <summary>
    /// Converts a Red Book MSF address (minute/second/frame) to an LBA sector number
    /// using the CD formula <c>(m × 60 + s) × 75 + f</c>. Returns -1 for a negative
    /// address.
    /// </summary>
    internal static int MsfToLba(int minute, int second, int frame)
    {
        if (minute < 0 || second < 0 || frame < 0)
        {
            return -1;
        }

        return (minute * CdSecondsPerMinute + second) * CdFramesPerSecond + frame;
    }

    /// <summary>
    /// Converts an LBA sector number to a Red Book MSF address. LBA 0 is 00:00:00
    /// (the first user sector); the CD's +150-sector MSF offset is a presentation
    /// detail and is not applied here.
    /// </summary>
    internal static (int Minute, int Second, int Frame) LbaToMsf(int lba)
    {
        if (lba < 0)
        {
            return (0, 0, 0);
        }

        var frame = lba % CdFramesPerSecond;
        var totalSeconds = lba / CdFramesPerSecond;
        var second = totalSeconds % CdSecondsPerMinute;
        var minute = totalSeconds / CdSecondsPerMinute;
        return (minute, second, frame);
    }

    /// <summary>
    /// Formats an LBA sector number as a Red Book time code <c>mm:ss</c>. LBA 0 is
    /// 00:00:00 (the first user sector); the CD's +150-sector MSF offset is a
    /// presentation detail and is not applied here.
    /// </summary>
    internal static string FormatCdTime(int lba)
    {
        var (minute, second, _) = LbaToMsf(lba);
        return $"{minute:00}:{second:00}";
    }

    /// <summary>
    /// Computes the per-track LBA layout for an audio CD. Each track is
    /// <see cref="CdFramesPerSecond"/>-aligned; the first track starts at LBA 0 and
    /// each subsequent track starts at the previous track's end (gapless). Returns the
    /// start LBA, the frame count, and the end LBA (exclusive) for each track, plus the
    /// total audio length in frames.
    /// </summary>
    /// <param name="trackFrames">Per-track frame counts (one per selected track).</param>
    /// <param name="trackStartLba">Out: start LBA per track.</param>
    /// <param name="trackEndLba">Out: end LBA per track (exclusive).</param>
    /// <returns>Total audio frames across all tracks.</returns>
    internal static int ComputeTrackLayout(
        IReadOnlyList<int> trackFrames,
        out IReadOnlyList<int> trackStartLba,
        out IReadOnlyList<int> trackEndLba)
    {
        var n = trackFrames.Count;
        var starts = new int[n];
        var ends = new int[n];
        var cursor = CdFirstUserSector;
        for (var i = 0; i < n; i++)
        {
            starts[i] = cursor;
            cursor += trackFrames[i];
            ends[i] = cursor;
        }

        trackStartLba = starts;
        trackEndLba = ends;
        return cursor - CdFirstUserSector;
    }

    /// <summary>
    /// True when the given track frame counts fit on a blank CD-R of
    /// <paramref name="mediaCapacityFrames"/> frames (lead-out reserved).
    /// </summary>
    internal static bool AudioFitsOnMedia(IReadOnlyList<int> trackFrames, int mediaCapacityFrames)
    {
        var total = 0;
        foreach (var f in trackFrames)
        {
            total += f;
        }

        return total <= mediaCapacityFrames;
    }

    /// <summary>
    /// Builds a per-track <see cref="CdBurnProgress"/> for a given phase. The current
    /// track is <paramref name="currentTrackIndex"/> (0-based); <paramref name="total"/>
    /// is the number of tracks. Used by the audio-CD burn path to report real per-track
    /// progress (#48).
    /// </summary>
    internal static CdBurnProgress TrackProgress(
        int currentTrackIndex,
        int total,
        string fileName,
        double percent,
        string phase)
    {
        var completed = Math.Clamp(currentTrackIndex, 0, total);
        return new CdBurnProgress(
            Percent: Math.Clamp(percent, 0.0, 100.0),
            Phase: phase,
            CurrentFile: fileName,
            TotalFiles: total,
            CompletedFiles: completed);
    }
}
