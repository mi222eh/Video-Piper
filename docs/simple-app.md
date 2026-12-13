# Video Piper Enkel — user guide

Purpose: what the simple app does, screen by screen, with the actual UI labels.

Video Piper Enkel (`VideoPiperSimple.exe`) is the compact one-off downloader: paste a link,
pick MP3 or MP4, press the download button. There is no library, no search, no player and no
CD burn — those live in the advanced app ([docs/advanced-app.md](advanced-app.md)).
Why the product is two separate apps is documented in the
[architecture spec](simple-and-advanced-modes.md); this page only describes what you see.

## The download page

One fixed-slot column, centered, with a small gear button at the top right. Every slot keeps
the same height in every state (idle, downloading, success, error) — only the content inside
a slot changes, so nothing jumps.

Top to bottom:

- **Saknade verktyg** card — only on first run, while yt-dlp and/or ffmpeg are still being
  installed. Buttons "Hämta yt-dlp" / "Hämta ffmpeg" with a spinner and a status line.
  The app also starts this installation by itself on launch; the card is the visible surface
  for it. See [Tool management](workflows.md#tool-management) for the full story.
- **YouTube Länk** — text field with placeholder `https://www.youtube.com/watch?v=...` and a
  "Klistra in" button that reads the clipboard.
- **Spara till mapp** — read-only field; when empty it shows
  `Standard / Arbetskatalog (Musik)` (the default is your Music folder). "Byt" opens a folder
  picker (the choice is remembered), "Öppna" opens the folder in Explorer.
- **Format** — a toggle: on = `MP3 (ljud)`, off = `MP4 (video)`. The choice is persisted and
  drives the button label below: "Ladda ner MP3" / "Ladda ner MP4".
- **Status slot** — one thin progress bar (indeterminate until the total is known) plus one
  status line. Idle it reads "Klistra in en länk och tryck Ladda ner."; while downloading
  "Initierar..." → "Laddar ner... (N%)" → "Konverterar ljud..."; on success green
  "Nedladdning slutförd"; on error red text; on cancel "Avbruten". An "Avbryt" button appears
  while busy.
- **Action row** — the big accent button ("Ladda ner MP3"/"Ladda ner MP4", busy
  "Laddar ner & konverterar...", retry after an error). On success it becomes a single
  "Öppna fil" button that opens the downloaded file.

Typing a new link after a finished/failed download resets the status slot automatically.

```mermaid
flowchart TD
    A["Länk + format vald"] --> B["Ladda ner MP3 / MP4"]
    B --> C["Laddar ner... N%"]
    C --> D["Konverterar ljud..."]
    D --> E["Nedladdning slutförd — Öppna fil"]
    C --> F["Avbryt — Avbruten"]
    C --> G["Fel — retry with same link"]
```

## Settings page

Open with the gear button (top right) or Ctrl+I. A header with a back button, three pivot
tabs and one card column:

- **Utseende & Video** — "Mörkt läge" toggle, "Upplösning" and "Bildfrekvens" dropdowns
  (defaults for new downloads).
- **Verktyg** — one status row per tool (yt-dlp, ffmpeg): installed version, state-colored
  status line, a per-row refresh button and a "Hämta"/"Uppdatera" button when an update is
  available. Plus one row for the app itself with a "Uppdatera nu" button when an update was
  found. A "Kontrollera alla" icon button in the card header checks everything at once.
  The card subtitle states that updates are checked automatically once per day.
- **Om** — app name, version, and a one-line description.

There is no library/delete-mode card: one-off downloads have no library.

## Window

The window opens at 600×640 and remembers its size between sessions (stored under its own
key, so it never fights with the advanced app's window). Title: "Video Piper Enkel".

Preferences (format, save path, theme, quality) are shared with the advanced app in
`%APPDATA%\VideoPiper\` — changing the theme in one app changes it in both.