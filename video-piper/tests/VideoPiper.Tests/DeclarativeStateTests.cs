using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using VideoPiper.Models;
using VideoPiper.Services;
using VideoPiper.ViewModels;

namespace VideoPiper.Tests;

// Pins the declarative-state fixes for #97/#98/#99: observable properties must raise
// PropertyChanged, and every command whose CanExecute gate reads a state property must
// be refreshed when that property changes (the AGENTS.md §5.3 RefreshCanExecute gotcha).
// Fakes mirror the harness in SearchSeparationTests/PlayerBugReproTests; OnUi runs
// synchronously in this host (LibraryViewModel.UiPoster / SettingsViewModel.PostToUi null).

[TestClass]
[DoNotParallelize]
public class DeclarativeStateTests
{
    // ---------------------------------------------------------------
    // #97 — SettingsViewModel.AppHasUpdate must notify (the "Uppdatera nu"
    // button's Visibility binds to it).
    // ---------------------------------------------------------------

    private sealed class FakeAppUpdateService : IAppUpdateService
    {
        public AppUpdateCheckResult NextResult { get; set; } = AppUpdateCheckResult.UpToDate;
        public string? LatestVersion { get; set; }
        public string? LastError { get; set; }
        public int? LastProgress { get; set; }

        public Task<AppUpdateCheckResult> CheckAsync() => Task.FromResult(NextResult);

        public Task ApplyUpdateAsync() => Task.CompletedTask;
    }

    private sealed class FakeToolUpdateService : IToolUpdateService
    {
        public event Action<string, double?>? Progress { add { } remove { } }

        public Task<ToolUpdateResult> CheckToolAsync(string tool, bool apply)
            => Task.FromResult(new ToolUpdateResult(tool, "2026.01.01", "2026.01.01", false, null));
    }

