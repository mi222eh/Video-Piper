# Video Piper — user guide

Purpose: what the advanced app does, area by area, with the actual UI labels.

Video Piper (`VideoPiper.exe`) is the full app: a persistent library, YouTube search with a
media page, a download queue, a player with streaming, and Red Book CD burn. Why the product
is two separate apps is documented in the [architecture spec](simple-and-advanced-modes.md).
Build and install instructions live in the [root README](../README.md); this page is only
about what you see and do in the app.

## Layout

```mermaid
flowchart LR
    rail["Nav rail: Bibliotek, Sök, Bränn CD, Inställningar"]
    strip["Title strip: tool pill, queue, theme"]
    main["Main area: one of four mode views"]
    dock["Bottom band: progress card, error card, player bar"]
    rail --> main
    strip --> main
    main --> dock
```

- **Nav rail** (left, 88 px): "Bibliotek", "Sök", "Bränn CD", "Inställningar". The selected
  item gets an accent tint and a left bar.
- **Title strip** (top): app title, a tool-status pill (green = yt-dlp ready), a queue icon
  with a count badge (opens the queue drawer), and a theme toggle.
- **Main area**: one of four mode views (below).
- **Bottom band** (library mode only): an InfoBar-style progress card, an error card with
  "Försök igen", and the player bar. The queue drawer is an overlay on the right, not part
  of this band.

Keyboard: Ctrl+F focuses the YouTube search box, Ctrl+Q toggles the queue drawer, Ctrl+I
settings, Ctrl+T theme.

## Library view ("Bibliotek")

First launch asks you to pick a library folder ("Välj var ditt bibliotek ska sparas" →
"Välj mapp"). Files are stored as `<root>/<Channel>/<Playlist>/` with an index at
`<root>/.videopiper/library.json` (details in the [project README](../video-piper/README.md)).

**Section chips** switch between collections, each with a live count: "Alla filer",
"Ljudfiler", "Videofiler", "Misslyckades" (failed items, with their own "Försök igen" retry).

**Header row**: section title, sort dropdown ("Nyast först" / "Titel A–Ö" / "Längst först"),
the local filter box "Sök i biblioteket..." (instant, local-only — see
[Local search](workflows.md#local-search)), the library-folder chip ("Byt" / open / sync),
and a list/grid toggle (row cards or a tile grid).

**Item rows** offer a right-click menu: "Spela", "Ladda ner som MP3", "Ladda ner som MP4",
"Öppna mapp", "Ta bort". Deleting asks for confirmation when the delete mode removes files
from disk (see [Settings](#settings) below). A selected item is loaded into the player;
clicking an item does not auto-play.

## Search view ("Sök")

The top search box ("Sök på YouTube...") and the "Sök" button are the only way to trigger a
YouTube search — typing alone never searches (see
[YouTube search workflow](workflows.md#youtube-search----media-page----playdownload-advanced)). If the box holds a URL, the button
becomes "Ladda ner" and the URL is queued into the library download queue instead.

Results are listed with thumbnails. Clicking one opens the **media page**: thumbnail, title,
metadata, "MP3 offline"/"MP4 offline" badges, and actions:

- **Spela** — plays the offline copy if one exists for the chosen format, otherwise streams.
- **Strömma** — forces online streaming even if an offline copy exists (Windows only).
- **Ladda ner ljud** / **Ladda ner video** — queues that format into the library queue.
  "Ladda ner video" is hidden for videos without a video stream.

A hint line explains what is offline and what each button will do.

## Player

The player is a persistent bottom bar plus a video surface. Selecting a library item or
pressing "Spela" loads it; the bar shows thumbnail, title, transport, seek bar, an MP3/MP4
kind switch, volume, and controls for theater mode, pop-out and close.

- **Theater mode**: video playback fills the main area; "Tillbaka" returns to browsing.
  Starting video playback auto-promotes to theater; audio stays in the bar.
- **Pop-out** (Windows only): opens a separate window ("Spelas i eget fönster"); the docked
  player pauses. Closing the pop-out stops playback; the dock stays paused until you press
  play again.
- **Streaming**: when the chosen file is not on disk, the app streams it through a local HLS
  relay (see [Playback](workflows.md#playback)). A loading overlay ("Buffrar...") and error
  surface are shown while/ if the stream fails.
- **Missing file**: if an item's file was deleted/moved, a prompt offers "Ladda ner" or
  "Strömma".

## Download queue

Any download (search result, URL, retry, missing-file re-download) goes through one queue.
The progress card in the bottom band shows the active job and a "N i kön" badge; the queue
drawer (Ctrl+Q or the title-strip icon) lists every job with live per-item progress and a
log panel per row. Failed jobs land in the "Misslyckades" collection. The full lifecycle
(states, retry entry points, cancel) is in
[Library download + queue](workflows.md#library-download--queue).

## CD burn ("Bränn CD")

Lists the library's downloaded MP3 files as burnable tracks (empty state: "Inga spår att
bränna" until you download audio). Pick a drive ("Brännare"), name the disc ("Skivan"),
select tracks ("Välj alla"/"Rensa"), press "Bränn". The disc is written as Red Book audio
CD (44.1 kHz / 16-bit stereo PCM) playable in any CD player; per-track progress and a
result card are shown. Details in the [root README](../README.md).

## Settings

Open with the rail's "Inställningar" or Ctrl+I. Four sections:

- **Verktyg** — yt-dlp and ffmpeg status rows (installed version, check/update buttons),
  plus an app-update row ("Uppdatera nu" when an update is found). "Kontrollera alla" in
  the header. See [Tool management](workflows.md#tool-management).
- **Video & Utseende** — "Mörkt läge" toggle, "Upplösning" and "Bildfrekvens" dropdowns.
- **Bibliotek** — "Ta bort filer vid borttagning" toggle: when on, deleting an item removes
  its media files and empty folders from disk; when off, only the library entry is removed.
- **Om** — app name and description.

## Window

Opens at 1060×740 and remembers its size between sessions (stored under its own key, so it
never fights with the simple app's window). Title: "Video Piper".

Preferences (format, quality, theme, delete mode, library root) are shared with the simple
app in `%APPDATA%\VideoPiper\` — changing the theme in one app changes it in both.