# Video Piper

Two cross-platform desktop applications sharing a common core for downloading YouTube videos and audio as MP3 or MP4, built with C#, .NET 10, and Uno Platform (WinUI 3). Targets Windows natively plus a Skia desktop build for Linux/macOS:

- **Video Piper** (`VideoPiper/`, `VideoPiper.exe`) — full Library, YouTube Search, Player dock/pop-out, CD burn, and full settings.
- **Video Piper Enkel** (`VideoPiper.Simple/`, `VideoPiperSimple.exe`) — compact one-off link downloader + settings.

## Features

- **Direct YouTube download** — Spawns `yt-dlp` subprocesses with real-time progress streaming
- **Streaming (Windows)** — A local HLS relay: `yt-dlp` resolves the selected streams, ffmpeg muxes them into a temp HLS playlist served over loopback, and the app plays it without saving a library file. Playback is offline-first — the local MP3/MP4 is used when it exists, and streaming is the fallback
- **One row per video, both formats** — The index tracks an MP3 and an MP4 for the same video id. If only the audio is offline and you want the video, the player offers to stream or download the missing format; deleting the item removes both
- **Separate searches** — «Sök i biblioteket...» in the collection header filters your downloaded library instantly (offline, no network); the YouTube box runs only on Sök/Enter and typing never switches view
- **Media page** — Clicking a YouTube result opens a page with thumbnail, metadata, offline badges, **Spela** (offline-first), **Strömma** (force online), and per-format download buttons
- **Offline-first playback** — Selecting an item loads its preferred local format without auto-play; a format switch (MP3/MP4) streams the missing format instead of requiring a download first
- **Video thumbnails** — YouTube thumbnails in search results and library rows; downloaded items cache their thumbnail under the app data folder for offline display
- **MP3 or MP4 output** — Audio (MP3) or video (MP4, up to a user-set resolution, default 1080p); the choice is persisted
- **Per-item format override** — Any library item can be re-downloaded as MP3 **or** MP4 regardless of the global toggle (per-item buttons in the selected-item bar)
- **MP3 reuse for MP4** — When an item already has a downloaded MP3 and you request the MP4 edition, only the **video stream** is downloaded and the existing MP3 is merged into it with the app-managed ffmpeg — the audio is never re-downloaded or re-encoded. If the source has no separate video stream it falls back to a normal full video download
- **Video quality settings** — Choose a maximum resolution (480–2160p) and a minimum framerate (24/30/60) for new downloads (default 1080p / 60 fps). The height is capped "at-or-below" the preference, so the **closest available** resolution is picked — a preference bigger than the source's max yields the largest available stream
- **Library mode** — YouTube-style layout: a left sidebar with sections/counts beside a full-width browse area (collection or search results, or the media page), with the player dock, selected-item actions, status cards and queue in a bottom band; persistent library organized as `Channel / Playlist`
- **No auto-play** — Selecting an item loads it into the player without starting playback; a **missing-file prompt** with a re-download button appears when a completed item's file is gone
- **Download queue** — Library downloads run through a single-worker queue with a persistent queue card (one row per job, live progress, "Kö N" badge); failed items can be retried in bulk from the **Misslyckades** section
- **Per-item logs** — Click a queue row to open its live log panel, streaming that job's `yt-dlp` output line by line
- **Delete modes** — Deleting an item always removes its index entry; with the default **delete mode** it also removes the file, orphaned fragments, and now-empty folders. A settings toggle keeps files on disk instead.
- **Native folder picker** — Uses Windows.Storage.Pickers for native Windows folder selection dialogs
- **Uno Platform C# Markup** — Fluent declarative C# DSL for UI composition instead of XAML
- **Theme toggle** — Minimal, modern WinUI 3 UI with dark/light theme support
- **App-managed tools** — The app installs and manages its **own** yt-dlp and ffmpeg binaries (system binaries are never used): missing tools install automatically, a **daily background update check** keeps them current, and a **settings page** (gear in the app bar) shows installed/latest version per tool with manual check/update buttons
- **Swedish localization** — All user-facing strings in Swedish

## Technology Stack

