# Video Piper 🎵

Two cross-platform desktop applications sharing a common core for downloading YouTube videos and audio as **MP3** or **MP4**, built with **C#**, **.NET 10**, and **Uno Platform (WinUI 3)** using declarative **C# Markup** (native WinUI 3 on Windows; Skia desktop on Linux and macOS):

- **Video Piper** (`VideoPiper.exe`) — full app with persistent library, YouTube search + media page, HLS streaming, player dock/pop-out, Red Book audio CD burn, and settings.
- **Video Piper Enkel** (`VideoPiperSimple.exe`) — compact one-off downloader (paste a link, pick MP3/MP4, save) with its own settings page.

Both apps share `VideoPiper.Core`, `VideoPiper.Shared`, and `%APPDATA%\VideoPiper\` (`preferences.json`, `Tools/`).

<p align="center">
  <img src="Video%20Piper%20Icon.png" alt="Video Piper Logo" width="128" />
</p>

---

## ✨ Features

- ⚡ **Direct YouTube download** — Spawns `yt-dlp` subprocesses with real-time progress streaming
- 🎚️ **MP3 or MP4 output** — Pick audio (MP3) or video (MP4); the choice is remembered, and any library item can be re-downloaded as either format
- 📚 **Library mode** — a persistent library organized as `Channel / Playlist`, with per-item progress, a download queue + retry-failed ("Misslyckades"), a missing-file prompt, and a **player pop-out** window with fullscreen
- 🔎 **Separate searches + media page** — «Sök i biblioteket...» filters your downloaded library instantly; the YouTube box searches only on Sök/Enter, and clicking a result opens a media page with offline badges, **Spela**/**Strömma**, and per-format download buttons
- 📺 **Streaming (Windows)** — offline-first HLS playback via `yt-dlp` + ffmpeg (loopback relay); plays MP3/MP4 straight from YouTube, no download required
- 📚 **Dual-format library** — every library item tracks MP3 **and** MP4
- 🎚️ **Quality settings** — max resolution (480–2160p) and min framerate (24/30/60) per download, default 1080p/60
- 🔁 **MP3 reuse for MP4** — when an MP3 already exists, the MP4 edition downloads video-only and merges it with ffmpeg
- 💿 **Red Book audio CD burn** — writes a real audio CD (44.1 kHz/16-bit/stereo PCM via app-managed ffmpeg + IMAPI2 raw writer) with per-track progress
- 📦 **Velopack installer + update notifications** — per-user, one-click, no admin/UAC; the app checks for updates on launch and on demand and shows a dismissible "Uppdatera nu" banner (never applied automatically)
- 📁 **Native folder picker** — Uses `Windows.Storage.Pickers` for native Windows folder selection dialogs
- 🎨 **Declarative C# Markup** — Fluent WinUI 3 UI built with Uno Platform C# Markup DSL
- 🌓 **Dark & Light theme** — Built-in theme switching with persistent user preferences
- 🛠️ **App-managed tools** — The app installs and manages its **own** `yt-dlp` and `ffmpeg` binaries (system binaries are never used): missing tools install automatically, a **daily background update check** keeps them current, and a **settings page** (gear in the app bar) shows installed/latest per tool with manual check/update buttons
- 🇸🇪 **Swedish Localization** — All user-facing strings localized in Swedish

---

## 🚀 Getting Started

### Prerequisites
- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- Windows 10+ (version 2004+) for the native target, **or** Linux/macOS with GTK 3 dev packages for the Skia desktop target
- `yt-dlp` & `ffmpeg` — not required on the system; the app installs and updates its own copies automatically
- [`uv`](https://docs.astral.sh/uv/) — for building installers (optional but recommended; a plain Python 3.9+ works too)

### Build & Run
```bash
cd video-piper
dotnet build VideoPiper.sln
dotnet run --project VideoPiper/VideoPiper.csproj               # Video Piper (advanced)
dotnet run --project VideoPiper.Simple/VideoPiper.Simple.csproj # Video Piper Enkel (simple)
```

### Publish Standalone Executables
```bash
cd video-piper
dotnet publish VideoPiper/VideoPiper.csproj -c Release -r win-x64 --self-contained true -o ./publish
dotnet publish VideoPiper.Simple/VideoPiper.Simple.csproj -c Release -r win-x64 --self-contained true -o ./publish-simple
```

### Install & Package (Velopack)
Package with the stdlib-only Python builder (run via `uv` — no environment setup):

```bash
# Build both installers + portable ZIPs (publishes each app first if stale)
uv run --no-project installer/build_installer.py
# Or target a single app:
uv run --no-project installer/build_installer.py --app advanced   # VideoPiper (channel: win)
uv run --no-project installer/build_installer.py --app simple     # VideoPiperSimple (channel: win-simple)

