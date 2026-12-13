# Video Piper — workflows

Purpose: end-to-end flows through the two apps, one section per workflow.

Each section below walks one flow from trigger to outcome. UI labels are Swedish and quoted
verbatim; the app screenshots of each surface are in [simple-app.md](simple-app.md) and
[advanced-app.md](advanced-app.md). Build/install commands and the architecture tree live in
the [root README](../README.md) and [project README](../video-piper/README.md) — not repeated
here.

## One-off download (simple app)

The simple app's only job: paste a link, pick MP3/MP4, save. No library, no queue — one
download at a time, straight to a folder you choose.

```mermaid
sequenceDiagram
    participant U as User
    participant App as Video Piper Enkel
    participant YTDLP as yt-dlp
    U->>App: paste link, pick format, press Ladda ner
    App->>YTDLP: spawn with URL + format
    YTDLP-->>App: progress lines
    App-->>U: progress bar + status
    YTDLP-->>App: exit 0
    App-->>U: Nedladdning slutförd — Öppna fil
```

The spawn uses the app-managed `yt-dlp` (never a system binary) and writes into the chosen
folder (default: Music). MP3 runs `-x --audio-format mp3`; MP4 runs the format selector with
`--merge-output-format mp4`. Progress is parsed from yt-dlp's stdout line by line. Exit 0
means success; any non-zero exit or a thrown exception surfaces as a red error line with a
retry button. Cancel kills the whole process tree. Full UI walkthrough in
[simple-app.md](simple-app.md#the-download-page).

## YouTube search → media page → play/download (advanced)

The advanced app's search box ("Sök på YouTube...") has two behaviors depending on what you
type:

- **A plain query** — typing updates the box only. The search itself runs only on **Sök** or
  **Enter** (`RunSearchNowAsync`), which switches the main area to the search section and
  calls `ytsearch20:<query>` through yt-dlp (flat playlist, no downloads). Results appear as
  rows with thumbnails.
- **A URL** — the box detects `http(s)://`, `youtu.be/`, `youtube.com/`, `www.youtube.com/`
  and flips the button to **Ladda ner**. Pressing it queues the URL into the library download
  queue (see next section) instead of searching.

Clicking a result row opens the **media page** (no download yet):

- Thumbnail, title, metadata, and a hint line that adapts to what is already offline.
- **"MP3 offline"** / **"MP4 offline"** badges when a local copy exists.
- **Spela** — plays the offline copy for the chosen format, or streams if absent.
- **Strömma** — forces online streaming even when an offline copy exists (Windows only).
- **Ladda ner ljud** / **Ladda ner video** — queues that single format into the library
  queue. "Ladda ner video" is hidden when the source has no video stream.

```mermaid
flowchart TD
    A["Type query or URL"] --> B{URL?}
    B -- yes --> C["Ladda ner → queue URL"]
    B -- no --> D["Sök / Enter → ytsearch20"]
    D --> E["Result rows"]
    E --> F["Click row → media page"]
    F --> G["Spela / Strömma / Ladda ner ljud / Ladda ner video"]
```

Typing alone never triggers a search and never touches the library filter. The library's own
instant filter is a separate box — see below.

## Local search

The "Sök i biblioteket..." box in the collection header filters already-downloaded items
instantly, with no network call. It is a pure client-side filter over `FilteredItems`; the
section chips (Alla filer / Ljudfiler / Videofiler / Misslyckades) still apply on top.
Clearing the box restores the full collection. This is distinct from the YouTube search box
above, which only runs on Sök/Enter.

## Library download + queue

Every library download — search-result button, URL, retry, missing-file re-download — goes
through one queue. `EnqueueEntries` registers jobs (one slot per video *and* format, so MP3
and MP4 can be queued together), then a single worker drains them one at a time.

```mermaid
stateDiagram-v2
    [*] --> Queued: EnqueueEntries
    Queued --> Downloading: worker picks job
    Downloading --> Complete: exit 0
    Downloading --> Failed: error / cancel
    Failed --> Queued: retry (3 entry points)
    Complete --> [*]
```

Per-item status is visible in three places: the progress card in the bottom band (active
job + "N i kön" badge), the queue drawer (Ctrl+Q, one row per job with live percent and a
per-row log panel), and the "Misslyckades" collection. Failure marks the library item
`Failed` but keeps it in the index for retry.

Three retry entry points, all calling `EnqueueEntries` again:

1. **"Försök igen"** in the "Misslyckades" collection (re-queues every failed item in its
   own format).
2. **"Försök igen"** on the error card in the bottom band (same as above, triggered from the
   error surface).
3. **Per-row retry** in the queue drawer's log panel (re-queues one failed job).

Cancel ("Avbryt" on the progress card) cancels the whole queue CTS: the active job is marked
failed and the rest are drained. The worker restarts automatically if new jobs arrive.

## Playback

Offline-first: if the chosen format's file exists on disk, it plays directly from the local
path. If not, the app streams it.

```mermaid
flowchart LR
    A["Spela / select item"] --> B{File on disk?}
    B -- yes --> C["Local file → player"]
    B -- no --> D["yt-dlp -g → stream URLs"]
    D --> E["ffmpeg → HLS segments + playlist.m3u8"]
    E --> F["Loopback HTTP server → player"]
```

Streaming pipeline (`StreamService`): `yt-dlp -g` resolves the stream URLs, ffmpeg muxes
them into a VOD HLS playlist in a temp folder, and a loopback TCP server serves
`playlist.m3u8` to the Windows media pipeline. One stream at a time; starting a new one
stops the previous. The player shows a "Buffrar..." overlay while the first segment is
ready, and a red error surface if the stream fails. Streaming is Windows-only (the media
stack is WinRT).

**Pop-out** (Windows only): opens a separate window with its own `MediaPlayerElement`. The
docked player pauses; the dock shows "Spelas i eget fönster". Closing the pop-out stops its
player and restores the dock (paused — press play to resume).

**Theater mode**: video playback auto-promotes to fill the main area; "Tillbaka" returns to
browsing. Audio-only playback stays in the bottom bar.

## MP3-reuse for MP4

When you download an MP4 and an MP3 for the same video already exists on disk, the app
skips re-downloading the audio: it downloads **video-only** (`-f <video-only-format>`) and
merges it with the existing MP3 using ffmpeg (`MergeVideoWithMp3Async`). If no separate
video stream exists, yt-dlp fails and the app falls back to a normal full-video download
(no merge). This requires the app-managed ffmpeg. The log line "MP3-fil finns redan —
hämtar endast videodelen..." marks the start of the reuse path.

## Tool management

The app manages its own `yt-dlp` and `ffmpeg` binaries in `%APPDATA%\VideoPiper\Tools\`.
System binaries are never used.

- **First run**: `EnsureToolsAsync` checks for each binary; any missing one is downloaded
  and installed automatically. The simple app surfaces this as the "Saknade verktyg" card;
  the advanced app shows it as a tool-status pill in the title strip.
- **Daily update check**: a background check runs at most once per 24 hours (timestamp
  persisted in `tools.json`). When due, it checks GitHub for the latest release of each tool
  and downloads the update if newer. Failures are silent (best effort).
- **Manual check**: the settings page ("Verktyg" section) has a per-tool refresh button and
  a "Kontrollera alla" header button. Manual checks do NOT update the daily timestamp, so
  they can run as often as you like. Each tool row shows installed version, latest version
  (when newer), and a "Hämta"/"Uppdatera" button.
- **App update**: a separate row per app checks for a newer release of the app itself
  (Velopack). When found, an "Uppdatera nu" button appears; the update is never applied
  automatically.