| Component | Technology | Version |
|-----------|-----------|---------|
| **UI Framework** | Uno Platform (WinUI 3 + C# Markup) | 6.6.x |
| **Runtime** | .NET | 10.0 |
| **Language** | C# | 13 |
| **Windows SDK** | WinAppSDK | 1.7.x |

## Architecture

```text
video-piper/
├── VideoPiper.sln
├── VideoPiper.Core/               # Shared pure-logic library (net10.0)
│   ├── Log.cs
│   ├── Models/                    # DownloadProgress, MediaEntry, LibraryItem
│   ├── Services/                  # DownloadService, LibraryDownloadService, LibraryStore,
│   │                              # YtDlpJson, SearchService, StreamService, ThumbnailCache,
│   │                              # SystemService, ToolUpdateService, PreferencesService,
│   │                              # SafeWorkingDirectory, UiErrors, CdBurnHelpers, Contrast,
│   │                              # AppUpdateContracts, CdBurnContracts
│   └── ViewModels/                # RelayCommand, SettingsViewModel
├── VideoPiper.Shared/             # Shared WinUI/C# Markup source kit (VideoPiper.Shared.targets)
│   ├── VpColors.cs
│   ├── Converters/                # BoolToVisibilityConverter
│   ├── Services/                  # AppUpdateService, FolderPickerService
│   └── Ui/                        # SharedSettingsUi, SharedThemeHelper (Vp* tokens + window size)
├── VideoPiper.Simple/             # Simple app ("Video Piper Enkel" -> VideoPiperSimple.exe)
│   ├── VideoPiper.Simple.csproj
│   ├── App.xaml(.cs)              # DI host, channel win-simple update config, 600x640 default
│   ├── MainPage.cs                # One-off download view + settings view
│   └── ViewModels/MainViewModel.cs
├── VideoPiper/                    # Advanced app ("Video Piper" -> VideoPiper.exe)
│   ├── VideoPiper.csproj
│   ├── App.xaml(.cs)              # DI host, row DataTemplates, channel win update config, 1060x740 default
│   ├── MainPage.cs                # Library, search, player dock, CD burn, full settings
│   ├── PlayerPopOutWindow.cs      # Windows-only pop-out player window
│   ├── Converters/                # RowNameConverter, StatusToBrushConverter, StringToImageSourceConverter
│   ├── Services/CdBurnService.cs
│   └── ViewModels/                # LibraryViewModel(+Queue), LibraryQueueEntry, CdBurnViewModel, ShellViewModel
└── tests/VideoPiper.Tests/        # MSTest project (ProjectReference -> VideoPiper.Core + app VM compiles)
```

### Key Design Decisions

- **C# Markup DSL**: The UI is authored declaratively in C# using Uno Platform C# Markup (`Uno.Extensions.Markup`), providing strong typing, refactoring safety, and fluent layout construction.
- **MVVM Pattern**: Each tab binds to its own view model via fluent `.Binding(...)` expressions. Commands handle user interactions.
- **No API server**: Runs entirely as a native application. The only loopback server is the transient HLS relay used by Windows streaming (it serves the current temp playlist/segments and is stopped when playback ends).
- **Process-based Downloads**: `yt-dlp` is spawned directly via `System.Diagnostics.Process` with stdout/stderr piped for real-time progress parsing.
- **Persistent Library**: The library index lives at `<root>/.videopiper/library.json` (written atomically); media files are organized as `<root>/<Channel>/<Playlist>/`.
- **Shared JSON Preferences & Tools**: Both apps share `%APPDATA%\VideoPiper\` (`preferences.json` with atomic + cross-process mutex writes and per-app window size keys, `theme.json`, and `Tools/` for yt-dlp/ffmpeg). Uninstalling one app preserves shared preferences, tools, and the other app's install.


## Building & Running

### Prerequisites

- **.NET 10 SDK** — https://dotnet.microsoft.com/download
- **Windows 10+** (version 2004+) for the native target, **or** Linux/macOS with GTK 3 dev packages for the Skia desktop target
- **Visual Studio 2022** or **VS Code** with C# Dev Kit

### Build

```bash
cd video-piper
dotnet build VideoPiper.sln                          # auto-selects target per OS
dotnet build -f net10.0-windows10.0.26100           # Windows (WinAppSDK) target — Windows host only
dotnet build -f net10.0                             # Skia desktop target — any OS
```

### Run

```bash
cd video-piper
dotnet run --project VideoPiper/VideoPiper.csproj               # Video Piper (advanced)
dotnet run --project VideoPiper.Simple/VideoPiper.Simple.csproj # Video Piper Enkel (simple)
# or via vpp from anywhere:
vpp run --app advanced|simple
```

### Publish (standalone executables)

```bash
cd video-piper
dotnet publish VideoPiper/VideoPiper.csproj -c Release -r win-x64 --self-contained true -o ./publish
dotnet publish VideoPiper.Simple/VideoPiper.Simple.csproj -c Release -r win-x64 --self-contained true -o ./publish-simple
# or via vpp:
vpp publish --app all --self-contained
```

### Package (installers + portable ZIPs)

From the repository root, build one Velopack installer (channels `win` and `win-simple`) and portable ZIP per app (auto-publishes if stale):

```bash
uv run --no-project installer/build_installer.py --app simple|advanced|all  # or: vpp installer --app simple|advanced|all
powershell -NoProfile -ExecutionPolicy Bypass -File tools/smoke-launch.ps1 -App advanced|simple
```

## External Dependencies

The app requires two tools, which it **installs and manages itself** — system binaries are never used:

| Tool | Purpose | Managed by the app |
|------|---------|--------------------|
| **yt-dlp** | Video download & metadata extraction | Auto-installed on first run; auto-updated daily from GitHub releases |
| **ffmpeg** | Audio conversion (MP3) and video merging (MP4) | Auto-installed on first run; auto-updated daily from `GyanD/codexffmpeg` releases |

### App-managed tools & updates

- **Install**: on first run (or when a binary is missing) the app downloads the latest release — `yt-dlp.exe` for yt-dlp, the `ffmpeg-<tag>-full_build.zip` archive for ffmpeg — into its local data folder under `Tools/`.
- **Update check**: once per day the app compares the installed version with the newest GitHub release and updates in the background when a newer version exists. The last-check timestamp is stored in `tools.json` in the app's local data folder.
- **Settings page**: the gear button in the app bar opens *Inställningar*, which shows the installed and latest version per tool with "Kontrollera uppdatering" (check) and "Uppdatera" (install latest) buttons. Manual checks do not affect the once-per-day background gate.

## Migration Notes: Deno Desktop → Uno Platform

This project was migrated from a Deno Desktop (TypeScript) backend to a native C#/.NET WinUI 3 application.

### What Changed

| Aspect | Deno Desktop | Uno Platform (Current) |
|--------|-------------|----------------------|
| **Runtime** | Deno v2.x (JavaScript/TypeScript) | .NET 10 (C#) |
| **UI Framework** | React + Tailwind CSS | WinUI 3 via Uno Platform |
| **Backend** | HTTP/SSE server on localhost | Native process management |
| **Folder Picker** | PowerShell script / zenity / osascript | `Windows.Storage.Pickers.FolderPicker` |
| **Clipboard** | `navigator.clipboard` API | `Windows.ApplicationModel.DataTransfer.Clipboard` |
| **Persistence** | `localStorage` (browser) | JSON files in `ApplicationData.Current.LocalFolder` |

### Key Technical Differences

1. **No local server needed**: The Deno version ran an HTTP server on port 1420 that served the React SPA and provided SSE endpoints for downloads. The Uno version eliminates this entirely — `yt-dlp` is spawned directly from C# code.

2. **Native file I/O**: Preferences are now stored as JSON files instead of browser `localStorage`.

3. **Value converters**: XAML bindings use `IValueConverter` implementations (BoolToVisibility, StringToVisibility) instead of JavaScript template literals.

4. **Command pattern**: WinUI uses `ICommand` for button bindings, implemented via `RelayCommand<T>` in the ViewModel.

5. **Dispatcher threading**: UI updates from background threads use `CoreApplication.MainView.CoreWindow.Dispatcher.RunAsync()` instead of React's automatic batching.

## License

MIT
