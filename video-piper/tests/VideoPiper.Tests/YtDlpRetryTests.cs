using Microsoft.VisualStudio.TestTools.UnitTesting;
using VideoPiper.Services;

namespace VideoPiper.Tests;

[TestClass]
public class YtDlpRetryTests
{
    // ---- IsRetryable: transient classification ----

    [TestMethod]
    [DataRow("ERROR: Unable to download webpage: HTTP Error 429: Too Many Requests")]
    [DataRow("ERROR: Unable to download JSON metadata: HTTP Error 429 (YouTube)")]
    [DataRow("ERROR: unable to download video data: HTTP Error 503: Service Unavailable")]
    [DataRow("ERROR: unable to download video data: HTTP Error 500: Internal Server Error")]
    [DataRow("ERROR: unable to download video data: HTTP Error 502: Bad Gateway")]
    [DataRow("ERROR: GetUploadHandler timed out")]
    [DataRow("ERROR: reading interaction data timed out")]
    [DataRow("urlopen error timed out")]
    [DataRow("ERROR: unable to download video data: <urlopen error [Errno 110] Connection timed out>")]
    [DataRow("ERROR: unable to download video data: <urlopen error [Errno 104] Connection reset by peer>")]
    [DataRow("socket.timeout: The read operation timed out")]
    [DataRow("ERROR: unable to download video data: <urlopen error _ssl.c:1234: The handshake operation timed out>")]
    [DataRow("ERROR: Unable to download JSON metadata: <urlopen error [SSL: CERTIFICATE_VERIFY_FAILED] certificate verify failed>")]
    [DataRow("ERROR: unable to download video data: <urlopen error [Errno -2] Name or service not known>")]
    [DataRow("ERROR: unable to download video data: <urlopen error [Errno -3] Temporary failure in name resolution>")]
    [DataRow("ERROR: unable to download video data: <urlopen error [Errno 101] Network is unreachable>")]
    [DataRow("ERROR: unable to download video data: <urlopen error [Errno 113] No route to host>")]
    [DataRow("ERROR: unable to download video data: [Errno 104] Connection reset by peer")]
    [DataRow("ERROR: unable to download video data: [Errno 32] Broken pipe")]
    [DataRow("ERROR: unable to download video data: incomplete read")]
    [DataRow("ERROR: [youtube] nsig extraction failed: Please try again")]
    [DataRow("Rate-limit exceeded, please try again later")]
    public void IsRetryable_TransientFailure_ReturnsTrue(string output)
    {
        Assert.IsTrue(YtDlpRetry.IsRetryable(output), $"Expected retryable: {output}");
    }

    [TestMethod]
    [DataRow("ERROR: Unsupported URL: https://example.com/video")]
    [DataRow("ERROR: YouTube does not provide tabs for this URL")]
    [DataRow("ERROR: Sign in to confirm your age. Use --cookies")]
    [DataRow("ERROR: requested format is not available")]
    [DataRow("ERROR: ffmpeg not found. Please install or add to PATH")]
    [DataRow("ERROR: Private video. Sign in to view")]
    [DataRow("ERROR: Video is unavailable")]
    [DataRow("ERROR: nsig extraction failed: 0 known signatures, please report")]
    public void IsRetryable_DefinitiveFailure_ReturnsFalse(string output)
    {
        Assert.IsFalse(YtDlpRetry.IsRetryable(output), $"Expected NOT retryable: {output}");
    }

    [TestMethod]
    public void IsRetryable_NullOrEmpty_ReturnsFalse()
    {
        Assert.IsFalse(YtDlpRetry.IsRetryable(null));
        Assert.IsFalse(YtDlpRetry.IsRetryable(string.Empty));
        Assert.IsFalse(YtDlpRetry.IsRetryable("   "));
    }

    [TestMethod]
    public void IsRetryable_MixedCaseMessage_Matches()
    {
        // yt-dlp wording differs between versions — matching is case-insensitive.
        Assert.IsTrue(YtDlpRetry.IsRetryable("HTTP ERROR 429: TOO MANY REQUESTS"));
        Assert.IsTrue(YtDlpRetry.IsRetryable("ERROR: Unable to Download WebPage: HTTP Error 503"));
    }

    // ---- BackoffDelay: schedule + bounds ----

    [TestMethod]
    public void BackoffDelay_ThirdAttempt_IsWithinOneToFiveSeconds()
    {
        // 2^(3-1) = 4s base, + up to 25% jitter.
        var delay = YtDlpRetry.BackoffDelay(3);
        Assert.IsTrue(delay >= TimeSpan.FromSeconds(4), $"Expected >= 4s, got {delay}");
        Assert.IsTrue(delay <= TimeSpan.FromSeconds(5), $"Expected <= 5s, got {delay}");
    }

    [TestMethod]
    public void BackoffDelay_FirstAttempt_IsAroundOneSecond()
    {
        var delay = YtDlpRetry.BackoffDelay(1);
        Assert.IsTrue(delay >= TimeSpan.FromSeconds(1), $"Expected >= 1s, got {delay}");
        Assert.IsTrue(delay <= TimeSpan.FromSeconds(1.25), $"Expected <= 1.25s, got {delay}");
    }

