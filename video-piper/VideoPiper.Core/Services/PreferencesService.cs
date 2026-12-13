using System.IO;
using System.Text.Json;
using System.Threading;
using VideoPiper.Models;

namespace VideoPiper.Services;

/// <summary>
/// How removing a library item treats its media on disk: delete the file(s) (and any
/// folders left empty), or keep the files and only remove the index entry.
/// </summary>
public enum DeleteMode
{
    DeleteFiles,
    KeepFiles,
}

/// <summary>
/// Persists user preferences as JSON in the app's local data folder,
/// replacing the previous localStorage-based storage.
/// </summary>
public static class PreferencesService
{
    private sealed record Prefs(string? SavePath, string? LibraryRoot, MediaKind? Format, DeleteMode? DeleteMode, int? MaxHeight, int? MinFps, int? WindowWidth = null, int? WindowHeight = null, int? SimpleWindowWidth = null, int? SimpleWindowHeight = null, int? AdvancedWindowWidth = null, int? AdvancedWindowHeight = null);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    // Cross-process lock around every read-modify-write of preferences.json: the simple
    // and advanced apps are separate products that share this file (spec §6), and a
    // concurrent last-writer-wins rewrite can lose an update. A crashed process that
    // dies while holding the lock must not poison it: AbandonedMutexException means the
    // mutex was acquired (state may be inconsistent, but the file write is atomic below).
    private static readonly Mutex PrefsMutex = new(false, @"Local\VideoPiperPrefsMutex");

    /// <summary>
    /// Read-modify-write under the cross-process mutex, persisted atomically
    /// (temp file + <see cref="File.Replace"/>). <paramref name="mutate"/> returns the
    /// new record to store, or null to skip the write.
    /// </summary>
    private static void Mutate(Func<Prefs?, Prefs?> mutate)
    {
        bool acquired = false;
        try
        {
            acquired = PrefsMutex.WaitOne(TimeSpan.FromSeconds(5));
        }
        catch (AbandonedMutexException)
        {
            // A previous holder crashed while holding the lock — the mutex IS acquired.
            acquired = true;
        }

        if (!acquired)
        {
            return; // Best effort: never block the UI on a stuck holder.
        }

        try
        {
            // 'with' expressions throw on a null receiver, so hand the mutate func an
            // empty record when the file does not exist yet.
            var updated = mutate(Load() ?? new Prefs(null, null, null, null, null, null));
            if (updated is not null)
            {
                WriteAtomic(FilePath, JsonSerializer.Serialize(updated, JsonOptions));
            }
        }
        finally
        {
            try { PrefsMutex.ReleaseMutex(); } catch (ApplicationException) { }
        }
    }

    /// <summary>Writes <paramref name="content"/> atomically: temp file next to the target, then replace.</summary>
    private static void WriteAtomic(string path, string content)
    {
        var dir = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(dir);
        var temp = Path.Combine(dir, Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllText(temp, content);
            if (File.Exists(path))
            {
                File.Replace(temp, path, null, true);
            }
            else
            {
                File.Move(temp, path);
            }
        }
        catch
        {
            try { File.Delete(temp); } catch { }
            throw;
        }
    }

    /// <summary>
    /// Test seam: when set (unit tests only), preferences are read/written inside this
    /// directory instead of %APPDATA%\VideoPiper. Never set by the app.
    /// </summary>
    public static string? DirectoryOverrideForTests { get; set; }

