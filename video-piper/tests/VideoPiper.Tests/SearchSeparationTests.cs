using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using VideoPiper.Models;
using VideoPiper.Services;
using VideoPiper.ViewModels;

namespace VideoPiper.Tests;

// Pins the search separation: SearchQuery drives only the YouTube search (and
// URL mode), LocalSearchQuery filters the downloaded library instantly via
// FilteredItems. Neither setter may disturb the other's state. Fakes mirror
// the harness in PlayerBugReproTests; OnUi runs synchronously in this host.

[TestClass]
[DoNotParallelize]
public class SearchSeparationTests
{
    private sealed class FakeStreamService : IStreamService
    {
        public Task<Uri> StartAsync(string videoId, MediaKind kind, CancellationToken cancellationToken)
            => Task.FromResult(new Uri("http://127.0.0.1:9/playlist.m3u8"));

        public Task StopAsync() => Task.CompletedTask;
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
        public List<SearchResult> Results { get; } = new();
        public List<string> Queries { get; } = new();

        public Task<IReadOnlyList<SearchResult>> SearchAsync(string query, CancellationToken cancellationToken)
        {
            Queries.Add(query);
            return Task.FromResult<IReadOnlyList<SearchResult>>(Results);
        }

        public Task<string> FetchDetailJsonAsync(string videoId, CancellationToken cancellationToken)
            => Task.FromResult("{}");
    }

    private static async Task<LibraryViewModel> CreateVmAsync(FakeSearchService search)
    {
        var vm = new LibraryViewModel(new FakeDownloadService(), search, new FakeStreamService());
        await vm.InitializeAsync();
        return vm;
    }

    private static readonly SearchResult Result1 = new("vid001", "Queen Hit", "Queen", 180);
    private static readonly SearchResult Result2 = new("vid002", "Second Song", "Someone", 200);

    private static LibraryItem MakeItem(string id, string title, string uploader, string playlist) => new()
    {
        Id = id,
        Title = title,
        Uploader = uploader,
        Playlist = playlist,
        Status = ItemStatus.Complete,
    };

    private static void SeedItems(LibraryViewModel vm)
    {
        vm.Items.Add(MakeItem("abc123", "Bohemian Rhapsody", "Queen", "Greatest Hits"));
        vm.Items.Add(MakeItem("rick99astley", "Never Gonna Give You Up", "Rick Astley", "80s Pop"));
        vm.Items.Add(MakeItem("xyz777", "Imagine", "John Lennon", "Plastic Ono Band"));
        vm.RefreshFilteredItems();
    }

    [TestMethod]
    public async Task SearchQuery_Typing_DoesNotSwitchSection_AndClearsYouTubeResults()
    {
        var search = new FakeSearchService();
        search.Results.AddRange(new[] { Result1, Result2 });
        var vm = await CreateVmAsync(search);

        vm.SearchQuery = "queen";
        await vm.RunSearchNowAsync();
        Assert.AreEqual(2, vm.SearchResults.Count);
        vm.SelectSearchResult(Result1);
        Assert.IsTrue(vm.HasSelectedSearchResult);

        vm.SearchQuery = "queen live";
        Assert.AreEqual(0, vm.SearchResults.Count, "typing in the YouTube box drops stale results");
        Assert.IsFalse(vm.HasSearchResults);
        Assert.IsNull(vm.SelectedSearchResult);
        Assert.AreEqual(LibrarySidebarSection.YouTubeSearch, vm.ActiveSection);

        vm.ActiveSection = LibrarySidebarSection.AllMedia;
        vm.SearchQuery = "beatles";
        Assert.AreEqual(LibrarySidebarSection.AllMedia, vm.ActiveSection,
            "typing a YouTube query from the collection must not flip to the search section");
        Assert.AreEqual(0, vm.SearchResults.Count);
    }

    [TestMethod]
    public async Task LocalSearchQuery_FiltersLibrary_AndLeavesYouTubeStateUntouched()
    {
        var search = new FakeSearchService();
        search.Results.Add(Result1);
        var vm = await CreateVmAsync(search);
        SeedItems(vm);

        vm.SearchQuery = "queen";
        await vm.RunSearchNowAsync();
        vm.SelectSearchResult(Result1);
        var selectedId = vm.SelectedSearchResult?.Id;
        Assert.AreEqual(LibrarySidebarSection.YouTubeSearch, vm.ActiveSection);

        // Id-only match: no title/uploader/playlist contains this text.
        vm.LocalSearchQuery = "RICK99";
        Assert.AreEqual(1, vm.FilteredItems.Count);
        Assert.AreEqual("rick99astley", vm.FilteredItems[0].Id);

        vm.LocalSearchQuery = "queen";
        Assert.AreEqual(1, vm.FilteredItems.Count);
        Assert.AreEqual("abc123", vm.FilteredItems[0].Id);

        vm.LocalSearchQuery = "plastic ono";
        Assert.AreEqual(1, vm.FilteredItems.Count);
        Assert.AreEqual("xyz777", vm.FilteredItems[0].Id);

        Assert.AreEqual(1, vm.SearchResults.Count, "local typing must not touch YouTube results");
        Assert.IsTrue(vm.HasSearchResults);
        Assert.AreEqual(selectedId, vm.SelectedSearchResult?.Id);
        Assert.AreEqual(LibrarySidebarSection.YouTubeSearch, vm.ActiveSection);
    }

    [TestMethod]
    public async Task RunSearchNow_PopulatesResults_AndSwitchesToSearchSection()
    {
        var search = new FakeSearchService();
        search.Results.AddRange(new[] { Result1, Result2 });
        var vm = await CreateVmAsync(search);
        Assert.AreEqual(LibrarySidebarSection.AllMedia, vm.ActiveSection);

        vm.SearchQuery = "queen";
        Assert.AreEqual(LibrarySidebarSection.AllMedia, vm.ActiveSection, "typing alone must not switch");

        await vm.RunSearchNowAsync();

        Assert.AreEqual(LibrarySidebarSection.YouTubeSearch, vm.ActiveSection);
        Assert.AreEqual(2, vm.SearchResults.Count);
        Assert.IsTrue(vm.HasSearchResults);
        Assert.IsTrue(vm.ShowSearchList);
        Assert.IsFalse(vm.IsSearching);
        CollectionAssert.AreEqual(new[] { "queen" }, search.Queries);
    }

    [TestMethod]
    public async Task ClearSearch_LeavesLocalSearchQueryIntact()
    {
        var vm = await CreateVmAsync(new FakeSearchService());
        SeedItems(vm);

        vm.LocalSearchQuery = "bohemian";
        Assert.AreEqual(1, vm.FilteredItems.Count);

        vm.SearchQuery = "queen";
        vm.ClearSearch();

        Assert.AreEqual("", vm.SearchQuery);
        Assert.IsFalse(vm.HasSearchResults);
        Assert.AreEqual(LibrarySidebarSection.AllMedia, vm.ActiveSection);
        Assert.AreEqual("bohemian", vm.LocalSearchQuery, "ClearSearch must not wipe the library filter");
        Assert.AreEqual(1, vm.FilteredItems.Count);
    }
}
