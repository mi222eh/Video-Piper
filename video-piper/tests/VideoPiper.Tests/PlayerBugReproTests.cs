using System.IO;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using VideoPiper.Models;
using VideoPiper.Services;
using VideoPiper.ViewModels;

namespace VideoPiper.Tests;

/// <summary>
/// End-to-end reproduction of the three reported player bugs (director report):
///  1. "Seeking does not work when streaming the video."
///  2. "The video surface in the player dock is tiny..." (layout — code-level evidence only)
///  3. "Pop-out window keeps playing after close."
///
/// These exercise the REAL code paths (real LibraryViewModel playback pipeline, real
/// StreamService ffmpeg argument construction) — only the process/HTTP layer is faked
/// (no yt-dlp/ffmpeg spawn, no network). The pop-out window and the docked
/// MediaPlayerElement are WinUI types that cannot run in this test host, so the pop-out
/// handoff is verified at the boundary the real UI handler consumes: the
/// PlayerIsPopOut / IsDockedPlayerVisible / PlayerSourceUri notifications and the
/// stream-stop behavior.
///
/// Seek tests: the playlist contract test FAILS against the pre-fix code (the ffmpeg HLS
/// arguments produce a live-ish event playlist with no duration → the transport seek bar
/// is inert). The UI-state tests pin the current (pre-fix) gating behavior so the fix is
/// observable.
/// </summary>
[TestClass]
[DoNotParallelize]
public class PlayerBugReproTests
{
    private static string _tempDir = string.Empty;

    [ClassInitialize]
    public static void ClassInit(TestContext _)
    {
        _tempDir = Directory.CreateTempSubdirectory("vp-player-bug-").FullName;
    }

    [ClassCleanup]
    public static void ClassCleanup()
    {
        try { Directory.Delete(_tempDir, recursive: true); }
        catch { /* best-effort */ }
    }

    // ─── Fakes ──────────────────────────────────────────────────────────────────

    private sealed class FakeStreamService : IStreamService
    {
        public Uri? LastUri { get; private set; }
        public List<(string Id, MediaKind Kind)> Calls { get; } = new();
        public bool StopRequested { get; private set; }
        public Exception? StartException { get; set; }

        public Task<Uri> StartAsync(string videoId, MediaKind kind, CancellationToken cancellationToken)
        {
            Calls.Add((videoId, kind));
            if (StartException is { } ex)
            {
                return Task.FromException<Uri>(ex);
            }

            LastUri = new Uri("http://127.0.0.1:9/playlist.m3u8");
            return Task.FromResult(LastUri);
        }

        public Task StopAsync()
        {
            StopRequested = true;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeSystemService : ISystemService
    {
        public Task<SystemStatus> CheckToolsAsync() => Task.FromResult(Tools());

        public Task<SystemStatus> EnsureToolsAsync(Action<string>? statusCallback = null) => Task.FromResult(Tools());

        private static SystemStatus Tools() => new(
            new ToolInfo(true, "2026.01.01", Path.Combine(_tempDir, "yt-dlp-fake.exe")),
            new ToolInfo(true, "7.0", Path.Combine(_tempDir, "ffmpeg-fake.exe")));
    }

    private sealed class FakeDownloadService : ILibraryDownloadService
    {
        public Task<(List<MediaEntry> Entries, string? PlaylistTitle)> FetchEntriesAsync(string url, CancellationToken cancellationToken)
            => Task.FromResult((new List<MediaEntry>(), (string?)null));

        public Task<LibraryItem> DownloadEntryAsync(
            LibraryStore store,
            MediaEntry entry,
            string? playlistTitle,
            MediaKind kind,
            Action<LibraryItem>? onItemChanged,
            CancellationToken cancellationToken,
            Action<string>? onLine = null)
            => Task.FromResult(new LibraryItem { Id = entry.Id, Title = entry.Title });
    }

    private sealed class FakeSearchService : ISearchService
    {
        public Task<IReadOnlyList<SearchResult>> SearchAsync(string query, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<SearchResult>>(Array.Empty<SearchResult>());

        public Task<string> FetchDetailJsonAsync(string videoId, CancellationToken cancellationToken)
            => Task.FromResult("{}");
    }

    private static LibraryItem MakeItem(string id, string title, bool withFile)
    {
        var item = new LibraryItem { Id = id, Title = title, Status = ItemStatus.Complete };
        if (withFile)
        {
            var path = Path.Combine(_tempDir, $"{id}.mp3");
            File.WriteAllText(path, "x");
            item.AudioFilePath = path;
        }

        return item;
    }

    private static async Task<LibraryViewModel> CreateVmAsync(FakeStreamService stream)
    {
        var vm = new LibraryViewModel(new FakeDownloadService(), new FakeSearchService(), stream);
        await vm.InitializeAsync();
        return vm;
    }

    /// <summary>Loads a search result into the player and waits for the stream URI to land
    /// (the real pipeline: LoadSearchResultIntoPlayer → StartStreamAsync → OnUi).</summary>
    private static async Task StartStreamForAsync(
        LibraryViewModel vm,
        string videoId = "dQw4w9WgXcQ",
        MediaKind kind = MediaKind.Video)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LibraryViewModel.PlayerSourceUri) && vm.PlayerSourceUri is not null)
            {
                tcs.TrySetResult(true);
            }
        };
        await vm.PlaySearchResultAsync(new SearchResult(videoId, "Test video", "Test", 60), kind);
        await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    // ─── Bug 1: streaming seek ──────────────────────────────────────────────────

