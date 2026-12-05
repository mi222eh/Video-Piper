using Microsoft.VisualStudio.TestTools.UnitTesting;
using VideoPiper.Models;
using VideoPiper.Services;

namespace VideoPiper.Tests;

[TestClass]
public class LibraryStoreTests
{
    private string _tempRoot = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "VideoPiperTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_tempRoot))
        {
            try { Directory.Delete(_tempRoot, recursive: true); } catch { }
        }
    }

    [TestMethod]
    public async Task LibraryStore_AddSaveAndLoad_PreservesItems()
    {
        var store = new LibraryStore(_tempRoot);
        var item = new LibraryItem
        {
            Id = "yt_1",
            Title = "Test Song",
            Uploader = "Great Channel",
            Playlist = "Best Playlist",
            Kind = MediaKind.Audio,
            FilePath = Path.Combine(_tempRoot, "test.mp3"),
            DurationSeconds = 180,
            Status = ItemStatus.Complete
        };

        store.AddOrUpdate(item);
        await store.SaveAsync();

        var reloadedStore = new LibraryStore(_tempRoot);
        await reloadedStore.LoadAsync();

        Assert.AreEqual(1, reloadedStore.Items.Count);
        Assert.AreEqual("yt_1", reloadedStore.Items[0].Id);
        Assert.AreEqual("Test Song", reloadedStore.Items[0].Title);
        Assert.AreEqual("Great Channel", reloadedStore.Items[0].Uploader);
        Assert.AreEqual("Best Playlist", reloadedStore.Items[0].Playlist);
    }

    [TestMethod]
    public void LibraryStore_ResolveTargetFolder_SanitizesSpecialCharacters()
    {
        var store = new LibraryStore(_tempRoot);
        var folder = store.ResolveTargetFolder("Artist / Band <Official>: Star*?", "Album: The \"Hits\" | Vol? 1");
        var relative = Path.GetRelativePath(_tempRoot, folder);

        Assert.IsFalse(relative.Contains(':'));
        Assert.IsFalse(relative.Contains('*'));
        Assert.IsFalse(relative.Contains('?'));
        Assert.IsFalse(relative.Contains('"'));
        Assert.IsFalse(relative.Contains('<'));
        Assert.IsFalse(relative.Contains('>'));
        Assert.IsFalse(relative.Contains('|'));
    }
}
