using Microsoft.VisualStudio.TestTools.UnitTesting;
using VideoPiper.Services;

namespace VideoPiper.Tests;

[TestClass]
public class SearchServiceTests
{
    [TestMethod]
    public async Task SearchAsync_WithValidQuery_ReturnsResults()
    {
        // Tests real yt-dlp search execution
        var system = new SystemService(new ToolUpdateService());
        var status = await system.CheckToolsAsync();
        if (!status.YtDlp.Available)
        {
            Assert.Inconclusive("yt-dlp is not available on test environment.");
            return;
        }

        var search = new SearchService(system);
        var results = await search.SearchAsync("queen bohemian rhapsody", CancellationToken.None);

        Assert.IsNotNull(results);
        Assert.IsTrue(results.Count > 0, "Expected at least 1 search result.");
        var first = results[0];
        Assert.IsFalse(string.IsNullOrWhiteSpace(first.Id));
        Assert.IsFalse(string.IsNullOrWhiteSpace(first.Title));
        Assert.IsFalse(string.IsNullOrWhiteSpace(first.MetaText));
    }

    [TestMethod]
    public void DetailText_WithUploaderAndDuration_FormatsBoth()
    {
        var r = new SearchResult("abc", "Title", "jawed", 2520.5);
        Assert.AreEqual("Av jawed · 42:00", r.DetailText);
    }

    [TestMethod]
    public void DetailText_WithHourLength_FormatsHms()
    {
        var r = new SearchResult("abc", "Title", "jawed", 3703.0);
        Assert.AreEqual("Av jawed · 1:01:43", r.DetailText);
    }

    [TestMethod]
    public void DetailText_NoUploaderNoDuration_ReturnsNull()
    {
        var r = new SearchResult("abc", "Title", null, null);
        Assert.IsNull(r.DetailText);
    }
}
