# AGENTS.md - Video-Piper Developer & Agent Guide

Welcome to the **Video-Piper** repository. This document provides essential project context, architectural guidelines, conventions, and operational workflows for AI agents and human contributors working on this codebase.

---

## 1. Project Overview

**Video-Piper** is a pair of cross-platform desktop applications sharing a common core for downloading YouTube videos and audio, built with **C#**, **.NET 10**, and **Uno Platform** (native WinUI 3 / WinAppSDK on Windows; Skia-rendered desktop on Linux and macOS):

- **Video Piper** (`video-piper/VideoPiper/`, `VideoPiper.exe`) — the full app: managed library (`Bibliotek`), YouTube search + media page, HLS streaming, player dock/pop-out, Red Book audio CD burn, and full settings.
- **Video Piper Enkel** (`video-piper/VideoPiper.Simple/`, `VideoPiperSimple.exe`) — the compact one-off downloader: paste a link, pick MP3/MP4, download to a chosen folder, plus shared settings (tools, theme, quality, save path, app updates).
### Key Capabilities
- **Direct YouTube download**: Spawns `yt-dlp` subprocesses directly through `System.Diagnostics.Process` with real-time progress parsing from stdout/stderr. Audio → MP3; video → MP4 (bestvideo+bestaudio merged). The video format string is built by `DownloadService.BuildVideoFormat(maxHeight, minFps)` from the user's quality settings (default 1080p / 60 fps): it caps the height and, when a framerate floor is set, prefers `fps>=N` but always falls back to ≤height variants, so a 60 fps setting never breaks a 24/30 fps-only source.
- **MP3/MP4 format choice**: A global toggle selects the output format in both modes (persisted). In addition, **any individual library item can be re-downloaded as either MP3 or MP4 regardless of the global toggle** — the selected-item bar has MP3/MP4 buttons (`LibraryViewModel.DownloadSelectedAsAsync(kind)`) that queue the item with a per-job `kindOverride`, so the global toggle is never flipped.
- **One row per video, both formats**: `LibraryItem` tracks `AudioFilePath` and `VideoFilePath` independently (legacy `FilePath` + `Kind` are migrated on load, and `MigratePaths` scans the item folder for the sibling `[id]` file). A video can therefore be offline as MP3, MP4, or both; `KindLabel` shows "MP3 · MP4", `PreferredKind` remembers the last played format, and deleting an item removes both files. The queue is keyed by `id|kind`, so the two formats can be queued together.
- **Streaming / offline-first playback (Windows)**: `StreamService` resolves the selected streams with yt-dlp (`-g`, `BuildStreamFormat` prefers H.264/AAC within the quality settings), feeds them to ffmpeg as HLS in a temp folder, and serves the growing playlist/segments over a loopback `TcpListener`. `PlayerSourceUri` is the local file when it exists, otherwise the HLS URL. The dock shows an **Offline/Strömmar** badge, a loading overlay, a retry panel, and MP3/MP4 format buttons that stream the missing format instead of requiring a download first. The relay is stopped and its temp folder removed when the player closes/changes.
- **Separate searches**: the row-0 box is the YouTube search only (`SearchQuery`): typing updates the box and invalidates previous YouTube results, Sök/Enter runs the search. The downloaded library has its own instant filter in the collection header («Sök i biblioteket...», `LocalSearchQuery` → `FilteredItems`, offline, title/uploader/playlist/id, section-scoped); neither search touches the other's state. Search results carry a thumbnail URL (`i.ytimg.com`), and downloaded items cache it via `ThumbnailCache` under the app data folder for offline rows.
- **MP3 reuse for MP4**: When an item already has a downloaded MP3 and the user asks for the MP4 edition (per-item MP4 button), the library runner downloads **only the video stream** (`DownloadService.BuildVideoOnlyFormat` — `bestvideo[height<=N]` branches, no audio, no combined-stream fallback) and merges the existing MP3 into it with the app-managed ffmpeg (`LibraryDownloadService.MergeVideoWithMp3Async`): `ffmpeg -c:v copy` first (instant for h264/AV1 mp4 streams), falling back to a libx264 re-encode only when the codec can't be copied into MP4 (VP9); audio is transcoded MP3→AAC (`-b:a 192k -shortest`), the output is written to a `<stem>.merging.mp4` temp file and then moved to `<stem>.mp4` (same stem as the MP3). If no separate video stream exists (or the video-only download fails), it logs `"Endast-videodel finns inte …"` and falls back to the normal full video download (no merge). The MP3 is **kept** — deleting the item removes both files via the `[id]` marker.
- **Managed library**: Persistent index (`<root>/.videopiper/library.json`) tracking items across launches. Files are organized as `<root>/<Channel>/<Playlist>/`, resolved by `LibraryStore.ResolveTargetFolder`. Interrupted downloads are marked failed on next load.
- **Download queue**: Library downloads go through a single-worker queue (`ConcurrentQueue<QueueJob>` in `LibraryViewModel`) — playlists and repeated single downloads enqueue, the worker picks them up one at a time. Active-download feedback comes from the compact **progress card** (ring + percent + Avbryt) plus the app bar **queue icon** (badge = jobs still in flight). The full **queue panel** (per-job rows + live log) is **hidden by default** and toggled by that icon; it auto-closes when every job has finished (kept open while a row's log is being read). A single failure marks that item `Failed` and the queue continues; a cancel (Avbryt) stops the active job and drains the rest.
- **Retry failed items**: Failed items are collected in a dedicated **"Misslyckades"** sidebar section (with count badge) and can be re-queued from three places — the section's **Försök igen** CTA, the error-card **Försök igen** button (bulk, `RetryFailedCommand`), and a **Försök igen** button in the queue log panel (`RetryQueueEntryCommand`) after selecting a failed queue row.
- **Delete items**: The selected-item bar's **Ta bort** button deletes the selected item — in the default `DeleteFiles` mode it first shows a Swedish confirmation dialog naming the consequence (the file is removed from disk, it cannot be undone); `KeepFiles` mode never asks because the media survives. It always removes the index entry; whether the media on disk is removed depends on the **delete mode** setting (`PreferencesService.DeleteMode`): `DeleteFiles` (default) removes the file + any orphaned `.part`/fragment files (matched by the item's `[id]` output-template marker) via `LibraryStore.DeleteMediaFiles`, **and** deletes now-empty channel/playlist folders up to (never including) the library root via `LibraryStore.DeleteEmptyFolders`; `KeepFiles` removes only the index entry, leaving files on disk.
- **Player pop-out / fullscreen**: The docked player header has a **pop-out** button that opens the item in a standalone `PlayerPopOutWindow` (its own player + transport controls). The pop-out has a **fullscreen** toggle (`AppWindow.SetPresenter`) and a close button; closing it restores the docked player. While the pop-out is open, the docked `MediaPlayer` is **paused** (not just hidden) so only one pipeline plays; it resumes automatically on pop-out close if it was playing when the pop-out opened. Windows-only.
- **Simple-mode success actions**: After a one-off download the finished file path (parsed from yt-dlp's `[destination]` line via `DownloadService.ParseDestination`) is surfaced in a fixed-slot status line ("Nedladdning slutförd") plus a single accent **Öppna fil** button. **Öppna mapp** is always visible in the save-path row (never only after a download), and starting a new download resets the finished state automatically (no "Ladda ner en till" button).
- **YouTube-style library layout**: The Bibliotek view is a left sidebar (`BuildLibrarySidebar`) beside a **full-width main content area** (`BuildLibraryMainContent`). The main area's top holds the search row (search box + Sök/Ladda ner + the global MP3/MP4 toggle + Klistra in); below it, the **browse content is the hero** — the collection list (Alla filer / Ljudfiler / Videofiler / Misslyckades) or the search results, switched by `IsSearchActive`/`IsCollectionActive`. The player dock, selected-item bar, status cards and download queue are demoted to a bottom band under the browse area. Selecting a collection row loads it into the player.
- **No auto-play**: Selecting an item **loads it into the player without starting playback** (both players use `AutoPlay(false)`); "Spela" / the transport controls start it.
- **Missing-file prompt**: When the selected item is `Complete` but none of its files are on disk, the player area shows a **"Filen saknas på disk"** prompt with **Ladda ner** and **Strömma** actions (the docked player is cleared/hidden); when the re-download completes the item reloads into the player automatically. While a stream is loading/playing the prompt is hidden (`ShowMissingPrompt`).
- **Video quality settings**: A settings card lets the user pick a **maximum resolution** (480/720/1080/1440/2160, default 1080) and a **minimum framerate** (24/30/60, default 60) for new downloads; both are persisted and fed into `BuildVideoFormat` / `BuildVideoOnlyFormat`. The height cap is `height<=N`, i.e. **closest-available at-or-below**: if the preference is bigger than what the source offers, the largest available stream is used (e.g. a 1080p setting downloads 1440×1080 AV1, which is ≤1080 in height); the fps floor is only a preference — sources below the floor still download (verified live).
- **Library settings card**: The settings page's **Bibliotek** card holds the delete-mode toggle (Ta bort filer och tomma mappar / Behåll filer) plus the resolution and framerate combos (bound to `SettingsViewModel.DeleteFiles` / `ResolutionIndex` / `FramerateIndex`).
- **Sorting**: Library lists sort by Nyast först / Titel A–Ö / Längst först (collection header combo box, `LibraryViewModel.SortIndex`).
- **YouTube search + media page**: Search via yt-dlp's `youtubesearch` extractor — it runs only when the user presses **Sök** or **Enter** (typing only updates the YouTube box and invalidates previous YouTube results; the main area switches to the search section on Sök/Enter, never while typing). Results render as the **full-width main content**. Clicking a result row **never downloads** — it opens a **media page** (thumbnail, title, "Av {uploader} · {duration}", the full description fetched in the background via `SearchService.FetchDetailJsonAsync` → `YtDlpJson.GetDescription`). The page shows **MP3 offline / MP4 offline** badges for whichever formats exist, a primary **Spela** button (offline-first; streams when nothing is local), a **Strömma** button that forces online playback (e.g. only the MP3 is offline and you want the video), and per-format **Ladda ner ljud** / **Ladda ner video** buttons that disable only for the format already offline. Audio-only uploads (`HasVideo == false`) hide the video actions. The page is scrollable so long descriptions never hide the actions and updates itself as downloads complete.
- **Playlist support**: A playlist URL pre-fetches all entries (`--flat-playlist`) and downloads them sequentially, each with its own progress/status.
- **Folder picker**: Native `Windows.Storage.Pickers.FolderPicker` on Windows; on non-Windows targets the UI falls back to manual path entry / default Music folder.
- **App-managed tools**: The app downloads and manages its **own** yt-dlp and ffmpeg binaries (into its local `Tools/` directory) — system binaries are never used. Missing tools install automatically at first run; a **once-per-day background update check** compares the installed version with the latest GitHub release and updates in the background. A **settings page** (gear in the app bar → *Inställningar*) shows installed/latest version per tool with manual "Kontrollera uppdatering" / "Uppdatera" buttons.
- **Dark/Light theme toggle**: Built-in theme switching with persisted preference.
- **Remembered window size**: the app restores the last window size on launch and saves it on close (default 1060×740, Windows-only).
- **Swedish localization**: All user-facing strings in Swedish (e.g., *"YouTube Länk"*, *"Spara till"*, *"Ladda ner MP3"*).

---

## 2. Repository Structure

The application source code is in the `video-piper/` subfolder:

```text
Video-Piper/
├── AGENTS.md                  # This guide
├── Video Piper Icon.png       # Branding & Icon asset
├── app-icon.png               # App icon
├── app-splashscreen.png       # Splash screen asset
├── installer/
│   ├── build_installer.py # Python builder: publish + portable ZIP + Velopack installer (run with `uv run --no-project`)
│   ├── velopack.py       # Velopack packaging helper (vpk CLI wrapper: pack + optional GitHub upload)
│   ├── convert_icon.py    # PNG → multi-resolution .ico for the installer (run with `uv run --with Pillow`)
│   ├── install.py         # Portable-ZIP helper: Start menu / desktop shortcuts + Add/Remove registration
│   └── app.ico            # Installer icon (generated from app-icon.png; cached)
├── tools/
│   └── vpp/                   # `vpp` CLI — Python project manager (build/run/publish/installer)
│       ├── pyproject.toml     # Packaging + `vpp` console-script entry point
│       ├── README.md          # CLI usage docs
│       └── vpp/               # The package (stdlib-only, shells out to `dotnet`/`uv`)
│           ├── __init__.py
│           └── cli.py         # argparse subcommands: build / run / publish / installer / doctor
└── video-piper/               # Main application root
    ├── Directory.Build.props      # Shared MSBuild properties (nullable, CPM)
    ├── Directory.Build.targets    # MSBuild targets (empty, extensible)
    ├── Directory.Packages.props   # Central package version management
    ├── global.json                # Uno.Sdk version pin
    ├── VideoPiper.sln             # Solution file
    ├── .gitignore                 # Git ignore rules
    ├── README.md                  # Project documentation
    ├── VideoPiper.Core/           # Shared pure-logic class library (net10.0)
    │   ├── VideoPiper.Core.csproj
    │   ├── Log.cs                 # Ambient logging facade (Log.For(typeof(T)) → MEL ILogger; NullLogger when unwired)
    │   ├── Models/                # DownloadProgress, MediaEntry, LibraryItem (with PostToUi hook)
    │   ├── Services/              # DownloadService, LibraryDownloadService, LibraryStore, YtDlpJson, SearchService, StreamService, ThumbnailCache, SystemService, ToolUpdateService, PreferencesService (atomic + cross-process mutex), SafeWorkingDirectory, UiErrors, CdBurnHelpers, Contrast, AppUpdateContracts, CdBurnContracts
    │   └── ViewModels/            # RelayCommand / ParameterizedRelayCommand, SettingsViewModel (showLibrarySettings flag)
    ├── VideoPiper.Shared/         # Shared WinUI / C# Markup source kit (imported via VideoPiper.Shared.targets)
    │   ├── VideoPiper.Shared.targets
    │   ├── VpColors.cs            # Fallback colors used by BrushFromResource
    │   ├── Converters/BoolToVisibilityConverter.cs
    │   ├── Services/              # AppUpdateService (per-app AppId/FeedUrl), FolderPickerService (Windows picker)
    │   └── Ui/                    # SharedSettingsUi (cards/rows/update banner), SharedThemeHelper (Vp* tokens, theme & per-app window size)
    ├── VideoPiper.Simple/         # Simple app ("Video Piper Enkel" → VideoPiperSimple.exe)
    │   ├── VideoPiper.Simple.csproj
    │   ├── App.xaml / App.xaml.cs # DI host, channel win-simple update config, 600×640 default window
    │   ├── MainPage.cs            # One-off download view + settings view (no library/player/rail)
    │   └── ViewModels/MainViewModel.cs
    ├── VideoPiper/                # Advanced app ("Video Piper" → VideoPiper.exe)
    │   ├── VideoPiper.csproj      # Uno Platform project file (CSharpMarkup; SkiaRenderer; Hosting)
    │   ├── App.xaml / App.xaml.cs # DI host, library/queue/search/burn DataTemplates, channel win, 1060×740 default
    │   ├── MainPage.cs            # Library/Search/Burn/Player/Settings views in Uno C# Markup
    │   ├── PlayerPopOutWindow.cs  # Windows-only pop-out player window (own player + fullscreen toggle)
    │   ├── Converters/            # RowNameConverter, StatusToBrushConverter, StringToImageSourceConverter
    │   ├── Services/CdBurnService.cs # Windows IMAPI2 + ffmpeg PCM Red Book audio CD burn
    │   └── ViewModels/            # LibraryViewModel (+ .Queue.cs), LibraryQueueEntry, CdBurnViewModel, ShellViewModel (nav/settings state)
    └── tests/VideoPiper.Tests/    # MSTest project: ProjectReference to VideoPiper.Core + direct Compile for app VMs/FolderPickerService
```

> `video-piper/tests/VideoPiper.Tests/` references `VideoPiper.Core` via `<ProjectReference>` and directly compiles the remaining app-side VMs (`CdBurnViewModel`, `LibraryViewModel`, `LibraryViewModel.Queue`, `LibraryQueueEntry`) plus `VideoPiper.Shared/Services/FolderPickerService.cs` (no-op stub on `net10.0`). `LibraryDualFormatTests.cs` covers the dual-path model, legacy index migration and `SyncWithDisk`. When adding pure-logic services to `VideoPiper.Core`, tests pick them up automatically.

> Note: the earlier Tauri/Deno scaffolding (`src-tauri/`, `dist/`, `node_modules/`, the root Deno-era `.vscode/`) has been removed from the repository. The solution is entirely the Uno/C# projects under `video-piper/` — if old frontend files reappear, they are leftovers, not part of the build.

---

## 3. Technology Stack & Tooling

| Component | Technology | Version / Details |
|:---|:---|:---|
| **UI Framework** | Uno Platform (WinUI 3 + C# Markup) | 6.6.x |
| **Runtime** | .NET | 10.0 |
| **Language** | C# | 13 |
| **Windows SDK** | WinAppSDK (WinUI 3 target) | 1.7.x |
| **Renderer** | Skia Renderer (`SkiaRenderer` UnoFeature) | cross-platform desktop |
| **Package Manager** | MSBuild Central Package Management | — |

---

## 4. Development Workflow & Commands

> **Important**: Always run commands inside the `video-piper/` directory.

### Prerequisites
- **.NET 10 SDK** — https://dotnet.microsoft.com/download
- **Windows**: Windows 10+ (version 2004+) for the native WinUI 3 target; **or Linux/macOS** with GTK 3 dev packages for the Skia desktop target (e.g., `dnf install gtk3-devel` on Fedora/Nobara)
- **yt-dlp & ffmpeg**: The app installs and manages its own copies (no system install required); see "App-managed tools" in Key Capabilities.
- **Python 3.9+**: needed for the `vpp` CLI (`tools/vpp/`) and the installer builder
- **[uv](https://docs.astral.sh/uv/)**: recommended — runs `installer/build_installer.py` without environment setup, and provides Pillow on demand for icon regeneration

### vpp CLI (recommended)

A small, dependency-free Python CLI (`tools/vpp/`) wraps the .NET workflow and
knows about Uno's conditional multi-targeting. It finds `VideoPiper.sln` from
anywhere in the repo and auto-selects the right target for your OS.

```bash
cd tools/vpp
uv tool install -e .     # or: python3 -m pip install -e .   (adds `vpp` to PATH)
```

| Task | Command (run from anywhere in the repo) |
|:---|:---|
| **Check prerequisites** (.NET SDK, yt-dlp, ffmpeg, uv, Velopack CLI) | `vpp doctor` |
| **Build (auto-selects target per OS)** | `vpp build` |
| **Full rebuild / clean first** | `vpp build --no-incremental` · `vpp build --clean` |
| **Run an app** | `vpp run --app advanced\|simple` (default `advanced`) |
| **Publish standalone exe** (win-x64, Release) | `vpp publish --app advanced\|simple\|all --self-contained` |
| **Build Installer & Packages** | `vpp installer --app simple\|advanced\|all` (runs `installer/build_installer.py` via `uv`; flags `--publish`, `--zip-only`, `--velopack-only`, `--msi`, `--upload`) |
| **Install via Python** | `python .\installer\install.py` (`--uninstall` to remove) |

Use `-c/--configuration` (default `Debug`) or `-f/--framework` to override. The
raw `dotnet` equivalents below remain available if you prefer not to install the CLI.

### Common Commands

| Task | Command (from `video-piper/`) |
|:---|:---|
| **Build (auto-selects target per OS)** | `dotnet build VideoPiper.sln` |
| **Build Windows target** (Windows host only) | `dotnet build -f net10.0-windows10.0.26100` |
| **Build Skia desktop target** (any OS) | `dotnet build -f net10.0` |
| **Run** | `dotnet run --project VideoPiper/VideoPiper.csproj` (or `VideoPiper.Simple/VideoPiper.Simple.csproj`) |
| **Publish Windows exe** | `dotnet publish VideoPiper/VideoPiper.csproj -f net10.0-windows10.0.26100 -c Release -r win-x64 --self-contained true -o ./publish` (or `VideoPiper.Simple` → `./publish-simple`) |
| **Build Installer & Packages** | `uv run --no-project ../installer/build_installer.py --app simple\|advanced\|all` (one Velopack installer + portable ZIP per app; `--zip-only` / `--velopack-only` / `--upload`) |
| **Install / Uninstall via Python** | `python ../installer/install.py` / `python ../installer/install.py --uninstall` (auto-detects `VideoPiper.exe` or `VideoPiperSimple.exe`) |
| **Launch smoke check** (Windows; one command that answers "does the app build and start" — builds the Release WinUI project when the exe is missing, then fails non-zero if the app exits within the liveness window — default 15 s after it appears — or never appears at all; on failure prints the exit code and the faulting module / exception code from the Application event log) | `powershell -NoProfile -ExecutionPolicy Bypass -File tools\smoke-launch.ps1 -App advanced\|simple` (from the repo root; defaults to `-App advanced` — pass `-Exe <path> [-WaitSeconds N]` to override) |

### Target Frameworks & Multi-Targeting

The project uses **conditional multi-targeting** in `VideoPiper/VideoPiper.csproj`:

| TFM | Renderer | Builds on |
|:---|:---|:---|
| `net10.0-windows10.0.26100` | WinUI 3 / WinAppSDK (native) | **Windows only** |
| `net10.0` | Skia Renderer | Windows, Linux, macOS |

- On a **Windows host**, only the WinAppSDK target is built (matching previous behavior).
- On **Linux/macOS hosts**, only the `net10.0` Skia desktop target is built. The WinAppSDK TFM is excluded because Uno cannot build it off-Windows (`UNOB0014`).
- Do **not** revert to a singular `<TargetFramework>` — use `<TargetFrameworks>` with the OS conditions shown in the csproj.
- Cross-compiling the WinAppSDK target from Linux via `-p:EnableWindowsTargeting=true` is not supported by Uno.WinUI (MSB4006) — Windows builds must run on a Windows host or `windows-latest` CI runner.

---

## 5. Architecture & Code Conventions

### 5.1 Backend Architecture — Native Process Management
Unlike the previous Deno Desktop version, this app has **no application/API HTTP server**. All functionality runs natively; the only loopback server is the transient HLS relay used by Windows streaming (it serves the current temp playlist/segments and stops when playback ends):

- **Simple-mode downloads**: `DownloadService.RunAsync(url, savePath, MediaKind, …)` spawns `yt-dlp` via `System.Diagnostics.Process` with stdout/stderr piped for real-time progress parsing. Audio uses `-x --audio-format mp3`; video uses `DownloadService.BuildVideoFormat(PreferencesService.GetMaxHeight(), PreferencesService.GetMinFps())` merged to MP4 (capped at the user's max resolution; when a min framerate is set it prefers `fps>=N` but always falls back to ≤height variants). Progress is reported through an `Action<DownloadProgress>` callback; the finished file path comes from yt-dlp's `[destination]` line (see `DownloadService.ParseDestination`).
- **Library downloads**: `LibraryDownloadService.FetchEntriesAsync()` pre-fetches metadata (one entry for a single video, all entries for a playlist via `--flat-playlist`). The **queue** lives in `LibraryViewModel`: entries are pushed onto a `ConcurrentQueue<QueueJob>` (`EnqueueEntries`) and a single worker task (`QueueWorkerAsync`) pops them and calls `LibraryDownloadService.DownloadEntryAsync` one at a time, passing the job's `Kind` (the per-item format override) for both the `-f` args and the downloaded-file lookup. `QueueJob.QueueKey` is `id|kind`, so MP3 and MP4 can be queued together; a duplicate active job is skipped, while a finished/failed row is reset and re-queued. Each entry is registered in the `LibraryStore` before its download starts and finalized afterwards. A failed entry is marked `Failed` and the queue continues; cancellation stops the active job and drains the rest.
- **Dual-format index**: `LibraryItem` stores `AudioFilePath` and `VideoFilePath` separately (plus the legacy `FilePath`/`Kind` pair). `LibraryStore.LoadAsync` calls `MigratePaths()` for every item: the legacy path maps to its `Kind`, then the folder is scanned for the sibling `[id]` MP3/MP4 (so an old index immediately shows "MP3 · MP4" when both files exist). `DownloadEntryAsync` reuses the existing item instance and only sets the path for the format it downloaded, so an MP4 download never forgets the MP3. `SaveAsync` is best-effort: a locked/read-only index folder is logged and swallowed (an unhandled save used to crash the UI and kill the worker). `SyncWithDisk` forgets vanished paths and only marks the item `Failed` when neither file remains.
- **Streaming (Windows)**: `StreamService.StartAsync` resolves the selected stream URLs with `yt-dlp -g -f DownloadService.BuildStreamFormat(maxHeight, minFps)` (H.264/AAC preferred, within the quality settings), starts `ffmpeg -c:v copy -c:a aac -f hls` (retrying with `libx264` when the codec can't be copied into MPEG-TS), and serves the temp playlist/segments from a raw `TcpListener` HTTP server on `127.0.0.1:<ephemeral>`. It returns once the playlist has a segment; one session at a time, stopped and deleted on player close/change. The VM sets `PlayerSourceUri` to the HLS URL (or the local file when offline) and marshals every post-await player mutation through `OnUi` — a `PlayerSourceUri`/command update from a background continuation produced an XAML `E_ACCESSDENIED` stowed exception that killed the app.
- **MP3 reuse for MP4**: `DownloadEntryAsync` checks `FindExistingMp3(folder, entryId)` when `kind == Video` and the app-managed ffmpeg exists; if found it downloads only the video stream (`BuildVideoOnlyFormat`, no audio/combined fallback — a combined stream would double the audio) and then `MergeVideoWithMp3Async` merges the existing MP3: `ffmpeg -y -i video -i mp3 -c:v copy -c:a aac -b:a 192k -shortest -movflags +faststart <stem>.merging.mp4`, retrying with `-c:v libx264 -preset veryfast -crf 21` when the codec can't be copied into MP4 (VP9 — h264 and AV1 copy fine; the live test was an AV1 copy). The temp is moved/replaced to `<stem>.mp4` (same stem as the MP3) and the video-only file is deleted unless it already is the final file. Cancellation kills ffmpeg mid-merge and cleans the temp; any video-only failure falls back to the normal full download. The MP3 survives the merge and is only removed by the delete flow; the merge sets both `AudioFilePath` (the kept MP3) and `VideoFilePath` (the merged MP4).
- **Working directory (critical)**: every child process (yt-dlp and ffmpeg) must pin its `WorkingDirectory`, and that path must be **validated** — never trust it blindly. Use `SafeWorkingDirectory.Resolve(preferred)` (`Services/SafeWorkingDirectory.cs`): it returns `preferred` if `IsUsable` (verified by a real `Directory.EnumerateFiles` in try/catch — a missing dir **or** an untrusted reparse point/junction both fail), else a verified `Path.GetTempPath()`, else `~/.videopiper/work` (created on demand). This exists because Python 3.12+ crashes with `WinError 448` (`ERROR_UNTRUSTED_REPARSE_POINT`) when resolving a path that descends through an untrusted mount point (e.g. nvm-windows' `C:\nvm4w\nodejs` junction). One subtlety: when `TEMP`/`TMP` are unset, `Path.GetTempPath()` silently returns the **process CWD** — so the temp fallback itself is validated, and if it too is unusable it falls to `~/.videopiper/work`. All spawn sites go through `Resolve`: `LibraryDownloadService.RunYtDlpAsync` (per-item target folder), `RunMergeAsync` (folder), `DefaultWorkingDirectory` (`Resolve(null)`), simple-mode `DownloadService` (save folder — the app has no `-P` there, so an unusable folder moves output to temp and the success card reports the real `[destination]`), `SearchService` probes (`Resolve(null)`), and `SystemService.RunAsync` (previously the one unpinned spawn).
- **Retry**: Three paths, all funneling into `EnqueueEntries` (whose existing retry branch resets the entry's status/logs and logs "Överför till kön igen.") — `RetryFailedAsync()` re-queues every `Failed` item (bulk, from the error card); `RetryQueueEntryAsync(entry)` re-queues a single failed queue entry (log-panel button). Both set `_isRetryingFailed` so the stale error banner is cleared once the re-queue lands.
- **Pop-out player**: `PlayerPopOutWindow` (Windows-only, `#if WINDOWS`) is a standalone `Window` hosting its own `MediaPlayerElement`. It exposes `ClosedChanged` (NOT `Closed` — that would hide the inherited `Window.Closed` and the handler would never fire) and `Configure(w, h)` (call after `Activate()` so the HWND exists). Fullscreen uses `AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen / Overlapped)` — `AppWindow.IsFullScreen` / `.Bounds` do not exist in WinUI 3 1.7. **The docked player is paused, not just hidden, while the pop-out is open**: a `PlayerIsPopOut` handler in `BuildPlayer` (`MainPage.cs`) calls `Pause()` on the docked `MediaPlayer` when the pop-out opens. Closing the pop-out intentionally does NOT resume the docked player: the pop-out window stops its own audio in its `Closed` handler, and "closing stops playback" is the deterministic contract (ec22997, bug 3) — the user presses Play to resume. `ClosePlayer` clears the player (source first) before closing the pop-out window so the close cannot race playback that is about to be torn down.
- **yt-dlp JSON parsing**: Centralized in `YtDlpJson.cs` (playlist vs single). Both download and search parse through it — don't add a second parser.
- **Search**: `SearchService.SearchAsync()` runs yt-dlp's `youtubesearch` extractor with `--flat-playlist -J` (one fast call, no downloads) and maps entries to `SearchResult`. The search is triggered only by the **Sök** button or **Enter** (`LibraryViewModel.RunSearchNowAsync`), which is also what switches the main area to the search section; typing into the YouTube box never starts a search and never switches section — it only updates the query and invalidates previous YouTube results. Library search is separate: `LocalSearchQuery` (the collection header's «Sök i biblioteket...» box) filters `FilteredItems` instantly, including by video id, and never touches YouTube state.
- **Tool Detection**: `SystemService.CheckToolsAsync()` resolves yt-dlp and ffmpeg from the **app's local `Tools/` directory only** (system PATH is intentionally not used — the app owns its binaries). Reuse it for any new tool invocation rather than re-implementing path lookup.
- **App-managed tools & updates**: `ToolUpdateService` checks the GitHub `releases/latest` API for the newest yt-dlp / ffmpeg release, compares it with the locally installed version (`IsNewerVersion`, first dotted number sequence), and downloads/extracts the update when one is available. `SystemService.EnsureToolsAsync()` installs any missing tools, then runs a **once-per-day background update check** gated by a UTC timestamp persisted in `tools.json` (`ToolUpdatesPrefs`). The **settings page** (`SettingsViewModel` + `BuildSettingsView`/`BuildToolCard` in `MainPage.cs`) shows installed/latest per tool with manual "Kontrollera uppdatering" / "Uppdatera" buttons (manual checks do not bump the daily-gate timestamp).
- **Logging (minimal, debug-only)**: `App.InitializeLogging()` (debug builds only, called at the top of `OnLaunched`) builds a `Microsoft.Extensions.Logging` console factory and wires the ambient `Log` facade (`VideoPiper/Log.cs`): `Log.For(typeof(T)).LogX(…)` resolves an `ILogger` for the category; with no factory (release builds, unit tests) it is a no-op `NullLogger`, so there is zero startup cost or output outside debug. Structured log points: download failure, tool update success/failure, index corrupt-warning + save, and item delete. No dedicated log files are written (the user asked for minimal footprint) — output goes to the console. The test project compiles `Log.cs` plus a global `using Microsoft.Extensions.Logging;` so the compiled-in services stay testable.
- **Worker-thread rule (critical)**: the library queue runs `DownloadEntryAsync` on a
  background worker. Never let a UI-bound object raise `PropertyChanged` off the UI
  thread — WinRT throws `COMException`, and a fire-and-forget worker task then **dies
  silently** (no crash, no log; the queue just freezes and the worker is absent from
  every thread stack in a dump). Three rules follow:
  - View-model mutations from the worker go through the private static `OnUi(...)`
    helper (`LibraryViewModel.cs`): post every observable-state change to the UI dispatcher.
  - `LibraryItem` model mutations are safe from any thread: `LibraryItem` routes
    `PropertyChanged` through a pluggable static `PostToUi(Action)` hook (wired to
    `App.PostToUiThread` in `App.OnLaunched`). Backing fields are still assigned
    synchronously, so `LibraryStore.SaveAsync()` always reads current state — only the
    notification is marshaled. The hook is pluggable (no hard `App` reference) because the
    test project compiles `Models/*.cs` standalone; leave it that way.
  - **`LibraryQueueEntry` is NOT safe from any thread** — unlike `LibraryItem` it is a plain
    `INotifyPropertyChanged` (no `PostToUi` hook). Every observable mutation from the worker
    (e.g. `queueEntry.Kind`, `queueEntry.Status`, `queueEntry.Percent`) MUST go through
    `OnUi(...)`. The per-item format feature once set `queueEntry.Kind = job.Kind` directly on
    the worker; a format change (MP3→MP4) raised `KindLabel` off the UI thread → `COMException`
    → the worker died before the download started (entry stuck "I kön", no child, no file).
    It is now set inside `OnUi(...)`.
  - **Streaming follows the same rule**: `StartStreamAsync` awaits `IStreamService.StartAsync`
    (yt-dlp/ffmpeg work) and then sets `PlayerSourceUri`, loading flags and raises
    `PlaybackRequested`. All of that runs inside `OnUi(...)`; setting `PlayerSourceUri` (and
    `_popOutPlayerCommand.RefreshCanExecute`) from a background continuation produced a
    `E_ACCESSDENIED` stowed XAML exception that terminated the app (0xc000027b).
  - **`LibraryStore.SaveAsync` must never throw**: it logs a failed write (locked/read-only
    library folder) and returns. An unhandled `UnauthorizedAccessException` from a save in an
    async command crashed the app, and the download worker would die silently on the pre-try
    save.

### 5.2 Dependency Injection (Uno Hosting)

The app uses Uno Platform's **Hosting** feature (`<UnoFeatures>` in `VideoPiper/VideoPiper.csproj` is `CSharpMarkup; SkiaRenderer; Hosting;`) and follows the pattern from Uno's official `MyExtensionsApp.1` template: services are registered as singletons on an `IHost` built with `this.CreateBuilder(args)`, and view models receive their dependencies via **constructor injection**.

- **Host**: Each app builds its own `App.Host` (`public static IHost` on `App`) in `App.OnLaunched`: `var builder = this.CreateBuilder(args).Configure(host => host.ConfigureServices((context, services) => { … })); MainWindow = builder.Window; …; Host = builder.Build();`. Both apps use native `Frame.Navigate(typeof(MainPage))` (not Uno.Extensions Navigation), so `MainPage` resolves view models from `App.Host.Services`. The feature emits `global using Uno.Extensions.Hosting;` (generated `GlobalUsings.g.cs`), which is where `CreateBuilder`/`IHost` come from.
- **Registration graph** (all singletons, interface → implementation, registered per app in `App.OnLaunched`):
  - Shared in both apps: `IToolUpdateService` → `ToolUpdateService`, `IAppUpdateService` → `AppUpdateService` (with `VideoPiper.Simple` overriding `AppUpdateService.AppId = "VideoPiperSimple"` and `FeedUrl` to channel `win-simple`), `ISystemService` → `SystemService`, `IDownloadService` → `DownloadService`, `SettingsViewModel` (`showLibrarySettings: false` in `VideoPiper.Simple`).
  - `VideoPiper.Simple` only: `MainViewModel` (`ISystemService`, `IDownloadService`, `IToolUpdateService`).
  - `VideoPiper` (advanced) only: `ILibraryDownloadService` → `LibraryDownloadService`, `ISearchService` → `SearchService`, `IStreamService` → `StreamService`, `ICdBurnService` → `CdBurnService`, `LibraryViewModel`, `IBurnTrackSource` (forwarded to `LibraryViewModel`), `CdBurnViewModel`.
- **Interfaces live alongside their implementations** in `VideoPiper.Core/Services/` (e.g., `AppUpdateContracts.cs`, `CdBurnContracts.cs`, or top of the service file) so both apps and `VideoPiper.Tests` share the same contracts.
- **Cycle break**: `ToolUpdateService` only reaches `SystemService` through the two **static** members `ToolsDirectory` and `GetLocalVersionAsync`; the only instance edge is `SystemService` → `IToolUpdateService`. The container graph is therefore acyclic.
- **What stays static**: the pure/stateless helpers the test suite calls statically — `DownloadService.BuildVideoFormat` / `BuildVideoOnlyFormat` / `BuildStreamFormat` / `ParseDestination`, `ToolUpdateService.IsNewerVersion` / `TryParseVersion` / `FormatVersion` / `ApiBaseUrl` / `Http`, `SystemService.ToolsDirectory` / `GetLocalVersionAsync`, plus the `YtDlpJson` parser and the thin static `PreferencesService` utility. Don't instance-ify these "for DI" — the pure-logic tests depend on them being static.
- **Not DI-registered**: `LibraryStore` (a per-root repository — `new LibraryStore(root)` in `LibraryViewModel` when the user picks a library root), `ShellViewModel` (nav/settings/theme state in `VideoPiper`, `new`'d by `MainPage`), and the static utilities above.
- **Unit tests**: `VideoPiper.Tests` references `VideoPiper.Core` directly, so tests build real service chains without a container (`new SystemService(new ToolUpdateService())`, `new SearchService(system)`, …). New VM tests should fake the `I*` interfaces instead.
- **Do NOT enable `.UseLogging(...)`** on the host: both apps keep the ambient `Log` facade (`App.InitializeLogging`, debug builds only, see §5.1) and Uno's logging would duplicate it.

### 5.3 Frontend — WinUI 3 with C# Markup & MVVM
- **C# Markup DSL**: Each app's UI is authored declaratively in C# using Uno Platform C# Markup (`Uno.Extensions.Markup`) in its own `MainPage.cs`, sharing `Vp*` design tokens, converters, and settings/card helpers from `VideoPiper.Shared` (`VideoPiper.Shared.targets`). Advanced row `DataTemplate`s live in `VideoPiper/App.xaml` resources.
- **Two separate app shells**: `VideoPiper.Simple` (`MainPage.cs` → `MainViewModel` + settings overlay via `SettingsViewModel`) renders only the one-off download flow and a gear button for settings (no nav rail, no library/player/burn). `VideoPiper` (`MainPage.cs` → `ShellViewModel` + `LibraryViewModel` + `CdBurnViewModel` + `SettingsViewModel`) hosts the nav rail/title strip switching between `Bibliotek`, `Bränn CD`, and `Inställningar` (with no simple-mode tab or `SyncSimpleChrome`).
- **Library layout (YouTube-style)**: the library view is a left sidebar (`BuildLibrarySidebar`) with navigation (YouTube-sökning, Alla filer, Ljudfiler, Videofiler, **Misslyckades**) + counts and a bottom folder box, beside a **full-width main content area** (`BuildLibraryMainContent`). The main area is a vertical two-row grid: row 0 (star) is the **browse hero** — the search row (`BuildSearchBoxRow` — YouTube search box + Sök/Ladda ner + global MP3/MP4 toggle + Klistra in) over `BuildCollectionHeader`/`BuildSearchHeader` + the collection list, the YouTube search view, or the media page (switched by `IsSearchActive`/`IsCollectionActive` and `ShowSearchBrowser`); row 1 (auto) is a bottom band stacking the player dock `BuildPlayerDock` → selected-item bar `BuildSelectedItemBar` → status cards → `BuildQueuePanel` (each self-collapses when idle). Sidebar count badges bind to `SidebarCountsVersion` (not `TotalCount`) so audio/video/failed counts refresh independently.
- **YouTube search view**: `BuildSearchResultsArea` shows the YouTube result list/help/loading/no-results states (visible while `ShowSearchBrowser`). Typing in the YouTube box only updates `SearchQuery` and invalidates previous YouTube results — the YouTube request still runs only on Sök/Enter, which is what switches to the search section. Library search is separate and lives in the collection header: the «Sök i biblioteket...» box sets `LocalSearchQuery`, which instantly filters `FilteredItems` (title/uploader/playlist/id, within the active section) without touching YouTube state. The media page (`BuildSearchDetailPage`) replaces the list while `HasSelectedSearchResult`, with a thumbnail, title/meta, **MP3 offline/MP4 offline** badges, **Spela**, **Strömma**, **Ladda ner ljud** and **Ladda ner video**. `SearchAudioOffline`/`SearchVideoOffline` are recomputed from the library item on every change; the download gates are per format, so an offline MP3 does not disable the video download.
- **Thumbnails**: `LibraryItemTemplate`/`SearchResultTemplate` show a 96×54 image (`ThumbnailUri`/`ThumbnailUrl` through `StringToImageSourceConverter`) over a glyph fallback. Downloaded items cache the image via `ThumbnailCache` under `<app data>/thumbs`; search results use the remote `i.ytimg.com` URL until downloaded.
- **Search results & media page**: `searchList.ItemClick` calls `vm.SelectSearchResult(result)` — **no download**. The list shows when `ShowSearchList` (`HasSearchResults && !HasSelectedSearchResult`); otherwise `BuildSearchDetailPage(vm)` is shown (and `ShowSearchBrowser` hides the underlying list). The page shows the description fetched by `FetchSearchDetailAsync` (`ISearchService.FetchDetailJsonAsync` → `YtDlpJson.GetDescription`, "Hämtar detaljer…" ring + `SelectedSearchDetailError`), the offline badges, and the four actions bound to VM command properties (not inline `RelayCommand`s) so `CanExecute` tracks the per-format gates via `RefreshSearchResultCommands()`. `Spela`/`Strömma` are never gated on a library folder; the download buttons are.
- **Download queue panel**: `BuildQueuePanel(vm)` renders a "Laddningskön" card — one
  row per job (`QueueEntryTemplate` in `App.xaml`: status glyph, title, status text, thin
  progress bar, MP3/MP4 badge, colored via `StatusToBrushConverter`) plus a per-item log
  panel (`BuildQueueLogPanel`) that opens when a row is clicked and streams that job's
  live `yt-dlp` output (auto-scrolling). The card is **hidden by default** — it is shown
  while `vm.QueuePanelOpen` (toggled by the app bar queue icon; auto-closes when every job
  has finished unless a row's log is selected, and never shows with an empty queue). The
  compact progress card (`BuildLibraryProgressCard`, visible while `IsQueueActive`) covers
  active-download feedback while the panel is closed. Row selection is wired via
  `ListView.ItemClick` (the Uno XAML gotcha above).
- **Player dock & pop-out**: `BuildPlayerDock(vm)` shows the docked player (`PlayerTitle`/`PlayerSubtitle`, a source badge, a `MediaPlayerElement` with transport controls, a seek bar, and an **MP3/MP4** format switch). The source is `PlayerSourceUri` — a local file when available, otherwise the loopback HLS URL — and `PlayerIsStream` drives the Offline/Strömmar badge. It is `AutoPlay(false)`; `PlaybackRequested` (raised by the VM's Spela actions) is turned into `MediaPlayer.Play()`, with a pending flag until `MediaOpened`. The docked surface visibility is `IsDockedPlayerVisible`; while `PlayerIsStreamLoading` a spinner + "Buffrar …" overlay covers it, and `PlayerStreamError` shows a retry panel (`RetryStreamCommand`). **Missing-file prompt**: when `ShowMissingPrompt` (selected item complete, no file, no source loaded) the player is cleared and a prompt offers **Ladda ner** (`DownloadSelectedCommand`) and **Strömma** (`StreamSelectedCommand`); on re-download completion the item reloads. The header has a **pop-out** button (`PopOutPlayerCommand`, enabled only once `PlayerSourceUri` is ready) that opens `PlayerPopOutWindow(title, sourceUri)`; while pop-out is open the docked `MediaPlayerElement` is hidden and paused, and resumed on close if it was playing. Header buttons live in a horizontal `StackPanel`.
- **Selected-item bar & per-item format**: `BuildSelectedItemBar(vm)` sits under the player (visible when `SelectedItem` is set): title, **MP3** and **MP4** download buttons (inline `new RelayCommand(() => vm.DownloadSelectedAsAsync(MediaKind.X))`), **Spela** (`PlaySelectedCommand`), **Öppna mapp**, and **Ta bort** (confirmation in `DeleteFiles` mode). These MP3/MP4 buttons **download**; playback format switching is the player header's separate MP3/MP4 switch (`SetPlayerKindAsync`), which plays the offline file when it exists and streams the missing format otherwise. `DownloadSelectedAsAsync(kind)` enqueues with `kindOverride` and no longer mutates the item's `Kind`, so the other file is preserved.
- **Design tokens**: state colors (success/warning/error) are centralized as `Vp*` brushes in `App.xaml` (`VpSuccessBrush`, `VpWarningBgBrush`, `VpErrorBorderBrush`, …) so both themes stay coherent. Prefer these over hardcoded `ColorHelper.FromArgb` where practical.
- **MVVM Pattern**: Each view binds to its own view model via fluent `.Binding(...)` expressions. Commands (`ICommand` via `RelayCommand` / `ParameterizedRelayCommand`) handle all user interactions. View models implement `INotifyPropertyChanged` with a private `Set(ref field, value)` helper and refresh command `CanExecute` when relevant state changes. **Gotcha (bit us twice):** a `Button` bound to `.Command(...)` only updates its enabled state on `CanExecuteChanged`, and `CanExecuteChanged` is only raised by an explicit `command.RefreshCanExecute()`. If the gating state (e.g. `PlayingItem`, `FailedCount`, `IsDownloading`) changes without refreshing the command, the button stays disabled and silently ignores clicks — always refresh every gated command in the setter of the state that feeds its `CanExecute`.
- **Value Converters & Inlines**: Property builders support inline lambdas (e.g., `.Convert(...)`) as well as standalone `IValueConverter` implementations. Inside `.Convert(...)` lambdas, do **not** call `ThemeResource.Get<Brush>(…)` (it's a markup helper that returns a builder, not a `Brush`) — use a plain `new SolidColorBrush(...)` or the `BrushFromResource(key, fallback)` runtime lookup in `MainPage`.
- **Uno XAML gotchas** (hit during development): `TabView<T>` generic parameters and `TabView.Items` are not supported. The XAML compiler rejects `RelativeSource AncestorType=…`; for a command inside an ItemTemplate that must reach the page/VM, wire `ListView.ItemClick` in code instead of an ancestor binding. **Cross-VM markup bindings fail silently:** `x.Binding(() => otherVm.Member)` resolves its path against the nearest ancestor **DataContext**, not against the captured variable — if the DataContext is a different view model (e.g. the app bar Grid has `.DataContext(shell)`), the binding resolves to nothing and a `.Command(...)` bound that way is silently `null`: the button renders, looks enabled, and does nothing when invoked (UIA `Invoke` included). Bind only to members of the DataContext view model; for another VM's command, assign it **directly** (`.Command(otherVm.SomeCommand)`) — command objects are stable singletons, so a direct reference is safe (the mode-switcher buttons and the app bar queue icon both do this).
- **Theme Toggle**: Built-in dark/light theme switching via `App.SetTheme()` and persisted preference via `PreferencesService`.
- **Window size is remembered**: each app restores its own last window size via `SharedThemeHelper.ConfigureWindowSize` → `PreferencesService.GetWindowSize(isSimple)` at startup (fallback `600×640` for Simple, `1060×740` for Advanced; legacy `WindowWidth`/`WindowHeight` migrates to Advanced on first read) and saves on `AppWindow.Closing` via `SetWindowSize` (clamped to 400×300–4000×4000). Windows-only (`#if WINDOWS`); stored in the shared `preferences.json`.

### 5.4 Preferences & Persistence
User settings are stored as JSON files in the shared local data folder (`%APPDATA%\VideoPiper` / `ApplicationData.Current.LocalFolder.Path`):
- `preferences.json` — save path, library root (Advanced only), output format (`MediaKind`), **max resolution** (`GetMaxHeight`, default 1080), **min framerate** (`GetMinFps`, default 60; 0 = no floor), **delete mode** (`GetDeleteMode`: `DeleteFiles` default / `KeepFiles`), and per-app **window size** (`SimpleWindowWidth`/`SimpleWindowHeight` and `AdvancedWindowWidth`/`AdvancedWindowHeight`). Writes use temp-file + `File.Replace` guarded by a cross-process `Mutex` (`Local\VideoPiperPrefsMutex`) so both apps can run concurrently.
- `theme.json` — current theme ("light" or "dark")

The **library index** is separate from preferences: it lives inside the user-chosen library root at `<root>/.videopiper/library.json`, written atomically (temp file + rename) by `LibraryStore`, and is the single source of truth for item status. Media files are organized as `<root>/<Channel>/<Playlist>/` via `ResolveTargetFolder`. `ResolveTargetFolder` sanitizes channel/playlist names with a **platform-independent** invalid-character set (`Path.GetInvalidFileNameChars()` unioned with the Windows set `< > : " | ? *`) so names that are legal on Linux are still safe on Windows; a missing/empty channel falls back to a `Misc` folder.

### 5.5 Declarative State Over Imperative Mutation (new & changed code)

A guideline for new code, not a rewrite mandate for the existing imperative `MainPage.cs` builders:

- **Express state, don't flip flags**: view models expose observable properties (`INotifyPropertyChanged` + the private `Set(ref field, value)` helper) and UI binds to them. State transitions belong in one place — a command or service method — not scattered across event handlers.
- **DI-managed state**: stateful services are singletons in the `App.OnLaunched` registration graph (see §5.2) and injected via constructor injection. Avoid new static mutable state; the grandfathered statics (pure helpers, `PostToUi`/`OnUi` UI hooks) stay as they are — don't extend the pattern.
- **Commands, not inline logic**: user actions go through `ICommand` with `CanExecute` refreshed whenever the gating state changes (the `RefreshCanExecute` gotcha in §5.3). Prefer bindings and converters over poking `.Visibility`/`.Text` from handlers. Sanctioned exception: WinUI markup-binding re-evaluation pitfalls — when a binding silently fails to re-evaluate, driving from code is the fallback (see the Uno XAML gotchas in §5.3).

---

## 6. Migration Notes: Deno Desktop → Uno Platform

This project was migrated from a Deno Desktop (TypeScript) backend to a native C#/.NET WinUI 3 application.

### What Changed

| Aspect | Deno Desktop | Uno Platform (Current) |
|:---|:---|:---|
| **Runtime** | Deno v2.x (JavaScript/TypeScript) | .NET 10 (C#) |
| **UI Framework** | React 19 + Tailwind CSS | WinUI 3 with C# Markup via Uno Platform |
| **Backend** | HTTP/SSE server on localhost | Native process management |
| **Folder Picker** | PowerShell script / zenity / osascript | `Windows.Storage.Pickers.FolderPicker` (with HWND binding) |
| **Clipboard** | `navigator.clipboard` API | `Windows.ApplicationModel.DataTransfer.Clipboard` |
| **Persistence** | `localStorage` (browser) | JSON files in `ApplicationData.Current.LocalFolder` |

### Key Technical Differences

1. **No local server needed**: The Deno version ran an HTTP server on port 1420 that served the React SPA and provided SSE endpoints for downloads. The Uno version eliminates this entirely — `yt-dlp` is spawned directly from C# code.

2. **Native file I/O**: Preferences are now stored as JSON files instead of browser `localStorage`.

3. **C# Markup**: Instead of JSX or XAML, the UI is written in declarative C# Markup with strongly-typed fluent bindings.

4. **Command pattern**: WinUI uses `ICommand` for button bindings, implemented via `RelayCommand` in the ViewModel.

5. **Dispatcher threading**: UI updates from background threads use `App.MainWindowInstance.DispatcherQueue` instead of React's automatic batching.

---

## 7. Guidelines for AI Agents

- **Design skill**: use the `designer` skill (`.agents/skills/designer/SKILL.md`) for any UI work: it codifies this project's design system, the Fluent 2 / WinUI 3 conventions, and the UI/UX behavior rules (states, feedback, destructive actions, scannability, accessibility).

1. **Build via `vpp` (preferred)**: Use the `vpp` CLI (`tools/vpp/`) — `vpp doctor`, `vpp build`, `vpp run`, `vpp publish`. It finds `VideoPiper.sln` from anywhere in the repo and auto-selects the correct target per OS, so you don't have to set `Cwd: video-piper` or remember TFMs. If the CLI isn't installed, fall back to running `dotnet build/run/publish` with `Cwd: video-piper`.
2. **Multi-Targeting**: The project uses conditional `<TargetFrameworks>` (WinAppSDK on Windows, `net10.0` Skia desktop elsewhere). Do not revert to a singular `<TargetFramework>`. When adding targets or OS-specific config, keep the existing MSBuild conditions intact.
3. **Platform-Conditional Code**: Use Uno's predefined symbols (`WINDOWS`, `__WASM__`, `HAS_UNO`, etc.) for platform-specific APIs. Windows-only APIs such as `Windows.Storage.Pickers`, `WinRT.Interop`, and in-app `MediaElement` playback must be wrapped in `#if WINDOWS` so the `net10.0` Skia target still compiles on Linux/macOS — see `FolderPickerService.cs` and `MainPage.cs` (player card) for the pattern.
4. **Clean Code**: Follow C# conventions. Use `async`/`await` properly, avoid blocking calls on UI thread, and prefer `ICommand` for button bindings.
5. **Swedish Strings**: Preserve Swedish localization for all user-facing strings. Do not introduce English-only strings without providing Swedish translations.
6. **Library changes**: When touching library behavior, keep the index as the single source of truth — mutate in memory then call `LibraryStore.SaveAsync()`. Route new downloads through the **queue** in `LibraryViewModel` (`EnqueueEntries` → `QueueWorkerAsync` → `LibraryDownloadService.DownloadEntryAsync`); don't spawn parallel downloads or call yt-dlp directly from the UI. Parse any yt-dlp `-J` output via `YtDlpJson` (never a second ad-hoc parser). Keep per-item progress/status updates on the UI thread via the view model's dispatcher helper.
7. **Testing**: Platform-neutral logic lives in `VideoPiper.Core` and is referenced directly by `video-piper/tests/VideoPiper.Tests` via `<ProjectReference>` (with app-side VMs and `VideoPiper.Shared/Services/FolderPickerService.cs` included directly). `LibraryDualFormatTests.cs` covers path migration and sync. Run with `dotnet test` from `video-piper/` (if the test host is blocked by the environment, a reflection runner over the built test assembly runs the same `[TestMethod]`s in-process). Keep new pure-logic code testable this way. Streaming needs a live check: `StreamService` was verified with yt-dlp+ffmpeg generating HLS and the loopback server serving a playlist/segment; playback itself is Windows-only.
8. **No Tauri/Deno scaffolding anymore**: the earlier experiments' artifacts (`video-piper/src-tauri/`, `video-piper/dist/`, `node_modules/`, the root Deno-era `.vscode/`) were removed. If similar frontend leftovers ever reappear, treat them as junk — never build, run, or "fix" them; the app is entirely the Uno/C# project.
9. **Declarative state over imperative mutation** (new & changed code): express state through observables and bindings — view-model properties + the `Set` helper, DI singletons, `ICommand` with refreshed `CanExecute` — and keep state transitions in one place (a command/service method). Avoid new static mutable state and imperative `.Visibility`/`.Text` poking from handlers; don't rewrite the existing imperative `MainPage.cs` builders. Details: §5.5.

