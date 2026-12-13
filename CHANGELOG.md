# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [3.4.4] - 2026-12-13

Patch release with two stability fixes since 3.4.3.

### Fixed
- **Stale command/binding state refreshed.** Library and settings commands now refresh
  their enabled/visible state after downloads finish and after app-update checks, so no
  button stays stuck stale (#97, #98, #99).
- **yt-dlp transient failures retried.** The yt-dlp runner retries transient failures
  with bounded backoff instead of surfacing them as errors (#95).

### Added
- **Docs.** User guides for the simple and advanced apps, plus a workflows doc (#94).

## [3.4.3] - 2026-12-13

Patch release with a simple-app layout fix.

### Changed
- **Simple app: fixed-slot fluid layout.** The Enkel browse view uses a fixed-slot grid
  that reflows fluidly; the "Öppna" (Open) action is always visible, and download
  progress presentation was cleaned up (#93).

### Notes
- 3.4.0–3.4.2 shipped the two-app split (Video Piper advanced + Video Piper Enkel
  simple), the Studio Black / Fluent 2 settings redesign, and the UX phase 1–3 pass
  (persistent player bar, theater mode, browse tile grid) without dedicated
  changelog entries; see the linked releases for details.

## [3.2.0] - 2026-12-05

Pre-release. Builds on 3.1.0 with a new installer, softer update notifications, and a
data-folder relocation.

### Changed
- **Installer replaced: Inno Setup → Velopack.** `VideoPiper-win-Setup.exe` now installs
  per-user with one click — no admin rights, no UAC prompt — into
  `%LocalAppData%\VideoPiper`, and registers the app for Velopack-managed updates.
  The build also produces a Velopack portable bundle (`VideoPiper-win-Portable.zip`,
  Update.exe + current/) alongside the classic portable ZIP. The legacy Inno Setup
  installer has been removed.

### Added
- **Non-forced update notifications.** The app checks for updates on launch (silently)
  and on demand via **"Leta efter uppdateringar"** in Settings. A newer version surfaces
  as a dismissible, non-modal banner with an **"Uppdatera nu"** button. The update is
  never applied automatically — it only runs when you click it. Portable and `dotnet run`
  installs have no update source and are silently skipped.

### Changed
- **Data folder moved to `%AppData%`.** User data (preferences, tools, tool state) now
  lives in the roaming `%AppData%\VideoPiper` folder instead of `%LocalAppData%\VideoPiper`
  — the latter is Velopack's install root, which is replaced/uninstalled wholesale on
  update, so this keeps settings and tools across updates.

### Notes
- The update feed is served from GitHub Releases under the `win` channel
  (`releases.win.json`); the tag-scoped `v3.2.0` release carries the same artifacts for
  manual download.
- **Unsigned binaries.** The Setup exe, portable ZIPs, and MSI are not Authenticode-signed
  (no certificate is configured). Windows SmartScreen shows a "Windows protected your PC"
  warning on the first run of a downloaded copy — see the README for the "Run anyway" step.

## [3.1.0] - 2026-12-05

Pre-release. Builds on 3.0.0 with the Red Book audio CD feature and a startup-path fix.

### Added
- **Red Book audio CD burn.** The Bränn CD mode now writes a real audio CD that plays in
  any CD player: each track is decoded to 44.1 kHz / 16-bit / stereo PCM with the
  app-managed ffmpeg, assembled into a raw DAO image, and written via IMAPI2's raw-CD
  writer. **Per-track progress** reports the current file and N/M during both decode and
  write.

### Fixed
- **Untrusted reparse-point fix (WinError 448).** Downloads/search no longer fail with
  WinError 448 ("untrusted mount point") when the working directory descends through a
  junction/symlink (e.g. an nvm-windows `nodejs` link on PATH). The safe-working-directory
  check now walks the full path chain, and the yt-dlp runner retries once with a verified
  fallback directory.

## [3.0.0] - 2026-12-02

A major release: the app moved from the Deno/Tauri era to a native **Uno Platform /
WinUI 3 (C# Markup)** desktop app, gained a managed **library**, **streaming**, a
**CD-burn** mode, an **accessibility** pass, and a hardened build/release pipeline.
Pre-release.

### Added
- **Native WinUI 3 app** (Uno Platform, C# Markup) with a cross-platform **Skia** desktop
  target for Linux/macOS. The old Deno/Tauri scaffolding is gone.
- **Streaming (Windows)** — HLS playback via yt-dlp + ffmpeg over a loopback relay,
  offline-first, with a Strömmar/Offline badge and an offline-first Spela/Strömma flow.
- **Unified search + media page** — Sök/Enter YouTube search (offline matches appear
  instantly), media page with offline badges, Spela/Strömma, and per-format download
  buttons.
- **Dual-format library** — one library row tracks MP3 **and** MP4 per item; legacy index
  migration included.
- **MP3 reuse for MP4** — when an item already has an MP3, the MP4 edition downloads
  video-only and merges the existing MP3 with ffmpeg (copy or re-encode).
- **Download queue + retry** — single-worker queue with progress card, queue panel
  (per-job rows + live log), failed-item "Misslyckades" section with retry, and a
  missing-file prompt ("Filen saknas på disk") with Ladda ner / Strömma.
- **Player pop-out** — standalone player window with fullscreen; the docked player pauses
  while it is open.
- **CD-burn (Bränn CD)** — IMAPI2 data-CD burning with per-drive media-state validation
  (Swedish reasons), staging free-space precheck, and a fail-loud UI dispatcher.
- **Quality settings** — maximum resolution (480–2160p) and minimum framerate (24/30/60),
  default 1080p/60.
- **App-managed tools** — the app installs and updates its own yt-dlp + ffmpeg
  (no system binaries), with a once-per-day background update check and a settings-page
  tool card.
- **Accessibility** — WCAG AA contrast, 3-tier target sizes, screen-reader live regions,
  keyboard access (Ctrl+F/Ctrl+Q/Ctrl+I/Ctrl+T, Enter/Space activation), and automation
  names on every control.
- **Python-based installer/package builder** — `vpp` CLI + `build_installer.py`; portable
  ZIP helper with Start-menu/desktop shortcuts.

### Changed
- **WiX MSI installer** wired into the build pipeline (alongside the Inno Setup exe),
  with a version-parameterized `.wixproj` and Authenticode signing support.
- **Version bump** — `ApplicationDisplayVersion`/`FileVersion` in the app project,
  `APP_VERSION` in the build scripts, and the installer metadata all aligned to 3.0.0.

### Notes
- **CI removed** — verification is local-only by design (build + in-process reflection
  test runners); no GitHub Actions spend.
- The CD-burn live path can be hardware-dependent: an unreadable/unsupported media state
  blocks the burn with a generic Swedish reason rather than attempting a write.

## [1.1.0] - 2026-11-14

First version bump since v1.0.0 — released to label the installer artifacts and app
metadata that shipped under the stale 1.0.0 label.

### Added
- **WiX MSI** wired into the build pipeline (per-user MSI alongside the Inno Setup exe),
  with a version-parameterized `.wixproj` and signing support.

### Notes
- Features that shipped under the stale 1.0.0 label — streaming, dual-format library,
  unified search, and the media page — are retroactively described in the 3.0.0 notes
  above.

## [1.0.0] and earlier

Legacy releases of the original (Vue/Electron) application:

- **v1.3.3** — new 1080p preset and cancel button; download-dialog progress bar;
  filename sanitization fixes.
- **v1.3.0 / v1.3.1** — format menu and presets.
- **v1.2.0** — download best video + audio via ffmpeg.
- **v1.1.0** — app icons, format choice.
- **v1.0.0** — first release.
- **v2.x** (2.0.0b – 2.2.2) — rewrite to TypeScript/Electron with a queue system,
  playlist option, ffmpeg/youtube-dl management under `AppData/lib`, crash logging, and
  build fixes.
- **3.0.1b / 3.0B** — stray legacy tags that predate the 3.0.0 version bump; cleanup is
  tracked in issue #27.

**Note:** versions 2.0.0b–2.2.2 are legacy Electron-era releases (see above). The `v2.x`
tag lineage was carried over from that era; the current release line starts at 3.0.0.

[Unreleased]: https://github.com/mi222eh/Video-Piper/compare/v3.2.0...HEAD
[3.4.4]: https://github.com/mi222eh/Video-Piper/releases/tag/v3.4.4
[3.4.3]: https://github.com/mi222eh/Video-Piper/releases/tag/v3.4.3
[3.2.0]: https://github.com/mi222eh/Video-Piper/releases/tag/v3.2.0
[3.1.0]: https://github.com/mi222eh/Video-Piper/releases/tag/v3.1.0
[3.0.0]: https://github.com/mi222eh/Video-Piper/releases/tag/v3.0.0
[1.1.0]: https://github.com/mi222eh/Video-Piper/releases/tag/v1.1.0