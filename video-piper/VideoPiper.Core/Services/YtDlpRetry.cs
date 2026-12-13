
namespace VideoPiper.Services;

/// <summary>
/// Bounded automatic retry for transient yt-dlp failures. yt-dlp exits 1 for many
/// error classes; the user-visible ones that are worth retrying are network blips,
/// HTTP rate limits (429), server errors (5xx), timeouts and temporary DNS/conn
/// failures — all of which carry recognizable messages in stderr. Definitive
/// failures (bad URL, unsupported site, missing tools) fail immediately without
/// a retry, and a cancelled download never retries (cancellation always wins).
/// </summary>
public static class YtDlpRetry
{
    /// <summary>Total attempts per download: the first try plus up to <see cref="MaxRetries"/> retries.</summary>
    public const int MaxAttempts = 3;

    private const int MaxRetries = MaxAttempts - 1;

    /// <summary>Backoff before the first retry; each subsequent retry doubles this.</summary>
    private static readonly TimeSpan BaseDelay = TimeSpan.FromSeconds(1);

    /// <summary>Upper bound on a single backoff sleep, so a long test suite never stalls.</summary>
    private static readonly TimeSpan MaxDelay = TimeSpan.FromSeconds(30);

    /// <summary>
    /// yt-dlp output fragments that signal a transient failure worth retrying.
    /// Case-insensitive substring match (yt-dlp wording differs between versions).
    /// </summary>
    private static readonly string[] RetryablePatterns =
    {
        "HTTP Error 429",
        "HTTP Error 500",
        "HTTP Error 502",
        "HTTP Error 503",
        "HTTP Error 504",
        "HTTP Error 522",
        "Too Many Requests",
        "Internal Server Error",
        "Bad Gateway",
        "Service Unavailable",
        "Gateway Timeout",
        "timed out",
        "timeout",
        "Unable to download",
        "Temporary failure",
        "Connection reset",
        "Connection refused",
        "Connection aborted",
        "Broken pipe",
        "Network is unreachable",
        "No route to host",
        "Read timed out",
        "SSLError",
        "incomplete read",
        "getaddrinfo failed",
        "Name or service not known",
        "Temporary failure in name resolution",
        "Rate-limit",
        "rate limit",
        "Please try again",
    };

    /// <summary>
    /// True when the yt-dlp output (stderr, sometimes stdout) indicates a transient
    /// failure — the attempt may succeed if repeated. Definitive failures (bad URL,
    /// unsupported site, missing tools) do not match and are never retried.
    /// </summary>
    public static bool IsRetryable(string? output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return false;
        }

        foreach (var pattern in RetryablePatterns)
        {
            if (output.Contains(pattern, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// <see cref="RunAsync{T}"/> for operations that return no value (the
    /// fire-and-report download paths).
    /// </summary>
    public static Task RunAsync(
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken,
        Action<int>? onRetry = null,
        Func<TimeSpan, CancellationToken, Task>? waitForDelay = null)
    {
        return RunAsync<object?>(
            async ct => { await operation(ct); return null; },
            cancellationToken,
            onRetry,
            waitForDelay);
    }

    /// <summary>
    /// The delay before retry attempt <paramref name="attempt"/> (1-based: 1s, 2s, 4s)
    /// plus up to 25% jitter, so concurrent queue workers do not retry in lockstep.
    /// Never negative and never above <see cref="MaxDelay"/>.
    /// </summary>
    public static TimeSpan BackoffDelay(int attempt)
    {
        if (attempt < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(attempt), attempt, "Retry attempts are 1-based.");
        }

        var baseMs = BaseDelay.TotalMilliseconds * Math.Pow(2, attempt - 1);
        var jitter = Random.Shared.NextDouble() * baseMs * 0.25;
        return TimeSpan.FromMilliseconds(Math.Min(baseMs + jitter, MaxDelay.TotalMilliseconds));
    }

    /// <summary>
    /// Runs <paramref name="operation"/> up to <see cref="MaxAttempts"/> times. After a
    /// failed attempt the failure is classified with <see cref="IsRetryable"/>: a
    /// definitive failure is rethrown immediately; a transient one is retried after
    /// <see cref="BackoffDelay"/> (jittered exponential). The delay is interruptible by
    /// <paramref name="cancellationToken"/> — a cancelled wait aborts and the
    /// cancellation propagates, so a cancelled download never retries. Cancellation
    /// during an attempt propagates too. <paramref name="onRetry"/> is invoked before
    /// each retry (attempt number, 1-based) for user-visible feedback.
    /// </summary>
    public static async Task<T> RunAsync<T>(
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken,
        Action<int>? onRetry = null,
        Func<TimeSpan, CancellationToken, Task>? waitForDelay = null)
    {
        waitForDelay ??= Task.Delay;
        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                return await operation(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (attempt < MaxAttempts && IsRetryable(ex.Message))
            {
                var delay = BackoffDelay(attempt);
                Log.For(typeof(YtDlpRetry)).LogWarning(
                    "yt-dlp misslyckades (försök {0}/{1}) — provar igen om {2:N1} s: {3}",
                    attempt, MaxAttempts, delay.TotalSeconds, ex.Message);

                onRetry?.Invoke(attempt);
                await waitForDelay(delay, cancellationToken);
            }
        }
    }
}