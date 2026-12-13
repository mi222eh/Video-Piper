using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using VideoPiper.Models;

namespace VideoPiper.Services;

/// <summary>
/// Contract for simple-mode (one-off) downloads. View models depend on this interface
/// so it can be faked in tests.
/// </summary>
public interface IDownloadService
{
    Task RunAsync(string targetUrl, string? savePath, MediaKind kind, CancellationToken cancellationToken, Action<DownloadProgress> onProgress);
}

/// <summary>
/// Runs yt-dlp to download a video as MP3 (audio) or MP4 (video), reporting progress line by line.
/// Mirrors the SSE behavior of the previous Deno backend. Registered as a singleton in DI.
/// <see cref="BuildVideoFormat"/>, <see cref="BuildVideoOnlyFormat"/> and <see cref="ParseDestination"/>
/// stay static (pure helpers, used directly by tests and <see cref="LibraryDownloadService"/>).
/// </summary>
public sealed class DownloadService : IDownloadService
{
    private readonly ISystemService _systemService;

    public DownloadService(ISystemService systemService)
    {
        _systemService = systemService;
    }
    /// <summary>
    /// Builds the yt-dlp format string for video downloads from the user's quality preferences.
    /// Prefers the chosen framerate when available, then falls back to the best stream at or below
    /// the chosen height, so a 60fps preference never breaks a 24/30fps source.
    /// </summary>
    public static string BuildVideoFormat(int maxHeight, int minFps)
    {
        var baseBranch = $"bestvideo[ext=mp4][height<={maxHeight}]+bestaudio[ext=m4a]/best[ext=mp4][height<={maxHeight}]/best[ext=mp4]/best";
        if (minFps <= 0)
        {
            return baseBranch;
        }

        var preferred = $"bestvideo[ext=mp4][height<={maxHeight}][fps>={minFps}]+bestaudio[ext=m4a]/";
        return preferred + baseBranch;
    }

    /// <summary>
    /// Builds the yt-dlp format string for downloading **only the video stream** (no audio),
    /// using the same quality preferences as <see cref="BuildVideoFormat"/>. Used when a local
    /// MP3 for the item already exists and will be merged into the video with ffmpeg — this
    /// avoids re-downloading (and re-encoding) the audio. Like <see cref="BuildVideoFormat"/>,
    /// it prefers the chosen framerate when available and falls back to the best video stream
    /// at or below the chosen height (the closest available resolution).
    /// </summary>
    public static string BuildVideoOnlyFormat(int maxHeight, int minFps)
    {
        var baseBranch = $"bestvideo[ext=mp4][height<={maxHeight}]/bestvideo[height<={maxHeight}]/bestvideo";
        if (minFps <= 0)
        {
            return baseBranch;
        }

        var preferred = $"bestvideo[ext=mp4][height<={maxHeight}][fps>={minFps}]/";
        return preferred + baseBranch;
    }

    /// <summary>
    /// Builds the yt-dlp format string for streaming over local HLS. Prefers H.264 video
    /// (MPEG-TS/HLS compatible, and copyable without a live re-encode) and AAC audio at or
    /// below the chosen height, falling back to any stream when the source lacks them.
    /// </summary>
    public static string BuildStreamFormat(int maxHeight, int minFps)
    {
        var h264 = $"bestvideo[height<={maxHeight}][vcodec^=avc1]";
        var fps = minFps > 0 ? $"[fps>={minFps}]" : string.Empty;
        return $"bestvideo[height<={maxHeight}][vcodec^=avc1]{fps}+bestaudio[acodec^=mp4a]/" +
               $"{h264}+bestaudio/" +
               $"best[height<={maxHeight}]/best";
    }

    private static readonly Regex ProgressRegex = new(
        @"\[download\]\s+([\d.]+)%\s+of\s+~?([\d.]+\w+)\s+at\s+([\d.]+\w+/s)\s+ETA\s+([\d:]+)",
        RegexOptions.Compiled);

    public async Task RunAsync(
        string targetUrl,
        string? savePath,
        MediaKind kind,
        CancellationToken cancellationToken,
        Action<DownloadProgress> onProgress)
    {
        var workingDir = !string.IsNullOrWhiteSpace(savePath) && Directory.Exists(savePath)
            ? savePath
            : Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);

