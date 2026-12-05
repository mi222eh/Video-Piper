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
}