# Flags: --app {simple,advanced,all} · --publish (force republish) · --zip-only · --velopack-only
#        --msi (legacy) · --upload (publish to GitHub Releases; needs GITHUB_TOKEN) · -o <dir>
```

Or via the `vpp` CLI (`tools/vpp`) and smoke-launch script:

```bash
vpp run --app simple|advanced
vpp publish --app all
vpp installer --app simple|advanced|all
powershell -NoProfile -ExecutionPolicy Bypass -File tools/smoke-launch.ps1 -App advanced|simple
```

Installers are built **one per app** (Velopack channels `win` and `win-simple`) and share `%APPDATA%\VideoPiper\` (`preferences.json`, `Tools/`), so uninstalling one leaves the other's install, preferences, and tools intact. Each app writes to `installer/output/<app>/`:

- `VideoPiper-win-Setup.exe` / `VideoPiperSimple-win-simple-Setup.exe` — **the installers**. One click, per-user (installs to `%LocalAppData%\VideoPiper` / `%LocalAppData%\VideoPiperSimple`, no admin/UAC prompt), registers in *Apps & Features*, and starts the app when done.
- `VideoPiper-<ver>-full.nupkg` + `releases.win.json` (and `VideoPiperSimple-<ver>-full.nupkg` + `releases.win-simple.json`) — the per-app update feeds.
- `VideoPiper-win-Portable.zip` / `VideoPiperSimple-win-simple-Portable.zip` — Velopack portable bundles.

The standalone portable ZIPs (`VideoPiper-<ver>-win-x64-portable.zip` / `VideoPiperSimple-<ver>-win-x64-portable.zip`) are plain copy-and-run archives. Install manually from an extracted ZIP with:

```bash
python installer/install.py            # auto-detects VideoPiper.exe or VideoPiperSimple.exe
python installer/install.py --uninstall
```

Prereq for the installer: the Velopack CLI, installed on demand via
`dotnet tool install --global Velopack.Cli` (the build script does this
automatically). The portable ZIP builds without it. The installer icon is
regenerated from `app-icon.png` on demand via
`uv run --with Pillow installer/convert_icon.py`.

### Auto-update (Velopack)

Velopack releases are served from GitHub Releases. To enable silent in-app
updates, add the `Velopack` NuGet package to the app and initialise it at
startup, pointing an `UpdateManager` at the repo
(`https://github.com/mi222eh/Video-Piper`). See
[docs.velopack.io](https://docs.velopack.io/integrating/overview) for the
integration snippet. Publishing a new release is a single command:

```bash
uv run --no-project installer/build_installer.py --upload
```

### ⚠️ Unsigned binaries — "Windows protected your PC"

The installers and portable ZIP on the [Releases](../../releases) page are **not
Authenticode-signed** (this is a personal/hobby project, so no code-signing certificate is
configured). Windows will show a blue **"Windows protected your PC"** / **"Open File – Security
Warning"** dialog the first time you run a downloaded copy, because the publisher can't be
verified. This is expected and safe — the warning appears for *any* unsigned program, not
because something is wrong. No installer format removes this warning; only a trusted
code-signing certificate does.

**To install anyway:**
1. Click **"More info"** on the warning dialog.
2. Click **"Run anyway"**.

The Velopack `Setup.exe` installs per-user (no admin required). If Windows still blocks it,
right-click the file → **Properties** → tick **Unblock** → **OK**, then run it again.

> A locally *built* copy (from source, not downloaded) carries no Mark-of-the-Web and runs
> without any prompt.

---

## 📖 Documentation & Architecture

For detailed architectural guidelines, development workflows, and conventions, see:
- [**AGENTS.md**](./AGENTS.md) — Comprehensive developer & agent guide
- [**video-piper/README.md**](./video-piper/README.md) — Application project documentation
- [**CHANGELOG.md**](./CHANGELOG.md) — release history (Keep a Changelog format)

---

## 📄 License

MIT
