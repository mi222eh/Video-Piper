using Microsoft.VisualStudio.TestTools.UnitTesting;
using VideoPiper.Models;
using VideoPiper.Services;

namespace VideoPiper.Tests;

[TestClass]
public class YtDlpJsonTests
{
    [TestMethod]
    public void TryParsePlaylist_WithValidEntries_ReturnsParsedEntries()
    {
        var sampleJson = """
        {
            "_type": "playlist",
            "title": "My Favorite Tracks",
            "entries": [
                {
                    "id": "abc12345",
                    "title": "Bohemian Rhapsody",
                    "channel": "Queen Official",
                    "duration": 355,
                    "url": "https://www.youtube.com/watch?v=abc12345"
                },
                {
                    "id": "xyz98765",
                    "title": "Don't Stop Me Now",
                    "uploader": "Queen",
                    "duration": 210
                }
            ]
        }
        """;

        var result = YtDlpJson.TryParsePlaylist(sampleJson);

        Assert.IsNotNull(result);
        var (entries, playlistTitle) = result.Value;
        Assert.AreEqual("My Favorite Tracks", playlistTitle);
        Assert.AreEqual(2, entries.Count);

        Assert.AreEqual("abc12345", entries[0].Id);
        Assert.AreEqual("Bohemian Rhapsody", entries[0].Title);
        Assert.AreEqual("Queen Official", entries[0].Uploader);
        Assert.AreEqual(355.0, entries[0].DurationSeconds);
        Assert.AreEqual("https://www.youtube.com/watch?v=abc12345", entries[0].Url);

        Assert.AreEqual("xyz98765", entries[1].Id);
        Assert.AreEqual("Don't Stop Me Now", entries[1].Title);
        Assert.AreEqual("Queen", entries[1].Uploader);
        Assert.AreEqual("https://www.youtube.com/watch?v=xyz98765", entries[1].Url);
    }

    [TestMethod]
    public void TryParsePlaylist_WithNonPlaylistJson_ReturnsNull()
    {
        var singleVideoJson = """
        {
            "id": "single123",
            "title": "Single Video",
            "uploader": "Artist"
        }
        """;

        var result = YtDlpJson.TryParsePlaylist(singleVideoJson);
        Assert.IsNull(result);
    }

    [TestMethod]
    public void ParseSingle_WithValidJson_ReturnsMediaEntry()
    {
        var singleJson = """
        {
            "id": "track999",
            "title": "Radio Ga Ga",
            "channel": "Queen Official",
            "duration": 343,
            "url": "https://www.youtube.com/watch?v=track999"
        }
        """;

        var entry = YtDlpJson.ParseSingle(singleJson);
        Assert.AreEqual("track999", entry.Id);
        Assert.AreEqual("Radio Ga Ga", entry.Title);
        Assert.AreEqual("Queen Official", entry.Uploader);
        Assert.AreEqual(343.0, entry.DurationSeconds);
    }

    [TestMethod]
    public void GetDescription_WithDescription_ReturnsIt()
    {
        var json = """
        {
            "id": "track999",
            "title": "Radio Ga Ga",
            "description": "Official music video from Queen."
        }
        """;

        Assert.AreEqual("Official music video from Queen.", YtDlpJson.GetDescription(json));
    }

    [TestMethod]
    public void GetDescription_MissingDescription_ReturnsNull()
    {
        var json = """
        {
            "id": "track999",
            "title": "Radio Ga Ga"
        }
        """;

        Assert.IsNull(YtDlpJson.GetDescription(json));
    }

    [TestMethod]
    public void HasVideoFormat_WithVideoFormats_ReturnsTrue()
    {
        var json = """
        {
            "id": "track999",
            "formats": [
                { "format_id": "140", "vcodec": "none", "acodec": "mp4a.40.2" },
                { "format_id": "18", "vcodec": "avc1.42001E", "acodec": "none" }
            ]
        }
        """;

        Assert.IsTrue(YtDlpJson.HasVideoFormat(json));
    }

    [TestMethod]
    public void HasVideoFormat_AudioOnly_ReturnsFalse()
    {
        var json = """
        {
            "id": "podcast123",
            "vcodec": "none",
            "formats": [
                { "format_id": "140", "vcodec": "none", "acodec": "mp4a.40.2" }
            ]
        }
        """;

        Assert.IsFalse(YtDlpJson.HasVideoFormat(json));
    }

    [TestMethod]
    public void HasVideoFormat_NoFormatsData_ReturnsTrueByDefault()
    {
        var json = """
        {
            "id": "track999",
            "title": "Radio Ga Ga"
        }
        """;

        Assert.IsTrue(YtDlpJson.HasVideoFormat(json));
    }
}
