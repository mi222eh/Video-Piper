using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using VideoPiper.Models;
using VideoPiper.Services;
using VideoPiper.ViewModels;

namespace VideoPiper.Tests;

[TestClass]
// The assembly runs tests at method-level parallelism (MSTestSettings.cs). This class
// is stateful — a static UiPoster plus one shared temp dir with fixed file names —
// so its methods must not overlap (a concurrent test wrote a1.mp3 while this class
// was writing the same file, and the shared static made updates race).
[DoNotParallelize]
public class CdBurnViewModelTests
{
    private static string _tempDir = string.Empty;

    [ClassInitialize]
    public static void ClassInit(TestContext _)
    {
        _tempDir = Directory.CreateTempSubdirectory("vp-burn-vm-").FullName;
        // Run observable-state updates inline so tests see deterministic state.
        CdBurnViewModel.UiPoster = a => a();
    }

    [ClassCleanup]
    public static void ClassCleanup()
    {
        CdBurnViewModel.UiPoster = null;
        try
        {
            Directory.Delete(_tempDir, recursive: true);
        }
        catch
        {
            // temp cleanup is best-effort
        }
    }

    // ─── Fakes & stubs ───────────────────────────────────────────────────────

    private sealed class FakeBurnService : ICdBurnService
    {
        public IReadOnlyList<CdBurnDriveInfo> DrivesToReturn { get; set; } = Array.Empty<CdBurnDriveInfo>();
        public Exception? ListDrivesException { get; set; }
        public CdBurnResult BurnResult { get; set; } = new(true, null);

        public int BurnedDriveIndex { get; private set; } = -1;
        public List<string>? BurnedFiles { get; private set; }
        public string? BurnedDiscTitle { get; private set; }

        public Task<IReadOnlyList<CdBurnDriveInfo>> ListDrivesAsync()
            => ListDrivesException is { } ex
                ? Task.FromException<IReadOnlyList<CdBurnDriveInfo>>(ex)
                : Task.FromResult(DrivesToReturn);

        public Task<CdBurnResult> BurnAsync(
            int driveIndex,
            IReadOnlyList<string> audioFilePaths,
            string discTitle,
            Action<CdBurnProgress> onProgress,
            CancellationToken cancellationToken)
        {
            BurnedDriveIndex = driveIndex;
            BurnedFiles = audioFilePaths.ToList();
            BurnedDiscTitle = discTitle;
            return Task.FromResult(BurnResult);
        }
    }

    private sealed class StubTrackSource : IBurnTrackSource
    {
        public ObservableCollection<LibraryItem> Items { get; } = new();
        public bool IsRootSet { get; set; }
        public event PropertyChangedEventHandler? PropertyChanged;