    private static string LocalFolderPath
    {
        get
        {
            if (DirectoryOverrideForTests is { } overrideDir)
            {
                Directory.CreateDirectory(overrideDir);
                return overrideDir;
            }

            // Store user data in the roaming AppData folder (%AppData%\VideoPiper), NOT
            // %LocalAppData%\VideoPiper: the latter is Velopack's install root when the
            // app is Velopack-installed, and Velopack replaces/uninstalls that whole
            // folder on update/uninstall (see docs.velopack.io preserved-files).
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VideoPiper");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    private static string FilePath => Path.Combine(LocalFolderPath, "preferences.json");

    /// <summary>The app's local data folder (preferences, cached thumbnails).</summary>
    public static string AppDataDirectory => LocalFolderPath;

    public static string? GetSavePath()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return null;
            }

            var prefs = JsonSerializer.Deserialize<Prefs>(File.ReadAllText(FilePath), JsonOptions);
            return prefs?.SavePath;
        }
        catch
        {
            return null;
        }
    }

    public static void SetSavePath(string? path)
    {
        try
        {
            Mutate(p => p with { SavePath = path });
        }
        catch
        {
            // Best effort: preferences are non-critical.
        }
    }

    public static string? GetLibraryRoot() => Load()?.LibraryRoot;

    public static void SetLibraryRoot(string? root)
    {
        try
        {
            Mutate(p => p with { LibraryRoot = root });
        }
        catch
        {
            // Best effort: preferences are non-critical.
        }
    }

    /// <summary>The preferred output format for downloads (defaults to audio/MP3).</summary>
    public static MediaKind GetFormat() => Load()?.Format ?? MediaKind.Audio;

    public static void SetFormat(MediaKind format)
    {
        try
        {
            Mutate(p => p with { Format = format });
        }
        catch
        {
            // Best effort: preferences are non-critical.
        }
    }

    /// <summary>How removing a library item treats its files (default: delete files and emptied folders).</summary>
    public static DeleteMode GetDeleteMode() => Load()?.DeleteMode ?? DeleteMode.DeleteFiles;

    public static void SetDeleteMode(DeleteMode mode)
    {
        try
        {
            Mutate(p => p with { DeleteMode = mode });
        }
        catch
        {
            // Best effort: preferences are non-critical.
        }
    }

    /// <summary>Maximum video height for video downloads (default: 1080).</summary>
    public static int GetMaxHeight() => Load()?.MaxHeight ?? 1080;

    public static void SetMaxHeight(int height)
    {
        try
        {
            Mutate(p => p with { MaxHeight = height });
        }
        catch
        {
            // Best effort: preferences are non-critical.
        }
    }

    /// <summary>Minimum framerate (fps) for video downloads (default: 60; 0 = no minimum).</summary>
    public static int GetMinFps() => Load()?.MinFps ?? 60;

    public static void SetMinFps(int fps)
    {
        try
        {
            Mutate(p => p with { MinFps = fps });
        }
        catch
        {
            // Best effort: preferences are non-critical.
        }
    }

    /// <summary>
    /// The last remembered window size for one app (width x height), or null when never
    /// set. The advanced app falls back to the legacy <c>WindowWidth/WindowHeight</c>
    /// keys when its own keys are missing (pre-split installs); the simple app has no
    /// legacy keys. Out-of-range values (&lt;400x300 or &gt;4000x4000) are rejected.
    /// </summary>
    public static (int Width, int Height)? GetWindowSize(bool isSimple)
    {
        var p = Load();
        int? w, h;
        if (isSimple)
        {
            w = p?.SimpleWindowWidth;
            h = p?.SimpleWindowHeight;
        }
        else
        {
            w = p?.AdvancedWindowWidth ?? p?.WindowWidth;
            h = p?.AdvancedWindowHeight ?? p?.WindowHeight;
        }

        if (w is int width && h is int height && width >= 400 && width <= 4000 && height >= 300 && height <= 4000)
        {
            return (width, height);
        }
        return null;
    }

    /// <summary>The last remembered window size of the advanced app (defaults; kept for App.xaml.cs).</summary>
    public static (int Width, int Height)? GetWindowSize() => GetWindowSize(isSimple: false);

    /// <summary>
    /// Remembers the window size of one app, clamped to sane bounds so a collapsed
    /// window never poisons the next launch. Values outside 400x300 … 4000x4000 are
    /// clamped into range.
    /// </summary>
    public static void SetWindowSize(bool isSimple, int width, int height)
    {
        try
        {
            width = Math.Clamp(width, 400, 4000);
            height = Math.Clamp(height, 300, 4000);
            Mutate(p => p with
            {
                SimpleWindowWidth = isSimple ? width : p?.SimpleWindowWidth,
                SimpleWindowHeight = isSimple ? height : p?.SimpleWindowHeight,
                AdvancedWindowWidth = isSimple ? p?.AdvancedWindowWidth : width,
                AdvancedWindowHeight = isSimple ? p?.AdvancedWindowHeight : height,
            });
        }
        catch
        {
            // Best effort: preferences are non-critical.
        }
    }

    /// <summary>Remembers the window size of the advanced app (defaults; kept for App.xaml.cs).</summary>
    public static void SetWindowSize(int width, int height) => SetWindowSize(isSimple: false, width, height);
    private static Prefs? Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return null;
            }

            return JsonSerializer.Deserialize<Prefs>(File.ReadAllText(FilePath), JsonOptions);
        }
        catch
        {
            return null;
        }
    }
    private static string ThemeFile => Path.Combine(LocalFolderPath, "theme.json");

    // In-process mirror of theme.json: the settings page opens/closes many times per
    // session and every IsDark surface reads through GetTheme(), so the file is parsed
    // once and kept hot by SetTheme (#102: one source of truth for the theme state).
    private static string? CachedTheme;

    private static string? LoadThemeFromDisk()
    {
        try
        {
            if (!File.Exists(ThemeFile))
            {
                return null;
            }

            var prefs = JsonSerializer.Deserialize<ThemePrefs>(File.ReadAllText(ThemeFile));
            return prefs?.Theme;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// The current theme name ("dark"/"light"), or null when never set (fresh installs
    /// start dark). Read through <see cref="GetTheme"/>, which is backed by an
    /// in-process cache — the single source of truth for every theme surface.
    /// </summary>
    public static string? GetTheme() => CachedTheme ??= LoadThemeFromDisk();

    /// <summary>Persists the theme and notifies every subscriber (all theme surfaces
    /// stay in sync in-process, AGENTS.md §5.5: state transitions in one place).</summary>
    public static void SetTheme(string? theme)
    {
        try
        {
            WriteAtomic(ThemeFile, JsonSerializer.Serialize(new ThemePrefs(theme)));
        }
        catch
        {
            // Best effort: preferences are non-critical.
        }

        CachedTheme = theme;
        ThemeChanged?.Invoke(theme);
    }

    /// <summary>Test seam: clears the in-process theme cache so the next
    /// <see cref="GetTheme"/> re-reads theme.json from disk. Never called by the app
    /// (unit tests reset the state between cases).</summary>
    public static void ResetThemeCacheForTests() => CachedTheme = null;

    /// <summary>Raised on every in-process <see cref="SetTheme"/> so the app's theme
    /// surfaces (title-strip glyph, settings toggle) can resync without a restart.</summary>
    public static event Action<string?>? ThemeChanged;

    private sealed record ThemePrefs(string? Theme);
}
