using Microsoft.VisualStudio.TestTools.UnitTesting;
using VideoPiper.Models;

namespace VideoPiper.Tests;

[TestClass]
public class LibraryItemTests
{
    [TestMethod]
    public void LibraryItem_DurationFormatting_FormatsCorrectly()
    {
        var item1 = new LibraryItem { Id = "1", Title = "Title", Uploader = "Artist", Kind = MediaKind.Audio, DurationSeconds = 215, Status = ItemStatus.Complete };
        Assert.AreEqual("3:35", item1.DurationFormatted);

        var item2 = new LibraryItem { Id = "2", Title = "Title", Uploader = "Artist", Kind = MediaKind.Video, DurationSeconds = 3665, Status = ItemStatus.Complete };
        Assert.AreEqual("1:01:05", item2.DurationFormatted);

        var item3 = new LibraryItem { Id = "3", Title = "Title", Uploader = "Artist", Kind = MediaKind.Audio, DurationSeconds = null, Status = ItemStatus.Complete };
        Assert.AreEqual(string.Empty, item3.DurationFormatted);
    }

    [TestMethod]
    public void LibraryItem_KindLabelAndGlyphs_MatchMediaKind()
    {
        var audioItem = new LibraryItem { Id = "1", Title = "Song", Uploader = "Artist", Kind = MediaKind.Audio, DurationSeconds = 100, Status = ItemStatus.Complete };
        Assert.AreEqual("MP3", audioItem.KindLabel);
        Assert.AreEqual("\uE8D6", audioItem.IconGlyph);

        var videoItem = new LibraryItem { Id = "2", Title = "Vid", Uploader = "Artist", Kind = MediaKind.Video, DurationSeconds = 100, Status = ItemStatus.Complete };
        Assert.AreEqual("MP4", videoItem.KindLabel);
        Assert.AreEqual("\uE714", videoItem.IconGlyph);
    }

    [TestMethod]
    public void LibraryItem_PropertyChanged_FiresOnStatusAndPercentChange()
    {
        var item = new LibraryItem { Id = "1", Title = "Song", Uploader = "Artist", Kind = MediaKind.Audio, DurationSeconds = 100, Status = ItemStatus.Queued };
        var changedProps = new List<string>();
        item.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != null) changedProps.Add(e.PropertyName);
        };

        item.Status = ItemStatus.Downloading;
        item.Percent = 45.5;

        CollectionAssert.Contains(changedProps, nameof(LibraryItem.Status));
        CollectionAssert.Contains(changedProps, nameof(LibraryItem.IsDownloading));
        CollectionAssert.Contains(changedProps, nameof(LibraryItem.Percent));
        CollectionAssert.Contains(changedProps, nameof(LibraryItem.PercentFormatted));
    }
}