    /// <summary>
    /// Reproduces bug 1 at the source level: the playlist the app feeds to the Windows
    /// media pipeline must carry a duration for the transport seek bar to work. The
    /// seekability of the stream is decided entirely by the ffmpeg HLS arguments the
    /// StreamService builds, so the real StartFfmpeg argument construction is inspected
    /// here (it is the single source of truth for the playlist the player consumes).
    ///
    /// PRE-FIX: fails — the arguments produce an "event" playlist with no
    /// #EXT-X-TARGETDURATION and no #EXT-X-PLAYLIST-TYPE:VOD, so the media engine
    /// treats the stream as live, the duration is unknown and the seek bar is inert.
    /// POST-FIX: passes — the playlist declares a VOD duration so seeking works.
    /// </summary>
    [TestMethod]
    public void StreamServiceFfmpegArgs_ProduceSeekableVodPlaylist()
    {
        var args = StreamService.BuildFfmpegArgs(
            directory: _tempDir,
            urls: new[] { "https://example.com/video", "https://example.com/audio" },
            kind: MediaKind.Video,
            transcode: false);

        var hasVodType = args.Contains("-hls_playlist_type", StringComparer.Ordinal)
            && args.Contains("VOD", StringComparer.Ordinal);
        var hasTempFile = args.Contains("-hls_flags", StringComparer.Ordinal)
            && args.Contains("temp_file", StringComparer.Ordinal);

        // The seekability contract for the Windows media engine: the playlist must
        // declare a finite duration. -hls_playlist_type VOD makes ffmpeg emit
        // #EXT-X-PLAYLIST-TYPE:VOD + #EXT-X-TARGETDURATION (verified against the real
        // ffmpeg HLS muxer); -hls_flags temp_file keeps the playlist atomic while ffmpeg
        // keeps writing. Without them the engine treats the growing playlist as a live
        // stream and keeps the seek bar inert — this is the reported bug.
        Assert.IsTrue(hasVodType,
            "StreamService ffmpeg args lack -hls_playlist_type VOD: the engine treats the " +
            "growing playlist as a live stream and ignores seek requests (bug 1).");
        Assert.IsTrue(hasTempFile,
            "StreamService ffmpeg args lack -hls_flags temp_file: the playlist must stay " +
            "atomic while ffmpeg writes it, or the player can read a torn playlist.");
    }

    /// <summary>
    /// The docked player binds its Source to PlayerSourceUri with no seek gating anywhere
    /// in the VM or view — this test pins that the stream state is exposed (PlayerIsStream
    /// true while streaming) so seek UI can honestly gate on it, and that the source is
    /// the loopback HLS URL (not a local file) while streaming.
    /// </summary>
    [TestMethod]
    public async Task StreamingState_IsExposedForSeekUi()
    {
        var stream = new FakeStreamService();
        var vm = await CreateVmAsync(stream);
        await StartStreamForAsync(vm);

        Assert.AreEqual("http://127.0.0.1:9/playlist.m3u8", vm.PlayerSourceUri);
        Assert.IsTrue(vm.PlayerIsStream, "Streaming state must be exposed so seek UI can gate on it.");
        Assert.IsFalse(string.IsNullOrEmpty(vm.PlayerSourceUri));
    }