    [TestMethod]
    public void BackoffDelay_ZeroAttempt_Throws()
    {
        Assert.ThrowsException<ArgumentOutOfRangeException>(() => YtDlpRetry.BackoffDelay(0));
    }

    // ---- RunAsync: attempt counting + retry flow ----

    [TestMethod]
    public async Task RunAsync_FailsThreeTimes_ThrowsAfterMaxAttempts()
    {
        var attempts = 0;
        var retries = new List<int>();

        var ex = await Assert.ThrowsExceptionAsync<InvalidOperationException>(async () =>
            await YtDlpRetry.RunAsync(
                _ =>
                {
                    attempts++;
                    throw new InvalidOperationException("ERROR: HTTP Error 429: Too Many Requests");
                },
                CancellationToken.None,
                onRetry: retries.Add,
                waitForDelay: (_, __) => Task.CompletedTask));

        Assert.AreEqual(3, attempts, "Expected exactly 3 attempts (1 try + 2 retries).");
        CollectionAssert.AreEqual(new List<int> { 1, 2 }, retries, "Expected retry callbacks for attempts 1 and 2.");
        StringAssert.Contains(ex.Message, "429");
    }

    [TestMethod]
    public async Task RunAsync_TransientThenSuccess_ReturnsResult()
    {
        var attempts = 0;

        var result = await YtDlpRetry.RunAsync(
            _ =>
            {
                attempts++;
                if (attempts < 3)
                {
                    throw new InvalidOperationException("ERROR: HTTP Error 503: Service Unavailable");
                }

                return Task.FromResult("ok");
            },
            CancellationToken.None,
            waitForDelay: (_, __) => Task.CompletedTask);

        Assert.AreEqual("ok", result);
        Assert.AreEqual(3, attempts, "Expected the third attempt to succeed.");
    }

    [TestMethod]
    public async Task RunAsync_DefinitiveFailure_DoesNotRetry()
    {
        var attempts = 0;
        var retries = 0;

        await Assert.ThrowsExceptionAsync<InvalidOperationException>(async () =>
            await YtDlpRetry.RunAsync(
                _ =>
                {
                    attempts++;
                    throw new InvalidOperationException("ERROR: Unsupported URL: https://example.com");
                },
                CancellationToken.None,
                onRetry: _ => retries++,
                waitForDelay: (_, __) => Task.CompletedTask));

        Assert.AreEqual(1, attempts, "A definitive failure must not be retried.");
        Assert.AreEqual(0, retries);
    }

    [TestMethod]
    public async Task RunAsync_CancelledDuringDelay_DoesNotRetry()
    {
        var attempts = 0;
        using var cts = new CancellationTokenSource();

        // Task.Delay throws TaskCanceledException (an OperationCanceledException);
        // the point is that cancellation surfaces and no retry happens.
        await Assert.ThrowsExceptionAsync<TaskCanceledException>(async () =>
            await YtDlpRetry.RunAsync(
                _ =>
                {
                    attempts++;
                    // Fail transiently, then cancel while the backoff sleep is in flight.
                    cts.Cancel();
                    throw new InvalidOperationException("ERROR: HTTP Error 429: Too Many Requests");
                },
                cts.Token,
                waitForDelay: (_, token) => Task.Delay(Timeout.Infinite, token)));

        Assert.AreEqual(1, attempts, "A cancelled download must not retry.");
    }

    [TestMethod]
    public async Task RunAsync_AlreadyCancelled_ThrowsBeforeFirstAttempt()
    {
        var attempts = 0;
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsExceptionAsync<OperationCanceledException>(async () =>
            await YtDlpRetry.RunAsync(
                _ =>
                {
                    attempts++;
                    return Task.FromResult(1);
                },
                cts.Token));

        Assert.AreEqual(0, attempts, "An already-cancelled token must not start an attempt.");
    }

    [TestMethod]
    public async Task RunAsync_CancellationDuringAttempt_Propagates()
    {
        using var cts = new CancellationTokenSource();

        await Assert.ThrowsExceptionAsync<TaskCanceledException>(async () =>
            await YtDlpRetry.RunAsync(
                async ct =>
                {
                    cts.Cancel();
                    await Task.Delay(Timeout.Infinite, ct);
                    return 1;
                },
                cts.Token));
    }

    [TestMethod]
    public async Task RunAsync_VoidOperation_RetriesTransientFailure()
    {
        var attempts = 0;
        var retries = 0;

        await YtDlpRetry.RunAsync(
            _ =>
            {
                attempts++;
                if (attempts < 2)
                {
                    throw new InvalidOperationException("ERROR: unable to download webpage: HTTP Error 500");
                }

                return Task.CompletedTask;
            },
            CancellationToken.None,
            onRetry: _ => retries++,
            waitForDelay: (_, __) => Task.CompletedTask);

        Assert.AreEqual(2, attempts);
        Assert.AreEqual(1, retries);
    }
}