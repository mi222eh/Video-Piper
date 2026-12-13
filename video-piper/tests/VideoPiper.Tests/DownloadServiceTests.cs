using Microsoft.VisualStudio.TestTools.UnitTesting;
using VideoPiper.Services;

namespace VideoPiper.Tests;

[TestClass]
public class DownloadServiceTests
{
    [TestMethod]
    public void ParseDestination_SingleDestinationLine_ReturnsPath()
    {
        var path = DownloadService.ParseDestination(new[]
        {
            "[destination] /home/user/Music/Queen - Bohemian Rhapsody.mp3",
        });

        Assert.AreEqual("/home/user/Music/Queen - Bohemian Rhapsody.mp3", path);
    }

    [TestMethod]
    public void ParseDestination_MultipleDestinationLines_ReturnsLastPath()
    {
        // yt-dlp can restate the destination after merging/conversion — the final path wins.
        var path = DownloadService.ParseDestination(new[]
        {
            "[destination] /music/Video [abc123].mp4.part",
            "[download] 100% of known size",
            "[destination] /music/Video [abc123].mp4",
        });

        Assert.AreEqual("/music/Video [abc123].mp4", path);
    }

    [TestMethod]
    public void ParseDestination_NoDestinationLines_ReturnsNull()
    {
        var path = DownloadService.ParseDestination(new[]
        {
            "[download]  42.0% of 10.00MiB at  1.00MiB/s ETA 00:10",
        });

        Assert.IsNull(path);
    }

    [TestMethod]
    public void ParseDestination_EmptyLines_ReturnsNull()
    {
        Assert.IsNull(DownloadService.ParseDestination(Array.Empty<string>()));
    }

    [TestMethod]
    public void ParseDestination_ExtractAudioLine_ReturnsPath()
    {
        // -x audio extraction emits "[ExtractAudio] Destination: <path>" and never
        // emits [destination] — without this form the success "Öppna fil" stays disabled.
        var path = DownloadService.ParseDestination(new[]
        {
            "[ExtractAudio] Destination: /music/Queen - Bohemian Rhapsody.mp3",
        });

        Assert.AreEqual("/music/Queen - Bohemian Rhapsody.mp3", path);
    }

    [TestMethod]
    public void ParseDestination_MergerLine_ReturnsQuotedPath()
    {
        // yt-dlp double-quotes the merged output path (it may contain brackets/spaces).
        var path = DownloadService.ParseDestination(new[]
        {
            "[Merger] Merging formats into \"/music/Video [abc123].f137.mp4\"",
        });

        Assert.AreEqual("/music/Video [abc123].f137.mp4", path);
    }

    [TestMethod]
    public void ParseDestination_ExtractAudioThenMerger_ReturnsLastPath()
    {
        // Last destination line wins across forms (conversion/merging restate the path).
        var path = DownloadService.ParseDestination(new[]
        {
            "[ExtractAudio] Destination: /music/Track.mp3",
            "[Merger] Merging formats into \"/music/Track [abc123].mp4\"",
        });

        Assert.AreEqual("/music/Track [abc123].mp4", path);
    }

    [TestMethod]
    public void ResolveDestinationPath_Relative_JoinsAndNormalizes()
    {
        // yt-dlp reports relative paths (no -P is passed); they must resolve against the
        // child working directory or HasDestinationFile's File.Exists checks the app CWD.
        var resolved = DownloadService.ResolveDestinationPath(
            @"Me at the zoo [jNQXAC9IVRw].mp3", @"C:\Music");

        Assert.AreEqual(@"C:\Music\Me at the zoo [jNQXAC9IVRw].mp3", resolved);
    }

    [TestMethod]
    public void ResolveDestinationPath_Absolute_Unchanged()
    {
        var resolved = DownloadService.ResolveDestinationPath(
            @"D:\Music\Track.mp3", @"C:\Music");

        Assert.AreEqual(@"D:\Music\Track.mp3", resolved);
    }

    [TestMethod]
    public void ResolveDestinationPath_NullAndEmpty_PassThrough()
    {
        Assert.IsNull(DownloadService.ResolveDestinationPath(null, @"C:\Music"));
        Assert.AreEqual(string.Empty, DownloadService.ResolveDestinationPath(string.Empty, @"C:\Music"));
    }

    [TestMethod]
    public void BuildVideoFormat_NoFpsMinimum_ReturnsHeightCappedFormat()
    {
        var format = DownloadService.BuildVideoFormat(1080, 0);

        Assert.IsTrue(format.Contains("height<=1080"));
        Assert.IsFalse(format.Contains("fps>="), "no fps branch when minFps <= 0");
        // Starts with the height-capped best video branch.
        Assert.IsTrue(format.StartsWith("bestvideo[ext=mp4][height<=1080]+bestaudio[ext=m4a]/"));
    }

    [TestMethod]
    public void BuildVideoFormat_WithFpsMinimum_PrefersFpsBranchFirstThenFallsBack()
    {
        var format = DownloadService.BuildVideoFormat(1080, 60);

        // The preferred (fps>=60) branch comes first, then the height-capped fallback.
        Assert.IsTrue(format.StartsWith("bestvideo[ext=mp4][height<=1080][fps>=60]+bestaudio[ext=m4a]/"));
        Assert.IsTrue(format.Contains("height<=1080"));
        Assert.IsTrue(format.Contains("fps>=60"));
    }

    [TestMethod]
    public void BuildVideoFormat_HeightCapAppliedInBothBranches()
    {
        var format = DownloadService.BuildVideoFormat(720, 30);

        // The height cap is applied to every video sub-branch (fps-preferred + both fallbacks).
        var occurrences = format.Split("height<=720").Length - 1;
        Assert.AreEqual(3, occurrences, "height cap appears in the fps-preferred and both fallback branches");
    }

    [TestMethod]
    public void BuildVideoOnlyFormat_NeverIncludesAudio()
    {
        Assert.IsFalse(DownloadService.BuildVideoOnlyFormat(1080, 0).Contains("bestaudio"));
        Assert.IsFalse(DownloadService.BuildVideoOnlyFormat(1080, 60).Contains("bestaudio"));
    }

    [TestMethod]
    public void BuildVideoOnlyFormat_NoFpsMinimum_ReturnsHeightCappedVideoOnly()
    {
        var format = DownloadService.BuildVideoOnlyFormat(1080, 0);

        Assert.IsTrue(format.StartsWith("bestvideo[ext=mp4][height<=1080]/"));
        Assert.IsFalse(format.Contains("fps>="), "no fps branch when minFps <= 0");
        Assert.IsFalse(format.Contains("+"), "video-only format never requests an audio stream");
    }

    [TestMethod]
    public void BuildVideoOnlyFormat_WithFpsMinimum_PrefersFpsBranchFirstThenFallsBack()
    {
        var format = DownloadService.BuildVideoOnlyFormat(720, 30);

        Assert.IsTrue(format.StartsWith("bestvideo[ext=mp4][height<=720][fps>=30]/"));
        // The height cap is applied to the fps-preferred and both fallback branches.
        Assert.AreEqual(3, format.Split("height<=720").Length - 1);
    }

    [TestMethod]
    public void BuildVideoOnlyFormat_FallsBackToAnyBestVideo()
    {
        // The last resort is any best video (no height/codec constraints) — never a combined stream.
        var format = DownloadService.BuildVideoOnlyFormat(480, 0);

        Assert.IsTrue(format.EndsWith("/bestvideo"));
        Assert.IsFalse(format.EndsWith("/best") || format.EndsWith("best[ext=mp4]"), "no combined-stream fallback");
    }
}