        public void RaiseIsRootSet()
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsRootSet)));
    }

    private static LibraryItem AudioItem(string id, string title, int sizeBytes, DateTimeOffset added)
    {
        var path = Path.Combine(_tempDir, id + ".mp3");
        File.WriteAllBytes(path, new byte[sizeBytes]);
        var item = new LibraryItem
        {
            Id = id,
            Title = title,
            Kind = MediaKind.Audio,
        };
        item.SetPath(MediaKind.Audio, path);
        item.Status = ItemStatus.Complete;
        item.AddedUtc = added;
        return item;
    }

    private static async Task<CdBurnViewModel> CreateVm(
        FakeBurnService service,
        StubTrackSource source,
        bool initialize = true)
    {
        var vm = new CdBurnViewModel(service, source);
        if (initialize)
        {
            await vm.InitializeAsync();
        }

        return vm;
    }

    private static async Task WaitForAsync(Func<bool> condition, int timeoutMs = 2000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }

        Assert.IsTrue(condition(), "condition was not met within the timeout");
    }

    // ─── Drive listing ───────────────────────────────────────────────────────

    [TestMethod]
    public async Task Initialize_ListsDrives_WaitsForDriveSelection()
    {
        var service = new FakeBurnService
        {
            DrivesToReturn = new[]
            {
                new CdBurnDriveInfo(0, "TSSTcorp CDDMW-D", 1),
                new CdBurnDriveInfo(1, "Pioneer DVDRW", 1),
            },
        };
        var vm = await CreateVm(service, new StubTrackSource());

        Assert.AreEqual(2, vm.Drives.Count);
        Assert.IsTrue(vm.HasDrives);
        Assert.AreEqual(-1, vm.SelectedDriveIndex, "no drive is auto-selected");
        Assert.IsFalse(vm.BurnCommand.CanExecute(null));
    }

    [TestMethod]
    public async Task Initialize_WithoutDrives_DisablesBurn()
    {
        var vm = await CreateVm(new FakeBurnService(), new StubTrackSource());

        Assert.AreEqual(0, vm.Drives.Count);
        Assert.IsFalse(vm.HasDrives);
        Assert.AreEqual(-1, vm.SelectedDriveIndex);
        Assert.IsFalse(vm.BurnCommand.CanExecute(null));
    }

    [TestMethod]
    public async Task Initialize_WithoutDrives_ShowsNoRecorderState()
    {
        var vm = await CreateVm(new FakeBurnService(), new StubTrackSource());

        Assert.AreEqual(CdBurnState.NoRecorder, vm.BurnState);
        Assert.IsTrue(vm.ShowBurnStateReason);
        StringAssert.Contains(vm.BurnStateReason, "CD-upptagare");
    }

    [TestMethod]
    public async Task Burn_NonBlankMedia_BlocksBurnWithReason()
    {
        var service = new FakeBurnService { DrivesToReturn = new[] { new CdBurnDriveInfo(0, "Drive0", 5) } };
        var vm = await CreateVm(service, new StubTrackSource());
        vm.SelectedDriveIndex = 0;

        Assert.AreEqual(CdBurnState.NotBlank, vm.BurnState);
        Assert.IsTrue(vm.ShowBurnStateReason);
        StringAssert.Contains(vm.BurnStateReason, "inte tom");
        Assert.IsFalse(vm.BurnCommand.CanExecute(null));
    }

    [TestMethod]
    public async Task Burn_NoMedia_BlocksBurnWithReason()
    {
        var service = new FakeBurnService { DrivesToReturn = new[] { new CdBurnDriveInfo(0, "Drive0", 8) } };
        var vm = await CreateVm(service, new StubTrackSource());
        vm.SelectedDriveIndex = 0;

        Assert.AreEqual(CdBurnState.NoMedia, vm.BurnState);
        StringAssert.Contains(vm.BurnStateReason, "skiva");
        Assert.IsFalse(vm.BurnCommand.CanExecute(null));
    }

    [TestMethod]
    public async Task Burn_UnreadableMediaState_BlocksBurnWithReason()
    {
        var service = new FakeBurnService { DrivesToReturn = new[] { new CdBurnDriveInfo(0, "Drive0", -1) } };
        var vm = await CreateVm(service, new StubTrackSource());
        vm.SelectedDriveIndex = 0;

        Assert.AreEqual(CdBurnState.UnsupportedMedia, vm.BurnState);
        Assert.IsFalse(string.IsNullOrEmpty(vm.BurnStateReason));
        Assert.IsFalse(vm.BurnCommand.CanExecute(null));
    }

    [TestMethod]
    public async Task BurnState_FollowsSelectedDrive()
    {
        var service = new FakeBurnService
        {
            DrivesToReturn = new[]
            {
                new CdBurnDriveInfo(0, "Blank", 1),
                new CdBurnDriveInfo(1, "Full", 3),
            },
        };
        var vm = await CreateVm(service, new StubTrackSource());
        vm.SelectedDriveIndex = 0;

        Assert.AreEqual(CdBurnState.Ready, vm.BurnState);
        Assert.IsFalse(vm.ShowBurnStateReason);
        Assert.AreEqual(string.Empty, vm.BurnStateReason);

        vm.SelectedDriveIndex = 1;

        Assert.AreEqual(CdBurnState.DiscFull, vm.BurnState);
        Assert.IsTrue(vm.ShowBurnStateReason);
        StringAssert.Contains(vm.BurnStateReason, "full");
    }

    [TestMethod]
    public async Task Initialize_WhenDriveListFails_ClearsDriveList()
    {
        var service = new FakeBurnService
        {
            ListDrivesException = new InvalidOperationException("no IMAPI2"),
        };
        var vm = await CreateVm(service, new StubTrackSource());

        Assert.AreEqual(0, vm.Drives.Count);
        Assert.IsFalse(vm.HasDrives);
        Assert.AreEqual(-1, vm.SelectedDriveIndex);
    }

    // ─── Track list ──────────────────────────────────────────────────────────

    [TestMethod]
    public async Task Initialize_ListsOnlyCompleteAudioItems()
    {
        var source = new StubTrackSource { IsRootSet = true };
        var t0 = DateTimeOffset.UtcNow;
        source.Items.Add(AudioItem("a1", "Färdig", 1024, t0));                       // complete audio → in
        source.Items.Add(AudioItem("a2", "Kör fortfarande", 2048, t0));
        source.Items[source.Items.Count - 1].Status = ItemStatus.Downloading;       // not complete → out
        source.Items.Add(AudioItem("a3", "Saknas på disk", 4096, t0));
        File.Delete(source.Items[source.Items.Count - 1].AudioFilePath!);             // no file → out
        var video = new LibraryItem { Id = "v1", Title = "Video", Kind = MediaKind.Video };
        video.SetPath(MediaKind.Video, Path.Combine(_tempDir, "v1.mp4"));
        File.WriteAllBytes(video.VideoFilePath!, new byte[8192]);
        video.Status = ItemStatus.Complete;
        source.Items.Add(video);                                                       // no audio file → out

        var vm = await CreateVm(new FakeBurnService(), source);

        Assert.AreEqual(1, vm.Tracks.Count);
        Assert.AreEqual("Färdig", vm.Tracks[0].Title);
        Assert.AreEqual(1024, vm.Tracks[0].FileSize);
        Assert.IsTrue(vm.HasTracks);
    }

    [TestMethod]
    public async Task Initialize_OrdersTracksByAddedDescending()
    {
        var source = new StubTrackSource { IsRootSet = true };
        var t0 = DateTimeOffset.UtcNow;
        source.Items.Add(AudioItem("old", "Gammal", 10, t0.AddDays(-2)));
        source.Items.Add(AudioItem("new", "Ny", 10, t0));

        var vm = await CreateVm(new FakeBurnService(), source);

        Assert.AreEqual("Ny", vm.Tracks[0].Title);
        Assert.AreEqual("Gammal", vm.Tracks[1].Title);
    }

    [TestMethod]
    public async Task TrackList_RefreshesWhenItemAddedToLibrary()
    {
        var source = new StubTrackSource { IsRootSet = true };
        var vm = await CreateVm(new FakeBurnService(), source);
        Assert.AreEqual(0, vm.Tracks.Count);

        source.Items.Add(AudioItem("a1", "Ny kom", 1024, DateTimeOffset.UtcNow));

        Assert.AreEqual(1, vm.Tracks.Count);
        Assert.AreEqual("Ny kom", vm.Tracks[0].Title);
    }

    // ─── Selection & burn gating ─────────────────────────────────────────────

    [TestMethod]
    public async Task SelectAll_MarksEveryTrackAndEnablesBurn()
    {
        var source = new StubTrackSource { IsRootSet = true };
        source.Items.Add(AudioItem("a1", "Låt 1", 1024, DateTimeOffset.UtcNow));
        source.Items.Add(AudioItem("a2", "Låt 2", 2048, DateTimeOffset.UtcNow));
        var service = new FakeBurnService { DrivesToReturn = new[] { new CdBurnDriveInfo(0, "Drive0", 1) } };
        var vm = await CreateVm(service, source);
        vm.SelectedDriveIndex = 0;

        vm.SelectAllCommand.Execute(null);

        Assert.AreEqual(2, vm.SelectedCount);
        Assert.AreEqual(3072, vm.TotalSelectedBytes);
        Assert.IsTrue(vm.BurnCommand.CanExecute(null));
    }

    [TestMethod]
    public async Task DeselectAll_ClearsSelectionAndDisablesBurn()
    {
        var source = new StubTrackSource { IsRootSet = true };
        source.Items.Add(AudioItem("a1", "Låt 1", 1024, DateTimeOffset.UtcNow));
        var service = new FakeBurnService { DrivesToReturn = new[] { new CdBurnDriveInfo(0, "Drive0", 1) } };
        var vm = await CreateVm(service, source);
        vm.SelectAllCommand.Execute(null);

        vm.DeselectAllCommand.Execute(null);

        Assert.AreEqual(0, vm.SelectedCount);
        Assert.AreEqual(0L, vm.TotalSelectedBytes);
        Assert.IsFalse(vm.BurnCommand.CanExecute(null));
    }

    [TestMethod]
    public async Task ToggleTrack_FlipsSelection()
    {
        var source = new StubTrackSource { IsRootSet = true };
        source.Items.Add(AudioItem("a1", "Låt 1", 1024, DateTimeOffset.UtcNow));
        var service = new FakeBurnService { DrivesToReturn = new[] { new CdBurnDriveInfo(0, "Drive0", 1) } };
        var vm = await CreateVm(service, source);

        vm.ToggleTrackCommand.Execute("a1");
        Assert.AreEqual(1, vm.SelectedCount);

        vm.ToggleTrackCommand.Execute("a1");
        Assert.AreEqual(0, vm.SelectedCount);
    }

    [TestMethod]
    public async Task BurnGated_ByDriveSelection()
    {
        var source = new StubTrackSource { IsRootSet = true };
        source.Items.Add(AudioItem("a1", "Låt 1", 1024, DateTimeOffset.UtcNow));
        var vm = await CreateVm(new FakeBurnService(), source); // no drives
        vm.SelectAllCommand.Execute(null);

        Assert.AreEqual(1, vm.SelectedCount);
        Assert.IsFalse(vm.BurnCommand.CanExecute(null), "no drive selected → burn must stay disabled");
    }

    [TestMethod]
    public async Task Selection_SurvivesTrackRefresh()
    {
        var source = new StubTrackSource { IsRootSet = true };
        source.Items.Add(AudioItem("a1", "Låt 1", 1024, DateTimeOffset.UtcNow));
        var service = new FakeBurnService { DrivesToReturn = new[] { new CdBurnDriveInfo(0, "Drive0", 1) } };
        var vm = await CreateVm(service, source);
        vm.SelectAllCommand.Execute(null);
        Assert.AreEqual(1, vm.SelectedCount);

        source.Items.Add(AudioItem("a2", "Låt 2", 2048, DateTimeOffset.UtcNow));

        Assert.AreEqual(2, vm.Tracks.Count);
        Assert.AreEqual("a1", vm.Tracks.First(t => t.Id == "a1").Id);
        Assert.IsTrue(vm.Tracks.First(t => t.Id == "a1").IsSelected, "selection must survive the refresh");
        Assert.AreEqual(1, vm.SelectedCount);
    }

    // ─── Burn orchestration ──────────────────────────────────────────────────

    [TestMethod]
    public async Task Burn_SendsSelectedFilesToService_AndReportsSuccess()
    {
        var source = new StubTrackSource { IsRootSet = true };
        source.Items.Add(AudioItem("a1", "Låt 1", 1024, DateTimeOffset.UtcNow));
        source.Items.Add(AudioItem("a2", "Låt 2", 2048, DateTimeOffset.UtcNow));
        var service = new FakeBurnService { DrivesToReturn = new[] { new CdBurnDriveInfo(0, "Drive0", 1) } };
        var vm = await CreateVm(service, source);
        vm.SelectedDriveIndex = 0;
        vm.SelectAllCommand.Execute(null);

        vm.BurnCommand.Execute(null);
        await WaitForAsync(() => vm.IsComplete);

        Assert.IsTrue(vm.IsSuccess);
        Assert.IsFalse(vm.IsBusy);
        Assert.AreEqual(0, service.BurnedDriveIndex);
        Assert.IsNotNull(service.BurnedFiles);
        Assert.AreEqual(2, service.BurnedFiles!.Count);
        Assert.IsTrue(service.BurnedFiles.All(File.Exists));
    }

    [TestMethod]
    public async Task Burn_Failure_SetsError()
    {
        var source = new StubTrackSource { IsRootSet = true };
        source.Items.Add(AudioItem("a1", "Låt 1", 1024, DateTimeOffset.UtcNow));
        var service = new FakeBurnService
        {
            DrivesToReturn = new[] { new CdBurnDriveInfo(0, "Drive0", 1) },
            BurnResult = new(false, "Disken är full."),
        };
        var vm = await CreateVm(service, source);
        vm.SelectedDriveIndex = 0;
        vm.SelectAllCommand.Execute(null);

        vm.BurnCommand.Execute(null);
        await WaitForAsync(() => vm.IsComplete);

        Assert.IsFalse(vm.IsSuccess);
        Assert.AreEqual("Disken är full.", vm.Error);
        Assert.IsTrue(vm.HasError);
    }

    // ─── OnUi drop behavior (#42) ────────────────────────────────────────────

    [TestMethod]
    public async Task OnUi_WithoutPoster_DropsUpdateWithoutThrowing()
    {
        var previous = CdBurnViewModel.UiPoster;
        CdBurnViewModel.UiPoster = null;
        try
        {
            var service = new FakeBurnService
            {
                DrivesToReturn = new[] { new CdBurnDriveInfo(0, "Drive0", 1) },
            };
            var vm = new CdBurnViewModel(service, new StubTrackSource());

            await vm.InitializeAsync(); // must not throw; the update is dropped

            Assert.AreEqual(0, vm.Drives.Count, "with no poster the update must be dropped, not applied");
            Assert.IsFalse(vm.HasDrives);
        }
        finally
        {
            CdBurnViewModel.UiPoster = previous;
        }
    }
}
