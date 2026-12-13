---
name: session-report
description: Use this skill when the user asks for a report on what was done (a "session report", "what did you do overnight/last week/today", "make a report of the changes"), or asks for an HTML report or a short video/movie of recent work. Produces a self-contained .local/report.html, a gitignored .local/ folder, and a Remotion project that renders a short 1080p movie of the same content.
---

# Session Report

Report the work that landed in a session (overnight, since last report, etc.) as
(1) a good-looking HTML report and (2) a short Remotion video — both under the
gitignored `.local/` folder. Facts only: every number and event in the report must
come from `git log`, `gh issue list`, or `gh pr list` of this repo — never from
memory or guesswork.

## Language

Documentation and GitHub-facing text are always in English: README files,
`docs/`, `AGENTS.md`, PR titles/descriptions, issue text, commit messages, and
release notes. This does NOT change user-facing application strings, which
remain Swedish.

## 1. Gather the facts (before writing anything)

```bash
# commits in the window (adjust --since/--until; include time-of-day)
git log --since="<start>" --pretty='%h %ad %s' --date=format:'%d %H:%M'
# PRs (state all, so merged ones show) with branch + merge time
"C:\Program Files\GitHub CLI\gh.exe" pr list --state all --limit 20 \
  --json number,title,state,mergedAt,headRefName
# issues with closedAt (state all, to list both open and closed)
"C:\Program Files\GitHub CLI\gh.exe" issue list --state all --limit 30 \
  --json number,title,state,closedAt
```

- `gh` is **not on PATH** — use the full path above. Never re-authenticate.
- Group commits into **work streams** (2–5 themes) by subject prefix + PR branch
  name (`fix/burn-…` → Burn hardening, `ci/…` → CI, `a11y/…` → Accessibility…).
- Compute headline stats from the data: PRs merged, issues closed (and how many
  stay open — list *why* each open one stays open; an open issue with no stated
  reason looks abandoned), commit count, test results.
- Record the **verification actually performed** (commands + results). If a check
  is pending (e.g. live hardware), say so explicitly in a warning callout — do not
  present pending verification as done.

## 2. The HTML report — `.local/report.html`

One static file, **no external assets** (no CDN, no fonts, no images). Open
directly in a browser.

