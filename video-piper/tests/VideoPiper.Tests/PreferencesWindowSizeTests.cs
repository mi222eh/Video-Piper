using VideoPiper.Services;

namespace VideoPiper.Tests;

// PreferencesService.DirectoryOverrideForTests is process-wide static state. Every test
// in this class acquires a process-wide test mutex in Setup so no other test class can
// flip the override (or write the shared preferences.json) while these assertions run.
[TestClass]
public class PreferencesWindowSizeTests
{
    // Shared by every test in this class (and any other test class that adopts it) to
    // serialise access to the process-wide PreferencesService.DirectoryOverrideForTests.
    private static readonly System.Threading.Mutex PrefsTestMutex = new(false, @"Local\VideoPiperPrefsTestsMutex");
    private string _tempDir = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        PrefsTestMutex.WaitOne();
        _tempDir = Path.Combine(Path.GetTempPath(), "VideoPiperPrefsTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        PreferencesService.DirectoryOverrideForTests = _tempDir;
    }

    [TestCleanup]
    public void Cleanup()
    {
        PreferencesService.DirectoryOverrideForTests = null;
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
        PrefsTestMutex.ReleaseMutex();
    }

    [TestMethod]
    public void WindowSizes_SimpleAndAdvanced_AreIndependent()
    {
        PreferencesService.SetWindowSize(isSimple: true, width: 600, height: 640);
        PreferencesService.SetWindowSize(isSimple: false, width: 1060, height: 740);

        var simple = PreferencesService.GetWindowSize(isSimple: true);
        var advanced = PreferencesService.GetWindowSize(isSimple: false);

        Assert.AreEqual((600, 640), simple);
        Assert.AreEqual((1060, 740), advanced);

        // Writing one app's size must not touch the other's.
        PreferencesService.SetWindowSize(isSimple: true, width: 620, height: 660);
        Assert.AreEqual((620, 660), PreferencesService.GetWindowSize(isSimple: true));
        Assert.AreEqual((1060, 740), PreferencesService.GetWindowSize(isSimple: false));
    }

    [TestMethod]
    public void WindowSizes_LegacyKeysMigrateToAdvanced_OnlyWhenAdvancedKeysMissing()
    {
        // A pre-split preferences.json: only the legacy WindowWidth/WindowHeight keys.
        File.WriteAllText(
            Path.Combine(_tempDir, "preferences.json"),
            """{"WindowWidth": 1565, "WindowHeight": 1119}""");

        // Advanced falls back to the legacy seed ...
        Assert.AreEqual((1565, 1119), PreferencesService.GetWindowSize(isSimple: false));
        // ... the simple app has no legacy keys and stays unset.
        Assert.IsNull(PreferencesService.GetWindowSize(isSimple: true));

        // Writing the advanced size overrides the legacy seed.
        PreferencesService.SetWindowSize(isSimple: false, width: 1200, height: 800);
        Assert.AreEqual((1200, 800), PreferencesService.GetWindowSize(isSimple: false));
    }

    [TestMethod]
    public void WindowSizes_OutOfRangeValues_AreClampedOnWrite()
    {
        PreferencesService.SetWindowSize(isSimple: true, width: 100, height: 100);
        var simple = PreferencesService.GetWindowSize(isSimple: true);
        Assert.AreEqual((400, 300), simple); // clamped up to the minimum

        PreferencesService.SetWindowSize(isSimple: false, width: 9999, height: 9999);
        var advanced = PreferencesService.GetWindowSize(isSimple: false);
        Assert.AreEqual((4000, 4000), advanced); // clamped down to the maximum
    }

    [TestMethod]
    public void WindowSizes_OutOfRangeStoredValues_AreRejectedOnRead()
    {
        // A hand-corrupted file with values outside the sane range must not restore.
        File.WriteAllText(
            Path.Combine(_tempDir, "preferences.json"),
            """{"SimpleWindowWidth": 100, "SimpleWindowHeight": 100, "AdvancedWindowWidth": 99999, "AdvancedWindowHeight": 99999}""");

        Assert.IsNull(PreferencesService.GetWindowSize(isSimple: true));
        Assert.IsNull(PreferencesService.GetWindowSize(isSimple: false));
    }

    [TestMethod]
    public void WindowSizes_MissingFile_ReturnsNull()
    {
        Assert.IsNull(PreferencesService.GetWindowSize(isSimple: true));
        Assert.IsNull(PreferencesService.GetWindowSize(isSimple: false));
        Assert.IsNull(PreferencesService.GetWindowSize());
    }

    [TestMethod]
    public void SetWindowSize_Parameterless_DelegatesToAdvanced()
    {
        PreferencesService.SetWindowSize(1060, 740);
        Assert.AreEqual((1060, 740), PreferencesService.GetWindowSize(isSimple: false));
        Assert.IsNull(PreferencesService.GetWindowSize(isSimple: true));
    }

    [TestMethod]
    public void OtherPreferences_SurviveWindowSizeWrites()
    {
        // The shared-file rule: writing one app's window size must not lose other prefs.
        PreferencesService.SetFormat(VideoPiper.Models.MediaKind.Video);
        PreferencesService.SetMaxHeight(1440);
        PreferencesService.SetWindowSize(isSimple: true, width: 600, height: 640);

        Assert.AreEqual(VideoPiper.Models.MediaKind.Video, PreferencesService.GetFormat());
        Assert.AreEqual(1440, PreferencesService.GetMaxHeight());
        Assert.AreEqual((600, 640), PreferencesService.GetWindowSize(isSimple: true));
    }
}