        onProgress(new DownloadProgress
        {
            Status = "starting",
            Message = "Startar nedladdning...",
        });

        var tools = await _systemService.CheckToolsAsync();
        var ytDlpPath = tools.YtDlp.Path ?? "yt-dlp";
        var ffmpegLocation = tools.Ffmpeg.Path is not null && File.Exists(tools.Ffmpeg.Path)
            ? $"--ffmpeg-location \"{Path.GetDirectoryName(tools.Ffmpeg.Path)}\" "
            : string.Empty;
        // Once a retry has been scheduled, the error lines of the FAILED attempt are
        // transient noise — the user sees the "Försöker igen" line instead.
        var isRetryAttempt = false;
        try
        {
            await YtDlpRetry.RunAsync(
                async ct =>
                {
                    var args = kind == MediaKind.Audio
                        ? $"{ffmpegLocation}-x --audio-format mp3 --newline --progress \"{targetUrl}\""
                        : $"{ffmpegLocation}-f \"{BuildVideoFormat(PreferencesService.GetMaxHeight(), PreferencesService.GetMinFps())}\" --merge-output-format mp4 --newline --progress \"{targetUrl}\"";

                    var psi = new ProcessStartInfo(ytDlpPath, args)
                    {
                        // No -P is passed, so the child downloads into its CWD. Route it through
                        // SafeWorkingDirectory: the CWD must be traversable (an untrusted reparse
                        // point would make yt-dlp crash with WinError 448), falling back to a
                        // verified temp directory when the save folder is not usable.
                        WorkingDirectory = SafeWorkingDirectory.Resolve(workingDir),
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    };

                    using var process = Process.Start(psi);
                    if (process is null)
                    {
                        throw new InvalidOperationException("Kunde inte starta yt-dlp.");
                    }

                    using var reg = ct.Register(() =>
                    {
                        try
                        {
                            if (!process.HasExited)
                            {
                                process.Kill(entireProcessTree: true);
                            }
                        }
                        catch
                        {
                            // Process may have already exited.
                        }
                    });

                    var errorLines = new List<string>();
                    var destLines = new List<string>();
                    var stdoutTask = ReadLinesAsync(process.StandardOutput, onProgress, kind, isError: false, null, destLines);
                    var stderrTask = ReadLinesAsync(process.StandardError, line =>
                    {
                        if (isRetryAttempt)
                        {
                            return;
                        }

                        onProgress(line);
                    }, kind, isError: true, errorLines, null);

                    await process.WaitForExitAsync(ct);
                    await Task.WhenAll(stdoutTask, stderrTask);

                    if (process.ExitCode == 0)
                    {
                        onProgress(new DownloadProgress
                        {
                            Status = "finished",
                            Percent = 100,
                            Message = "Klar!",
                            Destination = ResolveDestinationPath(ParseDestination(destLines), psi.WorkingDirectory),
                        });
                        return;
                    }

                    var lastErr = errorLines.LastOrDefault(l => !string.IsNullOrWhiteSpace(l));
                    var msg = !string.IsNullOrWhiteSpace(lastErr)
                        ? lastErr.Trim()
                        : $"yt-dlp avslutades med kod {process.ExitCode}";
                    throw new InvalidOperationException(msg);
                },
                cancellationToken,
                onRetry: attempt =>
                {
                    isRetryAttempt = true;
                    onProgress(new DownloadProgress
                    {
                        Status = "retrying",
                        Message = $"Försöker igen ({attempt}/{YtDlpRetry.MaxAttempts - 1})...",
                    });
                });
        }
        catch (OperationCanceledException)
        {
            onProgress(new DownloadProgress
            {
                Status = "error",
                Message = "Nedladdningen avbröts.",
            });
        }
    }

    private static async Task ReadLinesAsync(
        System.IO.StreamReader reader,
        Action<DownloadProgress> onProgress,
        MediaKind kind,
        bool isError,
        List<string>? errorLines,
        List<string>? destLines)
    {
        string? line;
        while ((line = await reader.ReadLineAsync()) is not null)
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (isError && errorLines is not null)
            {
                errorLines.Add(trimmed);
            }

            if (!isError && destLines is not null && IsDestinationLine(trimmed))
            {
                destLines.Add(trimmed);
                continue;
            }

            var match = ProgressRegex.Match(trimmed);
            if (match.Success)
            {
                onProgress(new DownloadProgress
                {
                    Status = "downloading",
                    Percent = double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture),
                    Speed = match.Groups[3].Value,
                    Eta = match.Groups[4].Value,
                    Message = trimmed,
                });
            }
            else if (trimmed.Contains("[ExtractAudio]") || trimmed.Contains("[ffmpeg]"))
            {
                onProgress(new DownloadProgress
                {
                    Status = "converting",
                    Percent = 99,
                    Message = kind == MediaKind.Audio ? "Konverterar till MP3..." : "Sätter ihop video (MP4)...",
                });
            }
            else
            {
                onProgress(new DownloadProgress
                {
                    Status = isError ? "error" : "downloading",
                    Message = trimmed,
                });
            }
        }
    }

    /// <summary>True when a yt-dlp line carries the finished-file path: the classic
    /// "[destination] &lt;path&gt;" line, the audio-extraction line
    /// "[ExtractAudio] Destination: &lt;path&gt;" (emitted by -x instead of
    /// [destination]), or the merge line '[Merger] Merging formats into "&lt;path&gt;"'.</summary>
    private static bool IsDestinationLine(string trimmedLine) =>
        trimmedLine.StartsWith("[destination]", StringComparison.OrdinalIgnoreCase)
        || trimmedLine.StartsWith("[ExtractAudio] Destination:", StringComparison.OrdinalIgnoreCase)
        || trimmedLine.StartsWith("[Merger] Merging formats into", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Extracts the finished file path from yt-dlp's destination lines. Accepted forms
    /// (the last one wins, since merging/conversion can restate the path):
    /// <list type="bullet">
    /// <item>"[destination] &lt;path&gt;" — the classic line.</item>
    /// <item>"[ExtractAudio] Destination: &lt;path&gt;" — audio extraction (-x), which
    /// never emits [destination].</item>
    /// <item>'[Merger] Merging formats into "&lt;path&gt;"' — merged output; the path is
    /// double-quoted by yt-dlp and may contain brackets/spaces, so the quotes are
    /// stripped rather than whitespace-split.</item>
    /// </list>
    /// Lines without a known form are ignored.
    /// </summary>
    public static string? ParseDestination(IReadOnlyCollection<string> destLines)
    {
        string? path = null;
        foreach (var line in destLines)
        {
            var trimmed = line.Trim();
            string candidate;
            if (trimmed.StartsWith("[destination]", StringComparison.OrdinalIgnoreCase))
            {
                candidate = trimmed["[destination]".Length..].Trim();
            }
            else if (trimmed.StartsWith("[ExtractAudio] Destination:", StringComparison.OrdinalIgnoreCase))
            {
                candidate = trimmed["[ExtractAudio] Destination:".Length..].Trim();
            }
            else if (trimmed.StartsWith("[Merger] Merging formats into", StringComparison.OrdinalIgnoreCase))
            {
                var rest = trimmed["[Merger] Merging formats into".Length..].Trim();
                candidate = rest.Length >= 2 && rest[0] == '"' && rest[^1] == '"'
                    ? rest[1..^1]
                    : rest;
            }
            else
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(candidate))
            {
                path = candidate;
            }
        }
        return path;
    }

    /// <summary>
    /// Resolves a parsed destination against the directory yt-dlp actually ran in
    /// (<see cref="ProcessStartInfo.WorkingDirectory"/>). The simple app passes no -P, so
    /// yt-dlp reports RELATIVE paths (e.g. "[ExtractAudio] Destination: Title [id].mp3");
    /// a rooted path is returned unchanged and null/empty passes through.
    /// </summary>
    public static string? ResolveDestinationPath(string? candidate, string workingDir)
    {
        if (string.IsNullOrEmpty(candidate))
        {
            return candidate;
        }

        return Path.IsPathRooted(candidate) ? candidate : Path.GetFullPath(candidate, workingDir);
    }
}
