using System.Diagnostics;
using System.IO;
using System.Reflection;
using VideoPiper.Services;
using VideoPiper.ViewModels;

namespace VideoPiper.Tests;

// Pins the QA bugfixes for #101 (settings showed version 1.0.0.0) and #102
// (theme toggle desync across the settings toggle / title-strip glyph).
// Fakes mirror the harness in DeclarativeStateTests; OnUi runs synchronously in
// this host (SettingsViewModel.PostToUi null).

[TestClass]
[DoNotParallelize]
public class QaBugfixTests
{
    private string _tempDir = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "VideoPiperQaBugfixTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        PreferencesService.DirectoryOverrideForTests = _tempDir;
        PreferencesService.ResetThemeCacheForTests();
    }

    [TestCleanup]
    public void Cleanup()
    {
        PreferencesService.DirectoryOverrideForTests = null;
        PreferencesService.ResetThemeCacheForTests();
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    // ---------------------------------------------------------------
    // #101 — app version resolves from the ENTRY assembly (the app exe
    // carries the release FileVersion; the Core assembly defaults to 1.0.0.0).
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

    [TestMethod]
    public void ResolveAppVersion_EntryPreferred_OverExecuting()
    {
        // A VM compiled into a shared library must read the ENTRY assembly's version
        // (the app exe), not its own (Core, 1.0.0.0) — the #101 bug.
        var version = SettingsViewModel.ResolveAppVersion(
            Assembly.GetEntryAssembly(), typeof(PreferencesService).Assembly);
        Assert.IsNotNull(version);
        Assert.AreNotEqual("1.0.0.0", version,
            "the executing (Core) assembly must never win — that is the #101 bug");
    }

    [TestMethod]
    public void ResolveAppVersion_NullEntry_FallsBackToExecuting()
    {
        var executing = typeof(PreferencesService).Assembly;
        var version = SettingsViewModel.ResolveAppVersion(null, executing);
        Assert.AreEqual(FileVersionInfo.GetVersionInfo(executing.Location).FileVersion, version);
    }

    [TestMethod]
    public void ResolveAppVersion_BothNull_ReturnsNull()
    {
        Assert.IsNull(SettingsViewModel.ResolveAppVersion(null, null));
    }

    // ---------------------------------------------------------------
    // #102 — theme state is single-sourced: every surface (settings toggle,
    // title-strip glyph, window) reflects the same state after any toggle.
    // ---------------------------------------------------------------

    private static SettingsViewModel CreateSettingsVm()
        => new(new FakeAppUpdateService(), new FakeToolUpdateService());

    [TestMethod]
    public void ThemeChanged_SetTheme_RaisesEventWithNewValue()
    {
        string? received = "sentinel";
        Action<string?> handler = t => received = t;
        PreferencesService.ThemeChanged += handler;
        try
        {
            PreferencesService.SetTheme("light");
            Assert.AreEqual("light", received, "SetTheme must notify every subscriber");
        }
        finally
        {
            PreferencesService.ThemeChanged -= handler;
        }
    }

    [TestMethod]
    public void IsDark_SettingsToggle_ReflectedByAnotherSurface()
    {
        var settingsVm = CreateSettingsVm();
        var shellVm = new VideoPiper.ViewModels.ShellViewModel();

        // Fresh install (no theme.json): both surfaces start dark.
        Assert.IsTrue(settingsVm.IsDark);
        Assert.IsTrue(shellVm.IsDark);

        // The settings toggle flips the theme (persists + notifies).
        settingsVm.IsDark = false;

        Assert.IsFalse(settingsVm.IsDark, "the settings toggle must read the new state");
        Assert.IsFalse(shellVm.IsDark,
            "the title-strip glyph must follow the settings toggle without a restart (#102)");

        // The other direction: the title-strip glyph toggles back.
        shellVm.ToggleThemeCommand.Execute(null);

        Assert.IsTrue(shellVm.IsDark, "the glyph toggle must flip the theme");
        Assert.IsTrue(settingsVm.IsDark,
            "the settings toggle must follow the glyph toggle without a restart (#102)");
    }

    [TestMethod]
    public void IsDark_SettingsToggle_RaisesPropertyChanged()
    {
        var settingsVm = CreateSettingsVm();
        var notified = new List<string?>();
        settingsVm.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        settingsVm.IsDark = false;

        CollectionAssert.Contains(notified, nameof(settingsVm.IsDark),
            "the settings toggle must notify — the ToggleSwitch binds to IsDark two-way");
    }
}