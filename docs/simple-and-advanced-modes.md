# Video Piper — two-project architecture spec (Simple app + Advanced app + shared core)

Status: **implemented** (supersedes the in-app mode-switch design, issue #91). Note
on implementation vs. initial proposal: the Advanced app kept the existing `VideoPiper/`
folder and `VideoPiper.csproj` name (preserving existing project paths and identity),
and shared UI helpers/converters/tokens live in `VideoPiper.Shared/` via MSBuild
`VideoPiper.Shared.targets` rather than a separate Uno class-library project. This
document remains the architecture reference; Swedish labels are UI strings kept verbatim.

---

## 1. Purpose and user intent

The product ships **two separate desktop applications**, one per use case:

- **Video Piper** (advanced) — the full current app: managed library, YouTube search,
  MP3/MP4 downloads, player dock + theater, CD burn, full settings.
- **Video Piper** simple (simple app name TBD, §7) — a small one-off downloader:
  paste a link, pick MP3/MP4, download. It has its **own settings page** (tools,
  theme, quality, save path).

Rationale from the user: the single-app mode switch ("Snabb" / "Avancerat läge")
kept producing "I always get a warning" — an unidentified warning the user wants gone
by physically separating the two products. **OPEN QUESTION (must resolve before
implementation):** the exact warning text/dialog was never captured. Candidates to
check against a running install: the old startup crash dialog (`0xC000027b`,
`Root.RowDefinitions[0]` read before `this.Content` assignment — fixed at
`MainPage.cs:133`), a Windows protected-view / SmartScreen prompt for the unpackaged
`WindowsPackageType=None` exe, or a UAC prompt. The split removes the mode-switch
machinery either way, but the warning itself must be identified and confirmed gone
after the split builds (§9 acceptance).

Behavior contract both apps must satisfy:

- On **switch-free fresh launch**, each app shows exactly its own UI: full chrome,
  content, and window framing for that app — no leftovers from the other app.
- The two apps are **independently installable, independently updatable, and can
  coexist** (§8). Uninstalling one must not break the other.
- Shared preferences (§6) mean format/theme/quality choices travel between the apps.

## 2. Mode definitions → app definitions

The old single-app `ShellMode` enum (`Simple | Library | Burn`,
`ViewModels/ShellViewModel.cs`) and the persisted `AppMode` enum
(`Services/PreferencesService.cs`) become **app identity**, not mode:

| Old concept | New concept |
|---|---|
| `ShellMode.Simple` view | The **Simple app** (own exe, own window) |
| `ShellMode.Library` + `ShellMode.Burn` + settings | The **Advanced app** (own exe, own window) |
| `AppMode` persisted value | Removed from shared prefs (§6); mode is decided by which exe was launched |
| "Avancerat läge" button in simple view | Removed — no switch exists anymore |
| Nav-rail "Snabb" rail item | Removed — no switch exists anymore |

## 3. Current structure (audit facts the split is built on)

All paths relative to `video-piper/`.

### 3.1 Project file

`VideoPiper/VideoPiper.csproj` — Uno.Sdk single project, multi-target:

- `net10.0-windows10.0.26100` (WinAppSDK / WinUI 3, Windows-only)
- `net10.0` (Skia desktop; added only on non-Windows or with `EnableWindowsTargeting`)
- `UnoFeatures`: `CSharpMarkup; SkiaRenderer; Hosting;`
- `OutputType=Exe`, `WindowsPackageType=None`, `ApplicationId=com.videopiper.app`
- Package refs: `Microsoft.Extensions.Logging.Abstractions` (Log facade),
  `Velopack` (windows TFM only).
- Version 3.3.2 / ApplicationVersion 8; version resource props
  (`Company/Product/AssemblyTitle/FileVersion`) exist for SmartScreen heuristics.

Uno.Sdk is pinned in `global.json` (`6.6.42`, sdk `10.0.115`). Versions are centrally
managed in `Directory.Packages.props`.

### 3.2 UI layer (`VideoPiper/`)

| File | Lines | Role |
|---|---|---|
| `MainPage.cs` | 4371 | Everything: shell root grid, nav rail, title strip, all four mode views, player, dialogs, helpers |
| `App.xaml` | 348 | Studio Black tokens (Vp* colors/brushes/styles), 7 converters, 5 DataTemplates |
| `App.xaml.cs` | 349 | `App : Application`, Uno hosting builder, `PostToUiThread`, `SetTheme`, Velopack bootstrap, window size restore/save |
| `VpColors.cs` | — | Non-UI fallback colors used by `BrushFromResource` |
| `Log.cs` | — | Ambient `Log` facade |
| `PlayerPopOutWindow.cs` | — | Standalone player window (advanced only) |
| `GlobalUsings.cs` | — | Host/DI/logger/global usings |
| `app.manifest` | — | Win32 manifest |

`App.xaml` DataTemplates (all advanced-only except where noted):

| Template | Used by |
|---|---|
| `LibraryItemTemplate` (row menu commands via DynamicResource) | library list |
| `LibraryTileTemplate` | library grid view |
| `SearchResultTemplate` | YouTube search results |
| `QueueEntryTemplate` | queue panel |
| `BurnTrackTemplate` | CD burn view |

The simple view uses **no templates** (all its rows are built in code in
`BuildSimpleView`).

### 3.3 `MainPage.cs` builder regions (line numbers at time of audit)

| Region | Lines | Belongs to |
|---|---|---|
| Shell ctor + sync methods (`SyncModeViews`, `SyncSimpleChrome`, `SyncPlayerDock`, `SyncDockState`, `SyncTheater`, `ExitTheater`, `SyncQueueDrawer`, `Ensure*ViewBuilt`, `OnShellPropertyChanged`, `OnLibraryVmPropertyChanged`) | 72–484 | **Split**: shell scaffold is advanced-only; simple view + settings become the Simple app's own page |
| `BuildUpdateBanner` / `SyncUpdateBanner` | 491–610 | shared → both apps' settings pages |
| Helpers: `WithTip` (619), `ConfirmDeleteAsync` (631), `BrushFromResource` (3201) | — | **Shared core candidates** (`ConfirmDeleteAsync` is library-specific → advanced app; `WithTip`/`BrushFromResource` → shared UI lib) |
| `BuildBurnView` | 667–1011 | advanced only |
| `BuildSimpleView` (1012), `BuildSimpleModeSwitch` (1060) | — | **simple app** (switch button deleted — no switch) |
| Library view/search/collection builders | 1086–1937 | advanced only |
| `BuildErrorCard` (1938) — simple-mode error card | — | **simple app** |
| `BuildLibraryErrorCard` (1972), `BuildLibraryProgressCard` (2033), `BuildQueueDrawer` (2130), `BuildQueueLogPanel` (2226) | — | advanced only |
| `BuildPlayer` (2354–3141), `BuildPlayerKindButton` (3181) | — | advanced only |
| `BuildNavRail` (3223), `BuildTitleStrip` (3316) | — | advanced only (simple app gets no rail/strip) |
| Settings builders: `BuildSettingsView` (3479), `BuildAppUpdateCard` (3623), `BuildToolCard` (3737), `BuildSettingRow` (3854), `BuildLibrarySettingsCard` (3874) | — | **Split** — shared cards + advanced-only library card (§5) |
| Simple download builders: `BuildMissingToolsCard` (3945), `BuildLinkField` (4050), `BuildSavePathField` (4094), `BuildSimpleFormatToggle` (4140), `BuildProgressCard` (4157), `BuildDownloadButton` (4242) | — | **simple app** |

### 3.4 ViewModels (`VideoPiper/ViewModels/`)

| VM | Lines | Assignment |
|---|---|---|
| `MainViewModel.cs` | 711 | **Simple app** (owns simple download flow; also feeds the shared title-strip tool status today) |
| `LibraryViewModel.cs` + `LibraryViewModel.Queue.cs` + `LibraryQueueEntry.cs` | 1598+1045+221 | **Advanced app** |
| `CdBurnViewModel.cs` | 722 | **Advanced app** |
| `ShellViewModel.cs` | 145 | **Obsolete** — mode switching, settings toggle, theme toggle, queue-state mirror all move (theme → shared `ThemeService`/App, tools status → simple VM's own settings, queue icon → advanced app bar) |
| `SettingsViewModel.cs` | 625 | **Split**: tools/app-update/resolution/framerate/theme/save-path parts → shared (or duplicated per app); `DeleteFiles` (library root/delete mode) → advanced only |
| `RelayCommand.cs` | 64 | **Shared core** |

### 3.5 Models / Services / Converters

- `Models/`: `LibraryItem.cs` (advanced; has one `#if WINDOWS || HAS_UNO`
  `Microsoft.UI.Xaml.Visibility ProgressVisibility` property — UI coupling to
  isolate), `MediaEntry.cs` (simple download progress entries — shared),
  `DownloadProgress.cs` (shared).
- `Services/` split candidate list (see §4.3): the test project's Compile list
  (`tests/VideoPiper.Tests/VideoPiper.Tests.csproj` lines 17–40) is the current
  "pure core" inventory: Models/*, YtDlpJson, DownloadService, SearchService,
  StreamService, ThumbnailCache, LibraryStore, PreferencesService, SystemService,
  ToolUpdateService, SafeWorkingDirectory, UiErrors, CdBurnHelpers,
  CdBurnService, Contrast, LibraryDownloadService, FolderPickerService,
  CdBurnViewModel, LibraryViewModel(+Queue), LibraryQueueEntry,
  LibraryDownloadService, Log.cs.
- WinRT/UI coupling found in "core" files (must stay OUT of a plain `net10.0`
  library or be conditional):
  - `Services/FolderPickerService.cs` — `Windows.Storage.Pickers` +
    `App.MainWindowInstance` (already `#if WINDOWS`-guarded, but references `App`)
  - `ViewModels/CdBurnViewModel.cs`, `LibraryViewModel.cs`, `MainViewModel.cs`,
    `SettingsViewModel.cs`, `ShellViewModel.cs` — `App.MainWindowInstance`
    dispatcher + `App.SetTheme`
  - `Converters/BoolToVisibilityConverter.cs`, `StatusToBrushConverter.cs`,
    `StringToImageSourceConverter.cs`, `RowNameConverter.cs` — WinUI types
    (`IValueConverter`, `Visibility`, `ImageSource`) → belong to the UI lib, not core.

## 4. Proposed layout

```text
video-piper/
├── VideoPiper.sln
├── Directory.Build.props / .targets / .editorconfig   (unchanged, shared)
├── Directory.Packages.props                           (+ Uno C# Markup package versions)
├── global.json                                        (unchanged)
├── VideoPiper.Core/                  (NEW — shared logic library)
│   ├── VideoPiper.Core.csproj         net10.0; net10.0-windows10.0.26100 (optional 2nd TFM)
│   ├── Models/        (LibraryItem.cs*, MediaEntry.cs, DownloadProgress.cs)
│   ├── Services/      (pure subset, §4.3)
│   ├── ViewModels/    (RelayCommand.cs; *ViewModels stay in apps or Core-Windows TFM)
│   └── Converters/    (none — WinUI converters live in the UI package)
├── VideoPiper.UI/                     (NEW — shared UI kit library)
│   ├── VideoPiper.UI.csproj           net10.0-windows10.0.26100 (+ net10.0 Skia); CSharpMarkup
│   ├── VpTokens (App.xaml resource dictionary → ResourceDictionary .xaml or code)
│   ├── VpColors.cs, WithTip, BrushFromResource, ThemeService
│   ├── Converters/ (BoolToVisibility, StatusToBrush, StringToImageSource, RowName)
│   └── Shared cards: BuildSettingRow, BuildToolCard, BuildAppUpdateCard,
│       BuildMissingToolsCard, BuildErrorCard(simple), BuildSavePathField…
│       (code-built via C# Markup → they compile in the UI lib, no XAML app coupling)
├── VideoPiper.Simple/                 (NEW app — the simple downloader)
│   ├── VideoPiper.Simple.csproj       Uno.Sdk; ApplicationId=com.videopiper.simple
│   ├── App.xaml(.cs), MainPage.cs (simple page only + settings page),
│   └── Assets/ (own icon/splash; can start as copies of current ones)
├── VideoPiper.Advanced/               (RENAMED current VideoPiper project)
│   ├── VideoPiper.Advanced.csproj     keeps ApplicationId com.videopiper.app (or new id, §7)
│   ├── App.xaml(.cs), MainPage.cs (shell + library + burn + settings full),
│   ├── PlayerPopOutWindow.cs, BuildPlayer…, Burn/Library views
└── tests/VideoPiper.Tests/            (Compile paths repoint to VideoPiper.Core/)
```

Naming note: the repo folder stays `video-piper/`; solution keeps its name. The
*simple app's* project/folder name is `VideoPiper.Simple` (suggested); final product
naming is §7.

### 4.1 Can UI code live in a library? (Uno class-library constraints)

Yes, with one rule: **Uno C# Markup + WinUI types compile fine in a library** as
long as the library carries the same `UnoFeatures` (`CSharpMarkup; SkiaRenderer`)
and TFMs as the apps, and the app project is the Uno.Sdk *application*. The
current repo already proves the pattern at app level; Uno's class-library support
is the documented alternative to `UnoSingleProject` for shared UI code. Practical
consequences for this repo:

- `VideoPiper.UI` must NOT be an Uno.Sdk *app* project (no `UnoSingleProject`, no
  `OutputType=Exe`); it is a plain `Microsoft.NET.Sdk` library **with** the Uno
  package references that `Uno.Sdk` would normally inject implicitly. Because the
  repo uses `Uno.Sdk` (implicit package injection), the simplest low-risk route is
  to keep `VideoPiper.UI` on `Uno.Sdk` with `UnoSingleProject=false`-style
  settings — verify with a throwaway build in phase 2. If Uno.Sdk resists, the
  fallback is explicit `<PackageReference Include="Microsoft.UI.Xaml" …>` +
  `CSharpMarkup` package from `Directory.Packages.props` (Uno's implicit packages
  are documented at aka.platform.uno/using-uno-sdk).
- XAML `DataTemplates` in `App.xaml` **cannot** move to a library as app resources
  without work: a library can ship a `ResourceDictionary` merged into the app's
  `Application.Resources`, but the row-menu DynamicResource commands
  (`VpRow*Command`, registered in `App.OnLaunched`) are app-specific. All five
  templates are advanced-only, so **they stay in the Advanced app's App.xaml** —
  zero duplication for them (§4.4 sizes the duplication).
- `App.MainWindowInstance`/`PostToUiThread`/`SetTheme` are referenced from VMs and
  services. Move them to a **`VideoPiper.Core`-internal static `UiHost` hook**
  (set by each app's `App`), or keep them per-app in each `App.xaml.cs` (they are
  ~30 lines each; duplication is cheaper than indirection here — see §4.4).

### 4.2 Shared library split decision (Core vs UI vs per-app)

| Concern | Home | Rationale |
|---|---|---|
| Download/search/stream/library/burn logic, JSON, prefs, tools | `VideoPiper.Core` (`net10.0`) | Already test-compiled standalone; no WinUI refs except the two flagged files |
| `LibraryItem` WinUI `ProgressVisibility` | keep, but move the property behind `#if WINDOWS \|\| HAS_UNO` (already) and compile Core with the WinUI TFM **or** strip the property into an app extension | Prefer: keep Core pure `net10.0`; move `ProgressVisibility` to an Advanced-app partial/extension |
| `FolderPickerService` (WinRT + `App` reference) | `VideoPiper.UI` (Windows TFM) or app-side | It is UI plumbing, not core logic |
| Converters, Vp tokens, `VpColors`, `WithTip`, `BrushFromResource`, shared cards | `VideoPiper.UI` | WinUI types; both apps need them |
| `MainViewModel` (simple flow), simple-page builders | `VideoPiper.Simple` app | Only consumer |
| `LibraryViewModel*`, `CdBurnViewModel`, player, burn, nav rail, title strip | `VideoPiper.Advanced` app | Only consumer |
| `SettingsViewModel` | split: tools/app-update/quality/theme/save-path core → shared; `DeleteFiles`/library-root → Advanced | §5 |
| `ShellViewModel` | **deleted** | Mode switching is gone; theme → shared service; remaining responsibilities have single-app homes |

`VideoPiper.Core` TFM decision: **`net10.0` single TFM**. Everything currently in
the test Compile list compiles there today except `FolderPickerService` (moves to
UI/app). The two WinRT-touching VMs stay in the apps. This keeps Core buildable
on all three OSes (the repo's Skia desktop target promise) and keeps the test
project's existing pure-core compile list working with a path swap.

### 4.3 Exact file moves (implementation checklist)

To `VideoPiper.Core/`:
`Models/{DownloadProgress,MediaEntry}.cs`;
`Services/{YtDlpJson,DownloadService,SearchService,StreamService,ThumbnailCache,LibraryStore,PreferencesService,SystemService,ToolUpdateService,SafeWorkingDirectory,UiErrors,CdBurnHelpers,CdBurnService,Contrast,LibraryDownloadService}.cs`;
`ViewModels/RelayCommand.cs`; `Log.cs` (or keep per-app; it is 1 file, either way).
`Models/LibraryItem.cs` → Core **minus** the `ProgressVisibility` property (or keep
whole file in Core only if Core takes the WinUI TFM; recommend the former).
`Services/FolderPickerService.cs` → **not** Core (WinRT + App coupling); to
`VideoPiper.UI` or duplicated per app behind an `IPickerHost` seam.

To `VideoPiper.UI/`: `VpColors.cs`, the four converters, `App.xaml`'s token block
(as a `ResourceDictionary` merged by both apps, or a static-code token builder —
prefer code given the C# Markup style), `WithTip`, `BrushFromResource`, shared
settings/card builders.

Stay in `VideoPiper.Advanced/`: everything else currently in MainPage (library,
burn, player, pop-out, rail, title strip, five DataTemplates), LibraryViewModel*,
CdBurnViewModel, ShellViewModel-derived leftovers (delete), `PlayerPopOutWindow`.

`VideoPiper.Simple/`: `MainViewModel`, simple-page builders
(`BuildSimpleView` sans switch button, `BuildErrorCard`, `BuildMissingToolsCard`,
`BuildLinkField`, `BuildSavePathField`, `BuildSimpleFormatToggle`,
`BuildProgressCard`, `BuildDownloadButton`), a settings page (§5), its own `App`.

### 4.4 App.xaml / templates duplication sizing

- Token block: ~60 lines of XAML (+ ~40 lines of light-theme overrides in
  `App.ApplyTheme`/`App.xaml.cs`). Options: (a) merge a shared
  `ResourceDictionary` from `VideoPiper.UI` into both apps' `Application.Resources`
  — single source, recommended; (b) copy per app — 100 lines duplicated, zero
  machinery. Recommend (a) *if* the UI-lib XAML merge builds cleanly in phase 2;
  otherwise (b) is acceptable and explicitly sanctioned.
- DataTemplates: 5 templates, all advanced-only → **no duplication**. The simple
  app ships no DataTemplates.
- Converters: registered in App.xaml by key; shared converters come from the UI
  lib's resource dictionary (option a) or are copied into each App.xaml (option b).

### 4.5 Solution & project changes (build-system audit, folded in)

From the build-system audit (grep-verified line references):

- **`video-piper/VideoPiper.sln`** — two entries today (`VideoPiper` at `:6`,
  `VideoPiper.Tests` at `:20`). Add both app projects + the library project(s),
  each with a new GUID and a `ProjectConfigurationPlatforms` block (pattern at
  `:40-109`). `vpp build` builds the whole .sln (`tools/vpp/vpp/cli.py:96`), so
  the CLI needs no change to build all projects at once.
- **Per-app csproj differentiation** (duplicate `VideoPiper.csproj` per app, no
  `AssemblyName`/`RootNamespace` set today → exe name = project-file basename):
  - Identical in both apps: conditional TFMs (`net10.0-windows10.0.26100` on
    Windows / `net10.0` Skia elsewhere, csproj `:10-11`), `OutputType=Exe` +
    `UnoSingleProject=true` (`:18-19`), `UnoFeatures` (`CSharpMarkup; SkiaRenderer;
    Hosting`, `:45-49`), and the **Velopack `PackageReference` (Windows TFM
    only, `:57`) — both apps need it**, each auto-updating from its own feed.
  - **Must differ per app**: `ApplicationTitle`/`ApplicationId` (`:22-24`;
    advanced keeps `com.videopiper.app`, simple gets a new id, §7/§8);
    `Company/Product/AssemblyTitle/FileVersion(3.3.2.0)/ApplicationDisplayVersion`
    (`:13-16,26-27`) duplicated (values may stay equal); icon/splash paths
    (`:37-39`, relative `Assets/Icons/icon.png` …) — each app project needs its
    own copy or a linked shared asset.
  - No publish settings exist in the csproj (no single-file/trim);
    self-contained/win-x64 come from the CLI invocations — unchanged.
- **Shared library project**: `OutputType=Library` (default), **no `UnoFeatures`
  needed unless the moved code uses XAML/`Microsoft.UI.Xaml` types** — in that
  case it carries the Uno/WinUI reference per TFM (the §4.1 decision). TFM
  conditioning must mirror csproj `:10-11` if moved code has `#if WINDOWS` parts
  (`StreamService`, `CdBurn…`). A plain `net10.0` library is referenceable from
  the `net10.0-windows…` apps, but then its Windows-only code can never compile
  in — flag when assigning files (this is why `FolderPickerService`/WinUI
  converters stay out of Core, §4.2).
- **`tools/vpp` CLI**: `find_project_root`/`default_tfm` and `cmd_build`
  unchanged (build the .sln). `cmd_run` (`cli.py:102-109`) hardcodes
  `--project VideoPiper/VideoPiper.csproj` (`:106`) → add `--app {simple,advanced}`.
  `cmd_publish` (`:112-129`) same hardcode (`:117`) + one shared output dir
  `root/publish` (`:114`) → add `--app`, default output per-app
  (`publish-<app>`, aligned with §8). `cmd_installer` (`:132-169`) delegates to
  `build_installer.py` → `--app` passthrough. Parser additions at `:289-320`.
  Version `3.3.2` is duplicated in four places today (csproj `:16,26`,
  `build_installer.py:81`, `install.py:24`, `cli.py:313`) → eight after the
  split unless centralised.
- **`tools/smoke-launch.ps1`**: default exe (`:37`) hardcodes project dir, TFM
  dir and exe name; fallback build (`:64-66`) hardcodes the csproj. Add an
  `-App` parameter (default = advanced, preserving today's behaviour) deriving
  the exe path segment and fallback-build csproj; the `-Exe` override (`:37`)
  and filename-based process tracking (`:78`) are already generic. CI must
  smoke-launch **both** apps.
- **Tests csproj**: every production file is `<Compile Include>`d from
  `..\..\VideoPiper\…` (22 includes, `:17-40`). Repoint each at
  `..\..\VideoPiper.Core\…` for files that move there — or, since Core targets
  `net10.0`, replace the whole block with a single `ProjectReference` and delete
  the includes. Flag: `FolderPickerService.cs` references `App.MainWindowInstance`
  (app-project code), so if it stays app-side it leaves the test compile set or
  needs its app dependency behind a hook.
- **READMEs/docs**: root `README.md:42-49` (build/run/publish) and `:56-84`
  (installer outputs), `video-piper/README.md:41-42` (tree), `:97-113`
  (build/run/publish), `:122` (package) reference the single
  `VideoPiper/VideoPiper.csproj` + `VideoPiper.exe` → rewrite per app (two
  run/publish invocations, two Setup/ZIP artifact sets). `tools/vpp/README.md:24-29,39-41`
  command table gains `--app`. `AGENTS.md` §4 (`:148-183`) + §2/§5.2 notes
  (`:111-117`, `:262-266`) updated for the three-project layout.

## 5. Settings in the Simple app

Scope (all currently exist in `BuildSettingsView` / `SettingsViewModel`):

| Setting | Simple app | Advanced app | Notes |
|---|---|---|---|
| Save path (`Spara till`) | ✅ | ✅ (download folder) | `PreferencesService.SavePath` |
| Default format MP3/MP4 | ✅ | ✅ | global toggle |
| Max resolution / min framerate | ✅ | ✅ | shared quality prefs |
| Theme (dark/light) | ✅ | ✅ | shared `Theme` pref |
| Tool versions + "Kontrollera uppdatering"/"Uppdatera" (yt-dlp/ffmpeg) | ✅ | ✅ | `ToolSettingsModel` + `IToolUpdateService` |
| App update card | ✅ (own exe) | ✅ (own exe) | `IAppUpdateService` per app id (§8) |
| Window size restore | ✅ | ✅ | `WindowWidth/Height` — **per-app keys needed** (§6) |
| Library root + delete mode (`Bibliotek` card: Ta bort filer…/Behåll filer) | ❌ | ✅ | library concept; `DeleteFiles` pref advanced-only |

The simple settings page is the same `BuildSettingRow`/`BuildToolCard`/
`BuildAppUpdateCard` building blocks (shared from `VideoPiper.UI`) minus the
library card. The simple app's settings entry point: a gear button on the simple
page (the simple page currently has **no** chrome at all — the old shell's title
strip is gone; the gear is the only affordance besides the download controls).

## 6. Persistence: shared preferences file (decision + rules)

**Decision: both apps keep reading/writing the SAME file —
`%APPDATA%\VideoPiper\preferences.json` — through the shared `PreferencesService`.**
Justification: the shared keys (format, theme, quality, save path, tool prefs) are
semantically shared; a second file would duplicate state and drift.

Required changes to make sharing safe:

1. **Per-app window size keys.** `WindowWidth/WindowHeight` must become
   `SimpleWindowWidth/…` + `AdvancedWindowWidth/…` (or `WindowSizes` sub-object),
   because the two apps have different natural sizes and must not fight over one
   pair. The `Prefs` record gains the new keys; old keys migrate on first read
   (treat legacy `WindowWidth/Height` as the advanced app's).
2. **`Mode`/`AppMode` key: delete.** Neither app reads it anymore. Old files keep
   the stale key harmlessly (JSON deserializer ignores unknowns; the `Prefs`
   record can drop the field). No migration needed.
3. **Concurrent-write rule.** `PreferencesService` currently rewrites the whole
   file on every set (`Load()` → mutate → `WriteAllText`). With two apps open this
   can lose an update (last writer wins, no lock). Minimum acceptable fix: write
   via temp file + `File.Replace` (atomic) and re-read-merge on each write;
   stronger fix: a named `Mutex` around read-modify-write. Document as a known
   limitation until fixed; both apps open simultaneously is a supported scenario
   (they are separate products), so the atomic+mutex fix is in scope for the
   implementation phase.
4. **Shared data dirs stay shared**: `thumbs/` (ThumbnailCache), `Tools/`
   (yt-dlp/ffmpeg — see §8), `LibraryRoot` path (advanced only).

`LibraryRoot` remains in the shared file but only the advanced app reads it.


### Window sizes per mode

Per-app window size, no cross-app interaction (the apps are separate products —
there is no mode-switch resize to spec):

- Each app persists its **own** size key in the shared `preferences.json`
  (§6.1): simple → `SimpleWindowWidth/Height`, advanced →
  `AdvancedWindowWidth/Height`. Legacy `WindowWidth/Height` migrates to the
  advanced keys on first read.
- Defaults: **simple 600×640** (compact one-off downloader), **advanced
  1060×740** (the current `App.xaml.cs` default).
- Restore/save mechanics unchanged per app: restore at launch, save on
  `AppWindow.Closing` (`App.xaml.cs:225-245`). The persisted size at audit time
  was 1565×1119 (Library-mode window) — that becomes the advanced app's
  restored size via the legacy-key migration.

## 7. Branding, icons, installers, window titles

Two exes must be distinguishable in every surface:

| Surface | Simple app | Advanced app | Recommendation |
|---|---|---|---|
| Product/exe name | `Video Piper` (simple exe: `VideoPiperSimple.exe` or keep `VideoPiper.exe` under its own install dir) | `VideoPiper.exe` (unchanged) | **Keep `VideoPiper.exe` for advanced** (existing installs/shortcuts/RELEASES keep working); simple gets a distinct exe name |
| Window title (`MainWindow.Title`, currently `"Video Piper"` at `App.xaml.cs:171`) | `"Video Piper"` | `"Video Piper"` — indistinguishable is bad | Simple: `"Video Piper"`; Advanced: `"Video Piper"` is fine *only if* icons/shortcuts differ; otherwise title them `"Video Piper"` / `"Video Piper Avancerat"`. **Open decision** — recommend distinct titles to avoid user confusion when both are open |
| `ApplicationId` | new, e.g. `com.videopiper.simple` | `com.videopiper.app` (unchanged) | distinct ids required for coexistence (§8) |
| Icons | own icon set (start from current `Assets/Icons/icon.png` with a variant) | current icon | distinct glyph so taskbar/start menu tell them apart |
| Start-menu/desktop shortcuts | own, named per exe | current | Velopack creates these per package (§8) |
| `Company/Product/AssemblyTitle/FileVersion` (SmartScreen) | same company, distinct product | unchanged | set per csproj |

## 8. Installers: ONE per app (user decision) — concrete parameterization

Each app gets its **own Velopack package + installer build** (two Setup exes,
two update feeds). The build-system audit's recommendation: **the Advanced app
keeps the existing identity** (`VideoPiper` project/exe/packId) so current
installs update in place; Simple gets a new identity. Everything below flags a
hardcoded `VideoPiper` (line refs grep-verified by the audit).

### 8.1 `installer/build_installer.py` — per-app config

- Module constants `APP_NAME`, `APP_VERSION`, `APP_EXE="VideoPiper.exe"` (`:82`),
  `ZIP_BASENAME` (`:80-84`) become a per-app config — an `APPS` dict, e.g.
  `advanced → {csproj, exe: "VideoPiper.exe", pack_id: "VideoPiper", zip:
  "VideoPiper", channel: "win"}`, `simple → {…, exe: "VideoPiperSimple.exe",
  pack_id: "VideoPiperSimple", zip: "VideoPiperSimple", channel: "win-simple"}`
  — selected by a new **`--app {simple,advanced,all}`** flag (default `all`).
- Parameterise:
  - `dotnet_publish` (`:167-179`, hardcodes `video-piper/VideoPiper/VideoPiper.csproj`
    at `:169`);
  - `ensure_published` (`:182-203`) — the freshness check (`:190-192`) must scan
    **app sources + shared-library sources**, or a library-only change ships a
    stale bundle. Publish dirs must be **per-app** (`video-piper/publish-simple`,
    `video-piper/publish-advanced`) instead of the single `video-piper/publish`
    (`:427`), or the two apps' freshness/signing steps clobber each other;
  - `build_portable_zip` (`:285-321`) — zip name from `ZIP_BASENAME`, embedded
    README from `APP_EXE`/`APP_NAME` — all per app;
  - `build_velopack_release` (`:324-345`) — artifact list built from
    `VELOPACK_APP_ID`; per packId/channel;
  - signing (`:457`, `:470`) — sign each app's own exe/Setup exe (the loop is
    already list-based; feed it per-app paths);
  - `--upload` (`:474-476`) — upload each app's output **separately** (feed rule
    below), not one shared `installer/output` dir (`:428`); use **per-app output
    subdirs `installer/output/<app>/`**.
- **Feed/channel rule:** the two apps must not share `releases.win.json` in one
  GitHub release. Advanced keeps channel `win` (feed
  `…/releases/download/win/`, matching today's `AppUpdateService.FeedUrl`);
  Simple uses its own channel (`win-simple`) and its own GitHub release.

### 8.2 `installer/velopack.py`

- `APP_ID`, `MAIN_EXE`, `APP_NAME` constants (`:39-42`) → `build_velopack()`
  parameters (`pack_id`, `main_exe`, `pack_title`, `:90-140`); the standalone
  CLI (`:217-249`) gains `--pack-id`/`--main-exe` flags.
- Note `:150-157`: the fallback `*Setup.exe` glob picks *any* Setup exe in a
  shared output dir — the per-app output dirs (§8.1) make this safe again.

### 8.3 `installer/install.py` (portable-ZIP manual installer)

Hardcoded single-app assumptions to handle: `APP_EXE` (`:19`), install dir
`%LocalAppData%\Programs\<APP_NAME>` (`:67`), shortcut filenames
`<APP_NAME>.lnk` (`:76`,`:85`), and the single HKCU uninstall key
`…\Uninstall\VideoPiper` (`:21`). Because the *same* `install.py` is copied into
both ZIPs (`build_installer.py:307,317`), either bake the constants per ZIP at
build time, or (less fragile, **recommended**) make `install.py` **detect**
which known exe is in the source dir (`find_source_dir`, `:88-101`) and derive
name/key/shortcuts from it. `is_app_running`/`kill_running_app` (`:177-191`)
key off the exe name — per-app derivation means uninstalling one app never
kills the other.

### 8.4 Shared-data preservation on uninstall (must hold for both install paths)

Both apps keep the shared data dir name `VideoPiper` under `%APPDATA%`
(`PreferencesService.cs:49-50` → `preferences.json`; `SystemService.cs:47` →
`Tools/` with yt-dlp/ffmpeg). This is outside every install dir (Velopack:
`%LocalAppData%\<packId>`; portable: `%LocalAppData%\Programs\…`), and neither
uninstaller touches it: Velopack removes only its own pack's install dir /
shortcut / registry entry, and `install.py`'s uninstall (`:306-384`) deletes
only `target_dir` + its shortcuts + its own reg key (its closing message at
`:381` already promises user files survive). Spec: do **not** rename the
`%APPDATA%\VideoPiper` folder per app, and give each app its own Velopack
`packId` (hence its own `%LocalAppData%\<packId>`, Start-Menu shortcut from
`packTitle`, and uninstall entry) so removing one app leaves the other's
install and the shared prefs/tools intact. The build script must never add
`%APPDATA%` cleanup to either uninstall path.

### 8.5 Runtime pack identity (flag for the code-move workstream)

`AppUpdateService.AppId` (`:59`, comment "must match the installer") and
`FeedUrl` (`:71`) are constants in shared code — each app must supply its own
packId/feed (e.g. set from the app project at startup). Build scripts alone
cannot fix a mismatched feed URL.

### 8.6 Legacy MSI (`--msi`)

`installer/msi/VideoPiper.wixproj:28,40` and `VideoPiper_main.wxs:46`,
`build_msi.ps1:85` all hardcode `VideoPiper` (exe, output name, default
`publish` dir). Either parameterise per app or drop the MSI path in the split —
decide explicitly; it is not free. **Recommendation (open decision):**
Velopack-only for both apps (MSI is legacy 1.1.0–3.3.0 era artifacts) unless
machine-wide installs are wanted.

### 8.7 Signing

`VPP_SIGN_PFX*` flow signs each exe; both apps' Setup exes get signed in their
own build (per-app paths through the existing list-based signing loop).

### 8.8 Hardcoded-name checklist (grep-verified by the audit)

- `VideoPiper.exe`: `installer/build_installer.py:82`, `installer/velopack.py:41`,
  `installer/install.py:19`, `tools/smoke-launch.ps1:37`,
  `installer/msi/VideoPiper_main.wxs:46`.
- `VideoPiper/VideoPiper.csproj`: `installer/build_installer.py:169`,
  `installer/install.py:446`, `tools/vpp/vpp/cli.py:106,117`,
  `tools/smoke-launch.ps1:66`.
- PackId `VideoPiper`: `installer/velopack.py:40`, `AppUpdateService.cs:59`.
- Shared dirs: `video-piper/publish` (`build_installer.py:427`,
  `install.py:445`), `installer/output` (`build_installer.py:428`).
- Version `3.3.2`: csproj `:16,26`, `build_installer.py:81`, `install.py:24`,
  `cli.py:313` (→ eight places after the split unless centralised).

## 9. Phased migration (tree builds at every step)

Order chosen so `dotnet build` stays green after each phase; effort is rough
S/M/L.

| Phase | What | Effort | Build state after |
|---|---|---|---|
| 0. Prep | Identify the user's "warning" (reproduce old behavior or ask); decide §7 titles/ids; decide MSI vs Velopack-only | S | unchanged |
| 1. Extract Core | Create `VideoPiper.Core` (`net10.0`), move pure files (§4.3), repoint `VideoPiper.Tests` Compile includes to it, keep old `VideoPiper.csproj` compiling via `<Compile Include="..\VideoPiper.Core\**">` links or direct ProjectReference | M | green (one app, tests green) |
| 2. Extract UI lib | Create `VideoPiper.UI`; move tokens/converters/helpers/shared cards; both apps (still one project at this point) reference it; resolve Uno class-lib build question (§4.1) | M | green |
| 3. Split app projects | Rename current project → `VideoPiper.Advanced` (new csproj id); create `VideoPiper.Simple` project (Uno.Sdk, `com.videopiper.simple`, own App + MainPage + settings subset); move `MainViewModel` + simple builders into it; wire DI registration per app | L | green (two apps build) |
| 4. Delete mode machinery | Delete `ShellViewModel`, `SyncSimpleChrome`, rail "Snabb", `BuildSimpleModeSwitch`, `AppMode`/`Mode` pref, cross-app switch code; simple app gets its own settings gear; advanced keeps everything else | M | green |
| 5. Persistence hardening | Per-app window-size keys (+ legacy migration); atomic+mutex prefs write; verify `Tools/` stays shared (already `%APPDATA%\VideoPiper\Tools`); delete `Mode` key handling | M | green |
| 6. Installers | Parameterize `build_installer.py` per app (APPS dict + `--app`, two packs/ids/channels, per-app publish + output dirs); `velopack.py` params; `install.py` exe-detection; icons; shortcuts; shared-data rule verification; centralise the version string (8 spots → 1) | M | installers produced |
| 7. Verify + docs | Acceptance below; update AGENTS.md/READMEs | S | — |

Risks:

- **Uno class-library build** (§4.1) is the biggest unknown; phase 2 starts with a
  throwaway lib to de-risk. Fallback: duplicate the ~100-line token block per app
  and keep converters/helpers as shared *code* (C# Markup) only.
- **`App.MainWindowInstance` coupling** in 5 VM files: mechanical (inject a
  dispatcher hook), but touches the VMs the tests compile — keep the hook
  `static`-settable from each App so tests keep working.
- **Velopack dual-pack**: two packages from one repo need distinct
  `PackageId`s/`RELEASES` paths; the build script's freshness logic
  (`ensure_published` comparing sources vs exe) must run per app.
- **Shared `Tools/` move**: if tools currently live exe-relative, moving them
  breaks in-flight downloads; do the move in phase 5 with a copy+verify step.

## 10. Acceptance checklist

- [ ] `dotnet build video-piper/VideoPiper.sln` green (all projects, both TFMs on Windows).
- [ ] `dotnet test` green with Core-repointed Compile list.
- [ ] Simple app: fresh launch shows ONLY the simple UI (no rail, no title strip,
      no library content); settings page reachable; download flow works end-to-end
      (MP3 + MP4); window size restored per-app.
- [ ] Advanced app: fresh launch shows the full current UI (library, search,
      player dock, burn, settings); no simple-mode leftovers.
- [ ] Both apps launched simultaneously: no prefs corruption (atomic write),
      tools shared without re-download, window sizes independent.
- [ ] Uninstall simple app → advanced app still runs (tools + prefs intact);
      reverse likewise.
- [ ] The user's original "warning" is confirmed gone (or its true cause
      identified and fixed — see §1 open question).
- [ ] Screenshots: simple launch, advanced launch, simple settings, advanced
      settings, both apps side by side.

## 11. Known limitations / open decisions

1. **The warning** (§1) — unidentified; must be captured before phase 0 closes.
2. Window titles per app (§7) — recommend distinct; user to confirm.
3. MSI vs Velopack-only (§8) — recommend Velopack-only.
4. `Tools/` location (§8) — must be verified and likely moved to shared dir.
5. Prefs concurrent-write hardening (phase 5) is a prerequisite for "both apps
   open at once" being a *supported* scenario, not just tolerated.
6. Skia desktop target (`net10.0`): the split must keep both apps' non-Windows
   TFM building (Uno.Sdk feature parity per project).

## 12. Decision log

- **Why the single-app mode switch was abandoned** (implemented as issue #91,
  then superseded): the user wants *physically separate applications* ("I always
  get a warning" — warning identity unresolved, §1). The switch design also
  carried real complexity: chrome isolation had to be code-driven
  (`SyncSimpleChrome` zeroes root grid tracks because collapsing children leaves
  empty gutters), the simple view needed its own "Avancerat läge" escape hatch,
  and settings/accelerators had to no-op per mode. Two apps delete all of that.
- **Why chrome is fully hidden in simple mode** (old design, kept as history):
  partial hiding left visible gutters and half-chrome; the user's bar is
  "completely different UI", so the rail + title strip are collapsed AND their
  root grid track definitions zeroed (`SyncSimpleChrome`, MainPage.cs:319).
- **Why tracks are zeroed, not just children collapsed**: WinUI grid tracks keep
  their size when only children collapse → empty 88px/48px gutters remain.
- **Direct-command assignment for the switch button**: the simple view's
  DataContext is `MainViewModel`, so a cross-VM `.Binding` to the shell would
  silently resolve to null (AGENTS.md gotcha); the button assigned
  `new RelayCommand(() => shell.SetMode(...))` directly (MainPage.cs:1069).
  Obsolete after the split, kept here as the reason the pattern exists.
- **MainPage.cs:133 startup-crash root cause (regression note)**: the ctor read
  `root.RowDefinitions[0]` via `this.Content` before assigning `.Content(root)`;
  reading `Content` before assignment returned null → `NullReferenceException`
  at startup (0xC000027b crash dialog). Fixed by capturing `_rootTitleRow` from
  the local `root` variable (MainPage.cs:133). If the user's "warning" turns out
  to be this dialog, it is already fixed; if it persists in the split apps, it is
  a different cause.
- **Shared preferences.json over per-app files** (§6): shared semantics for
  format/theme/quality/save-path; per-app keys only where sizes collide
  (window size); atomic+mutex write required for concurrent use.
- **One installer per app** (user decision, §8): independent update streams and
  uninstall; shared data (prefs, tools) must survive either uninstall.
