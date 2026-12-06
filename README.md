# Video Piper 🎵

A lightweight cross-platform desktop application for downloading YouTube videos and audio as **MP3** or **MP4**. Built with **C#**, **.NET 10**, and **Uno Platform (WinUI 3)** using declarative **C# Markup**. Targets Windows natively (WinUI 3 / WinAppSDK) plus a Skia desktop build for Linux and macOS.

<p align="center">
  <img src="Video%20Piper%20Icon.png" alt="Video Piper Logo" width="128" />
</p>

---

## ✨ Features

- ⚡ **Direct YouTube download** — Spawns `yt-dlp` subprocesses with real-time progress streaming
- 🎚️ **MP3 or MP4 output** — Pick audio (MP3) or video (MP4); the choice is remembered, and any library item can be re-downloaded as either format
- 📚 **Library mode** — a persistent library organized as `Channel / Playlist`, with per-item progress, a download queue + retry-failed ("Misslyckades"), a missing-file prompt, and a **player pop-out** window with fullscreen
- 🔎 **Unified search + media page** — Sök/Enter YouTube search with instant offline matches; a media page with offline badges, **Spela**/**Strömma**, and per-format download buttons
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
dotnet run --project VideoPiper/VideoPiper.csproj
```

### Publish Standalone Executable
```bash
cd video-piper
dotnet publish VideoPiper/VideoPiper.csproj -c Release -r win-x64 --self-contained true -o ./publish
```

### Install & Package (Velopack)
Package with the stdlib-only Python builder (run via `uv` — no environment setup):

```bash
# Velopack installer + portable ZIP (publishes first if the bundle is stale)
uv run --no-project installer/build_installer.py

# Flags: --publish (force republish) · --zip-only · --velopack-only · --msi (legacy)
#        --upload (publish to GitHub Releases; needs GITHUB_TOKEN) · -o <dir>
```

Or via the `vpp` CLI (`tools/vpp`):

```bash
vpp installer
```

The Velopack build produces, in `installer/output/`:

- `VideoPiper-<ver>-Setup.exe` — **the installer**. One click, per-user
  (installs to `%LocalAppData%\VideoPiper`, no admin/UAC prompt), registers in
  *Apps & Features*, and starts the app when done.
- `VideoPiper-<ver>-full.nupkg` + `releases.win.json` — the update feed. The
  app can check it for newer versions (see below).
- `VideoPiper-Portable.zip` — Velopack's own portable bundle.

The portable ZIP (`VideoPiper-<ver>-win-x64-portable.zip`) is a plain
copy-and-run archive. Install it manually with:

```bash
python installer/install.py            # from the extracted ZIP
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