    private static string TempPrefDir(string tag)
    {
        // Repo-local scratch dir (AGENTS.md convention: .local/): this environment's
        // sandbox denies writes to %TEMP% for .NET processes.
        var repoRoot = FindRepoRoot();
        var dir = Path.Combine(repoRoot, ".local", "vp-test-scratch", "vp-declarative-" + tag + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        PreferencesService.DirectoryOverrideForTests = dir;
        return dir;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AGENTS.md")))
        {
            dir = dir.Parent;
        }
        return dir?.FullName ?? AppContext.BaseDirectory;
    }

    private static SettingsViewModel CreateSettingsVm(FakeAppUpdateService appUpdate)
        => new(appUpdate, new FakeToolUpdateService());

    [TestMethod]
    public async Task AppHasUpdate_UpdateAvailable_RaisesPropertyChanged()
    {
        TempPrefDir("97a");
        try
        {
            var appUpdate = new FakeAppUpdateService { NextResult = AppUpdateCheckResult.UpdateAvailable };
            var vm = CreateSettingsVm(appUpdate);

            var notified = new List<string?>();
            vm.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

            await vm.CheckAppAsync(interactive: true);

            CollectionAssert.Contains(notified, nameof(vm.AppHasUpdate),
                "AppHasUpdate must raise PropertyChanged — the Uppdatera nu button's Visibility binds to it (#97)");
            Assert.IsTrue(vm.AppHasUpdate);
        }
        finally
        {
            PreferencesService.DirectoryOverrideForTests = null;
        }
    }

    [TestMethod]
    public async Task AppHasUpdate_TrueToFalse_RaisesPropertyChanged()
    {
        TempPrefDir("97b");
        try
        {
            var appUpdate = new FakeAppUpdateService { NextResult = AppUpdateCheckResult.UpdateAvailable };
            var vm = CreateSettingsVm(appUpdate);
            await vm.CheckAppAsync(interactive: true);
            Assert.IsTrue(vm.AppHasUpdate);

            // A second check finds nothing: the flag must flip back AND notify,
            // hiding the button again.
            appUpdate.NextResult = AppUpdateCheckResult.UpToDate;
            var notified = new List<string?>();
            vm.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

            await vm.CheckAppAsync(interactive: true);

            CollectionAssert.Contains(notified, nameof(vm.AppHasUpdate),
                "AppHasUpdate true→false must also notify (#97)");
            Assert.IsFalse(vm.AppHasUpdate);
            Assert.IsFalse(vm.UpdateAppCommand.CanExecute(null));
        }
        finally
        {
            PreferencesService.DirectoryOverrideForTests = null;
        }
    }

    // ---------------------------------------------------------------
    // #98/#99 — LibraryViewModel command gates during downloads.
    // ---------------------------------------------------------------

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
        public Task<IReadOnlyList<SearchResult>> SearchAsync(string query, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<SearchResult>>(new List<SearchResult>());

        public Task<string> FetchDetailJsonAsync(string videoId, CancellationToken cancellationToken)
            => Task.FromResult("{}");
    }

    private static async Task<LibraryViewModel> CreateLibraryVmAsync(string root)
    {
        var vm = new LibraryViewModel(new FakeDownloadService(), new FakeSearchService(), new FakeStreamService());
        PreferencesService.SetLibraryRoot(root);
        await vm.InitializeAsync();
        return vm;
    }

    private static readonly BindingFlags PrivateInstance =
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static void SetPrivate(object target, string property, object? value)
        => target.GetType().GetProperty(property, PrivateInstance)!.SetValue(target, value);

    private static void CallPrivate(object target, string method, params object?[] args)
        => target.GetType().GetMethod(method, PrivateInstance)!.Invoke(target, args);

    // A queued item's LibraryItem registered in the store index — the store reloads it
    // (RecoverInterrupted leaves Queued untouched) so it appears in vm.Items.
    private static void SeedQueuedItem(string root, string id, string title)
    {
        Directory.CreateDirectory(Path.Combine(root, ".videopiper"));
        var item = new LibraryItem { Id = id, Title = title, Status = ItemStatus.Queued };
        var json = JsonSerializer.Serialize(new { Version = 1, Items = new[] { item } });
        File.WriteAllText(Path.Combine(root, ".videopiper", "library.json"), json);
    }

    // Repo-local scratch root for library folders (this environment's sandbox denies
    // %TEMP% writes to .NET processes; .local/ is the repo's scratch convention).
    private static string ScratchRoot(string tag)
    {
        var root = Path.Combine(FindRepoRoot(), ".local", "vp-test-scratch", "vp-declarative-" + tag + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    [TestMethod]
    public async Task IsDownloading_Flip_RefreshesBrowseResyncPasteGates()
    {
        var root = ScratchRoot("98");
        Directory.CreateDirectory(root);
        PreferencesService.SetLibraryRoot(root);
        try
        {
            var vm = await CreateLibraryVmAsync(root);
            Assert.IsFalse(vm.IsDownloading);
            Assert.IsTrue(vm.BrowseCommand.CanExecute(null), "idle: Bläddra enabled");
            Assert.IsTrue(vm.ResyncCommand.CanExecute(null), "idle: Synka om enabled (root set)");
            Assert.IsTrue(vm.PasteCommand.CanExecute(null), "idle: Klistra in enabled");

            // Simulate the worker's busy-state flip: the private setter runs the same
            // RefreshCanExecute fan-out the real worker triggers on the UI thread.
            SetPrivate(vm, "IsDownloading", true);

            Assert.IsFalse(vm.BrowseCommand.CanExecute(null),
                "downloading: Bläddra must disable — gate reads !IsDownloading (#98)");
            Assert.IsFalse(vm.ResyncCommand.CanExecute(null),
                "downloading: Synka om must disable — gate reads !IsDownloading (#98)");
            Assert.IsFalse(vm.PasteCommand.CanExecute(null),
                "downloading: Klistra in must disable — gate reads !IsBusy (#98)");

            SetPrivate(vm, "IsDownloading", false);

            Assert.IsTrue(vm.BrowseCommand.CanExecute(null), "idle again: Bläddra re-enabled");
            Assert.IsTrue(vm.ResyncCommand.CanExecute(null), "idle again: Synka om re-enabled");
            Assert.IsTrue(vm.PasteCommand.CanExecute(null), "idle again: Klistra in re-enabled");
        }
        finally
        {
            PreferencesService.SetLibraryRoot(null);
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    [TestMethod]
    public async Task IsFetching_Flip_RefreshesPasteGate()
    {
        var root = ScratchRoot("98f");
        Directory.CreateDirectory(root);
        PreferencesService.SetLibraryRoot(root);
        try
        {
            var vm = await CreateLibraryVmAsync(root);
            Assert.IsTrue(vm.PasteCommand.CanExecute(null), "idle: Klistra in enabled");

            // Metadata fetch (IsFetching) also feeds IsBusy — paste must gate on it too.
            SetPrivate(vm, "IsFetching", true);
            Assert.IsFalse(vm.PasteCommand.CanExecute(null),
                "fetching: Klistra in must disable — IsBusy feeds the gate (#98)");

            SetPrivate(vm, "IsFetching", false);
            Assert.IsTrue(vm.PasteCommand.CanExecute(null), "idle again: Klistra in re-enabled");
        }
        finally
        {
            PreferencesService.SetLibraryRoot(null);
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    [TestMethod]
    public async Task SelectedItemCompletesInPlace_PlaySelectedCommandEnables()
    {
        var root = ScratchRoot("99");
        Directory.CreateDirectory(root);
        PreferencesService.SetLibraryRoot(root);
        try
        {
            SeedQueuedItem(root, "dl99test", "Färdig nedladdning");
            var vm = await CreateLibraryVmAsync(root);
            Assert.AreEqual(1, vm.Items.Count, "the seeded item loads from the index");
            var item = vm.Items[0];

            // The download worker mutates the registered instance in place: mid-run
            // the selected row is not Complete (Queued/Downloading), exactly like a
            // stranded or re-downloading row.
            item.Status = ItemStatus.Queued;

            vm.SelectedItem = item;
            Assert.IsFalse(vm.PlaySelectedCommand.CanExecute(null),
                "non-complete selected item: Spela disabled (precondition)");

            // The worker lands the final state in place: the SAME instance's Status
            // flips to Complete, then UpsertItem runs (both on the UI thread).
            item.Status = ItemStatus.Complete;
            item.AudioFilePath = Path.Combine(root, "dl99test.mp3");
            File.WriteAllText(item.AudioFilePath, "fake mp3");
            CallPrivate(vm, "UpsertItem", item);

            Assert.IsTrue(vm.PlaySelectedCommand.CanExecute(null),
                "selected item completed in place: Spela must enable without re-clicking (#99)");
        }
        finally
        {
            PreferencesService.SetLibraryRoot(null);
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }
}