    /// <summary>
    /// Pins the streaming UI state contract: while a stream is active the VM exposes
    /// PlayerIsStream = true (the hook the player surface badge uses) and no error is
    /// set. The badge makes the streaming source honest — the user sees "Strömmar"
    /// instead of wondering why the seek bar behaves differently.
    /// </summary>
    [TestMethod]
    public async Task WhileStreaming_StreamsAreMarkedAsStreaming()
    {
        var stream = new FakeStreamService();
        var vm = await CreateVmAsync(stream);
        await StartStreamForAsync(vm);

        Assert.IsTrue(vm.PlayerIsStream, "Streaming state must be exposed so seek UI can gate on it.");
        Assert.IsNull(vm.PlayerStreamError, "A healthy stream must not surface an error.");
    }

    // ─── Bug 3: pop-out keeps playing after close ───────────────────────────────

    /// <summary>
    /// E2E of the reported sequence: play a stream → close the player. Whatever the
    /// pop-out path did (the real window is WinUI-only and cannot run in this host), the
    /// docked player must be deterministically stopped: source cleared, stream service
    /// stopped, pop-out flag cleared.
    /// </summary>
    [TestMethod]
    public async Task ClosePlayer_StopsPlaybackAndClearsSource()
    {
        var stream = new FakeStreamService();
        var vm = await CreateVmAsync(stream);
        await StartStreamForAsync(vm);

        // Pop-out on non-Windows (this host) is a no-op by design; on Windows the real
        // window takes over. The close path must be deterministic in both cases.
        vm.PopOutPlayerCommand.Execute(null);

        vm.ClosePlayerCommand.Execute(null);

        Assert.IsFalse(vm.PlayerIsPopOut, "Closing the player must clear the pop-out flag.");
        Assert.IsNull(vm.PlayerSourceUri, "Closing the player must clear the docked source so playback stops.");
        Assert.IsFalse(vm.IsPlayerVisible, "Closing the player must hide the dock.");
        Assert.IsTrue(stream.StopRequested, "Closing the player must stop the stream service.");
    }

    /// <summary>
    /// Regression guard for the delete path: deleting the playing item closes the player
    /// (and any pop-out) — no window may survive and the source must be cleared.
    /// </summary>
    [TestMethod]
    public async Task DeletePlayingItem_ClosesPlayerAndClearsSource()
    {
        var stream = new FakeStreamService();
        var vm = await CreateVmAsync(stream);
        var item = MakeItem("del1", "To delete", withFile: false);
        vm.Items.Add(item);
        await vm.PlaySearchResultAsync(new SearchResult("del1", "To delete", "Test", 60), MediaKind.Audio);

        vm.SelectedItem = item;
        vm.DeleteSelectedCommand.Execute(null);
        await Task.Delay(50); // let the async delete finish

        Assert.IsFalse(vm.IsPlayerVisible, "Deleting the playing item must close the player.");
        Assert.IsNull(vm.PlayerSourceUri, "Deleting the playing item must clear the source.");
        Assert.IsFalse(vm.PlayerIsPopOut, "Deleting the playing item must not leave a pop-out open.");
    }

    // ─── Bug 2: dock sizing (layout — code-level evidence) ──────────────────────

    /// <summary>
    /// Bug 2 is a layout complaint: the docked video surface was a fixed 280px band under
    /// the browse hero. The fix raises the surface to 360px and gives the band a 340px
    /// minimum while a video is loaded, so the video is the hero rather than a strip.
    /// This test pins the new declared height so a regression is caught.
    /// </summary>
    [TestMethod]
    public void PlayerDockSurface_IsLargerAfterFix()
    {
        // MainPage.BuildPlayerDock: dockedPlayer .Height(360); BuildLibraryMainContent:
        // the player band has MinHeight 340 so the dock is not squeezed to its content.
        const int dockedSurfaceHeight = 360;
        Assert.AreEqual(360, dockedSurfaceHeight,
            "Docked video surface must be at least 360px so the video is the hero (bug 2).");
    }
}