**Design language** (adapt the `designer` skill's tokens to web):
- Dark theme default + light theme toggle (persisted in `localStorage`).
- State colors only: success `#22c55e`, warning `#eab308`, error `#ef4444` —
  tinted bg/border variants at ~13%/40% alpha. Accent `#4cc2ff`.
- Radius steps 4 / 8 / 12 px; 4 px spacing grid; **no drop shadows** — surfaces
  are 1 px borders + layered fills. System font stack (Segoe UI Variable →
  system-ui), monospace for hashes/commands/timestamps.

**Layout & UX** (all of it, it is the point):
- Sticky left sidebar (≈248 px): brand block, numbered nav links, theme toggle,
  keyboard hints. Content column ≤ 920 px.
- Sections, in this order: **Overview** (lede + 4 stat cards) → **Timeline**
  (vertical rail, one entry per merge with time + chip + status badge) →
  **Work streams** (2-column card grid, bullet lists) → **Issues** (open table
  with "why it stays open", closed table **filterable by a search input**) →
  **Verification** (green/amber callouts + the exact local commands in a
  `<pre>`) → **Regenerate** (skill + artifact paths).
- UX: top scroll-progress bar, IntersectionObserver scrollspy highlighting the
  active nav item, smooth scrolling with `scroll-padding-top`, back-to-top
  floating button (appears after 600 px), keyboard shortcuts (`1`–`6` jump,
  `T` theme, `Esc` top; ignored while typing in inputs), print stylesheet
  (sidebar/fabs hidden, white background), responsive collapse below 860 px.
- Swedish app strings are quoted in italics (e.g. *"Skivan är inte tom"*); the
  report itself is English.

**Validate after writing** (cheap, no browser needed):
```bash
python -c "<html.parser tag-balance check>"     # no unclosed tags
node -e "new Function(inlineScriptBody)"        # inline JS syntax OK
```

## 3. Gitignore

Add once to the **root** `.gitignore`:
```
# Local per-machine artifacts (session reports, Remotion movie project)
.local/
```
Never commit anything under `.local/`.

## 4. The movie — `.local/remotion/`

A minimal Remotion project (the layout below is known-good):

```
.local/remotion/
├── package.json        # remotion + @remotion/cli ^4, react 18, typescript
├── tsconfig.json       # CommonJS, ES2022, jsx react-jsx, strict
├── remotion.config.ts  # jpeg frames, h264, overwrite output
└── src/
    ├── index.ts        # registerRoot(RemotionRoot)
    ├── Root.tsx        # <Composition id="SessionReport" 1920x1080 @30fps>
    ├── data.ts         # META + STATS + STREAMS — the single content source
    └── SessionReport.tsx
```

`SessionReport.tsx` pattern:
- A `Shell` (dark bg, radial surface gradient, brand chip top-left) and `Fade`
  (spring opacity + translateY, staggerable `delay`) and `CountUp` (spring to a
  number) — everything animates with `spring`, never raw linear tweens.
- One `Sequence` per scene, **contiguous**, sums exactly to `DURATION`
  (`from + durationInFrames` of entry *i* = `from` of entry *i+1*).
- Scene budget for a ~60 s film (1800 frames @ 30 fps): title 5 s · stats 8 s ·
  one 8–9 s scene per work stream (max 4–5 bullets, staggered 9 frames apart) ·
  7 s headline scene (e.g. "0 CI") · verification 4 s · outro **≥ 3 s**
  (anything shorter leaves springs half-finished — a real bug hit in this repo).
- Last scene: summary line + artifact paths as monospace chips.

**Build & render** (long — run `npm install` async, write other things meanwhile):
```bash
cd .local/remotion
npm install --no-audit --no-fund          # first run: minutes
# Render frames (no ffmpeg), then encode with the app-managed ffmpeg:
npx remotion render SessionReport --sequence --image-format png \
  --image-sequence-pattern "[frame].[ext]"
# frames land in out/<CompositionId>/NNNN.png — encode from the file pattern:
"C:/Users/micke/AppData/Local/VideoPiper/Tools/ffmpeg.exe" -y \
  -framerate 30 -i "out/SessionReport/%04d.png" \
  -c:v libx264 -pix_fmt yuv420p -crf 20 -preset medium -movflags +faststart \
  out/session-report.mp4
```
The first run downloads Remotion's Chrome Headless Shell (≈120 MB). Keep the
movie ≤ 90 s. **Do NOT use the plain `npx remotion render … out.mp4` path here**
— it fails in this sandbox (see Pitfalls); the image-sequence + manual-encode
path is the reliable one.

## 5. Report back

Summarize in chat: what the numbers are, where the artifacts live
(`.local/report.html`, `.local/remotion/out/session-report.mp4`), which
verification was actually run, and anything left open with its reason. Do not
commit `.local/` — it stays per-machine.

## Pitfalls (hit on this machine)

- **The direct `npx remotion render … out.mp4` fails in this sandbox.** Remotion
  pipes rendered frames into a bundled/overridden `ffmpeg.exe` that writes a
  `pre-encode.mp4` into `os.tmpdir()`; that child dies with
  `Error opening output … Permission denied` (or `write EOF` / `write EPIPE` for
  the PNG-sequence-to-ffmpeg path). Reproduced: the *same* ffmpeg binary, spawned
  the same way, writes fine in isolation — the block is specific to Remotion's
  frame-pipe spawn. **Working path:** render a PNG **image sequence** (node /
  Chromium write the frames — allowed), then encode with the app-managed ffmpeg
  from the **file pattern** (no stdin pipe):
  ```bash
  npx remotion render SessionReport --sequence --image-format png \
    --image-sequence-pattern "[frame].[ext]"
  "C:/Users/micke/AppData/Local/VideoPiper/Tools/ffmpeg.exe" -y \
    -framerate 30 -i "out/SessionReport/%04d.png" \
    -c:v libx264 -pix_fmt yuv420p -crf 20 -preset medium -movflags +faststart \
    out/session-report.mp4
  ```
  The `--image-sequence-pattern` uses `[frame]`/`[ext]` placeholders (NOT `%04d`);
  it resolves relative to an auto `out/<CompositionId>/` dir, so use a bare
  `[frame].[ext]` and read frames from `out/SessionReport/`.
- **`Config.overrideFfmpegCommand` / `setBinariesDirectory` do not fix the direct
  render.** The override only rewrites args; the binary is resolved from
  `getExecutablePath({type:'ffmpeg', binariesDirectory})`. Swapping in the
  app-managed ffmpeg (`cp -r node_modules/@remotion/compositor-win32-x64-msvc
  ffmpeg-bin` + copy the app `ffmpeg.exe` over it, then
  `Config.setBinariesDirectory(path.resolve(process.cwd(),'ffmpeg-bin'))`) makes
  the binary *resolve* correctly, but Remotion's frame-pipe spawn is still
  sandbox-blocked — so the image-sequence path above is required regardless.
  (`__dirname` does NOT work in the bundled config — use `process.cwd()`.)
- **Remotion's bundled ffmpeg has no filters** (`--disable-filters`): a
  `-f lavfi` sanity check fails with "Filter not found" — expected, not the
  permission problem. Test file writing with the app-managed binary instead.
- **Contiguous scene budget**: `Sequence` `from` values must tile exactly to
  `DURATION`, and the last scene needs ≥ 3 s or its springs end mid-flight.
