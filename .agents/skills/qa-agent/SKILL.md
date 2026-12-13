---
name: qa-agent
description: Use this skill when the user asks for end-to-end (E2E) testing of the Video Piper apps — "test the app", "test the whole app", "whole-app QA campaign", "click around and verify", "take screenshots of every view", "QA pass", "E2E campaign", or after any UI redesign / release that has not been verified by human eyes. Codifies the full QA workflow: a spec/coverage document (.local/qa-spec.md), a detached app launch with SmartScreen auto-dismiss, UIA-driven navigation of every view, per-view screenshots, a text-overflow scan (the user's recurring complaint class), resize checks, a defect log, GitHub issues filed for every confirmed bug (mi222eh/Video-Piper via gh), surgical fixes on a fix/... branch, before/after re-verification, and environment restoration. Covers both apps: advanced VideoPiper (library, search, player, queue, CD burn, settings) and simple VideoPiperSimple (one-off downloader + settings). Includes the reusable harness scripts (UIA tree dump, real-click driver, PrintWindow/BitBlt capture, keyboard driver, resize, overflow scan) and every pitfall hit in the 3.3.0 Studio Black campaign.
---

# Video-Piper QA Agent

Run an end-to-end QA campaign against the **real, running** Video Piper apps
(`video-piper/VideoPiper/` → `VideoPiper.exe` and
`video-piper/VideoPiper.Simple/` → `VideoPiperSimple.exe`; WinUI 3 / Uno, see
`docs/simple-and-advanced-modes.md`). They have only ever been verified by
code/build/unit tests in the past — this skill is how you verify them with
your own eyes (via UIA + screenshots), file GitHub issues for every confirmed
bug, and fix what the user wants fixed. **There is no mode switch any more —
two separate products, test both.**

## Language

Documentation and GitHub-facing text are always in English: README files,
`docs/`, `AGENTS.md`, PR titles/descriptions, issue text, commit messages, and
release notes. This does NOT change user-facing application strings, which
remain Swedish.

## When to use

- After a UI redesign, feature merge, or release that has not been launched by
  human eyes.
- When the user asks to "test the app", "click around and verify", "take
  screenshots", "do an E2E pass", or reports **text overflowing / clipped /
  overlapping** in the UI (this is the recurring complaint class — see the
  overflow scan below).
- Before shipping an installer/release, as the last verification gate.

## The QA agent role

- Spawn a **`good` worker** (general-purpose) pointed at this skill as its
  operating manual. One worker owns the whole campaign.
- **ONE persistent session per campaign.** Follow-up questions, re-tests, and
  fix verification all happen in the *same* session — it already has the app
  context, the seed data, and the harness loaded. Do not respawn per question.
- The worker's job: spec → build → launch → navigate → screenshot → scan →
  defect-log → GitHub issues → fix on a branch (if the user wants in-repo
  fixes) → re-verify → restore the environment.

## Whole-app QA campaign mode

When the user asks for a **whole-app pass** (not a single-surface check), run
the full campaign: **SPEC → test through both apps → GitHub issues → report**.
The harness below (`Process` + tools table) is the execution engine — this
section defines what a campaign adds on top.

### 1. Spec document first

Before touching the app, write **`.local/qa-spec.md`** (gitignored `.local/`,
same convention as the test plan / screenshots): every surface and flow to
test, derived from the user guides (`docs/simple-app.md`,
`docs/advanced-app.md`, `docs/workflows.md`) **cross-checked against the
source** (`MainPage.cs` of each app, the ViewModels) — the guides can lag the
code. The spec is the coverage checklist: **every item gets a result**
recorded in the doc. Minimum coverage:

- **Simple app** (`VideoPiperSimple.exe`) — small, test it FIRST:
  download page (link field + "Klistra in", save-path field + Byt/Öppna,
  MP3/MP4 toggle and the matching button label), every status slot state
  (idle / "Initierar..." / "Laddar ner... (N%)" / "Konverterar ljud..." /
  green success + "Öppna fil" / red error + retry / "Avbruten" via Avbryt),
  the "Saknade verktyg" first-run card, settings (Ctrl+I or gear): Utseende &
  Video, Verktyg, Om, back button. Window: 600×640, remembered size, title
  "Video Piper Enkel".
- **Advanced app** (`VideoPiper.exe`) — every view in the existing process
  template: startup/shell + nav rail, Library (chips, header, rows, empty
  state, "Välj mapp"), Player stage (rest state, transport, kind switch,
  pop-out), Search (omnibox → results → media page → play/download),
  Bränn CD, Inställningar (tool cards, update card, library card, theme),
  queue drawer lifecycle.
- **Shared**: keyboard (advanced: Ctrl+F/Q/I/T — search/queue/settings/theme;
  simple: Ctrl+I), resize ≈900×600 and ≈1600×900, overflow scan (recurring
  complaint class), **prefs sharing** — both apps read/write
  `%APPDATA%\VideoPiper\preferences.json`; a theme or format change in one
  app must be visible in the other.

Mark known/accepted items in the spec (e.g. from open issues) so they are
never re-filed.

### 2. Test through the app

Execute the existing harness (steps 2–9 of `Process`) **app by app: simple
first — it is small — then advanced**. Per spec item, record in
`.local/qa-spec.md`: **PASS/FAIL/BLOCKED**, the screenshot path under
`.local/e2e-shots/`, and the exact interaction steps from the spec. Do not
file issues from memory — every FAIL must cite a spec item and evidence.

### 3. GitHub issues for confirmed bugs

Every confirmed bug becomes a GitHub issue in **`mi222eh/Video-Piper`**
(verified from `git remote -v`):
`"C:\Program Files\GitHub CLI\gh.exe" issue create --repo mi222eh/Video-Piper ...`

- **One bug per issue.** A screenshot showing three problems = three issues.
- **Titles in English**, short imperative/definitive, matching the existing
  convention (check `gh issue list --limit 20 --repo mi222eh/Video-Piper` —
  e.g. "Fix startup crash: VideoPiper.exe exits with 0xC000027b ...").
- **Body template**: what happened / expected / repro steps (the *exact*
  clicks/keystrokes from the spec item) / app + version (VideoPiperSimple vs
  VideoPiper) / screenshot or log evidence (paste the measured value,
  reference the shot path) / severity label if a suitable one exists
  (`gh label list --repo mi222eh/Video-Piper` — existing ones include
  `bug`, `enhancement`, `area:*`).
- **Duplicates**: before creating, run
  `gh issue list --search "<keywords>" --repo mi222eh/Video-Piper`; if the
  bug exists, add a comment with your evidence instead of re-filing.
- **Do NOT file**: items the spec marks known/accepted, cosmetic preferences
  with no rule violation behind them, or anything the user waved off.

### 4. Report back

Summary: spec coverage (**X/Y items passed**, per app), issue numbers filed
(and linked duplicates), the defect log from step 9. The fix-branch workflow
(steps 10–13) remains available for confirmed defects the **user wants fixed
in-repo** — filing issues is the default; fixing is opt-in.

## Harness inventory (`.agents/skills/qa-agent/tools/`)

All scripts derive `$RepoRoot` from `$PSScriptRoot` (they live at
`<repo>/.agents/skill/qa-agent/tools/`) and load `E2E.cs` from their own
directory. Run them from the repo root:
`powershell.exe -NoProfile -ExecutionPolicy Bypass -File .agents/skills/qa-agent/tools/<script>.ps1`.

| Script | What it does |
|---|---|
| `E2E.cs` | Core helper (Add-Type'd by the others): UIA tree dump (`DumpTree`/`Describe` — ControlType, Name, ClassName, BoundingRectangle), real `mouse_event`-style `SendInput` click at coordinates (`Click`), screen capture (`Screenshot` rect / `ScreenshotWindow`), DPI-aware init (`Init` → PER_MONITOR_AWARE_V2 so UIA rects are physical pixels, 1:1 with BitBlt). |
| `run-e2e.ps1` | The workhorse driver. `-Action dump\|click\|shot\|region\|key\|text`. `dump` writes the full UIA tree to `.local/e2e-shots/<Out>`; `click -Arg1 <regex> -Arg2 <offset>` finds elements by a Describe-line regex and clicks the center; `shot -Out <name>` captures the app window; `region -Arg1 x,y,w,h -Arg2 <name>` captures a screen region; `key -Arg1 <SendKeys>` sends keys. |
| `uiapress.ps1` | `-Filter <regex> [-Offset n]` — finds an element and **UIA-Invoke**s it (works reliably on Buttons; see pitfalls for ListViews). |
| `key.ps1` | `-Keys <SendKeys>` — sends keystrokes to the foreground app (e.g. `"lofi{ENTER}"`). |
| `focus-type.ps1` | `-Filter <regex> -Text <string>` — UIA-SetFocus on a matching control, then SendKeys-type the text. |
| `resize.ps1` | `-W <px> -H <px>` — SetWindowPos-resize the app window (for the narrow/wide overflow tests). |
| `overflow-scan2.ps1` | `-Out <name> -MaxW <px>` — dumps every TextBlock wider than `MaxW` (overflow heuristic; see below). |
| `dismiss-dialog.ps1` | Polls for SmartScreen / "Windows protected your PC" / "Open File - Security Warning" dialogs and auto-dismisses them (Enter on the default button). |
| `launch-once.ps1` | Detached launch: kills stray instances, `Unblock-File`s the publish exes, starts the app, polls ~12 s for a SmartScreen dialog and dismisses it, prints PID/HWND/Title. |
| `seed.json` | Template library index (`<SEED_LIBRARY_ROOT>` placeholder — replace with your temp seed dir). See "Seed data" below. |

## Process (the campaign, in order)

1. **Test plan first.** Write `.local/e2e-test-plan.md` (gitignored) — a
   checklist of every view/interaction, each with steps + expected result +
   pass/fail slot + screenshot path. For whole-app campaigns this step is
   superseded by `.local/qa-spec.md` (see **Whole-app QA campaign mode**).
   Template areas (regenerate per app state):
   - **Startup / shell** — window appears, theme applies, no crash; nav rail
     items; title strip (tool pill, queue icon, theme toggle).
   - **Library** — section chips + counts, collection header (sort, folder
     chip), item rows (thumbnail, title, status, kind chip), empty states,
     "Välj mapp" flow.
   - **Player stage** — rest state ("Inget spelas nu"), select an item →
     title/subtitle/source badge, transport (play/pause, seek, time, mute),
     MP3/MP4 kind switch, pop-out/close. Streaming test if network allows
     (buffering overlay, seek-while-streaming).
   - **Pop-out** — open, play, **close while playing → audio must stop**;
     docked player reappears paused; re-open works.
   - **Search** — omnibox, query → results, click result → media page
     (thumbnail, title, meta, offline badges, Spela/Strömma/Ladda ner), back.
   - **Simple app download page** — covered by campaign §1; test via
     VideoPiperSimple.exe (link field, save path, format toggle, download
     button states).
   - **Bränn CD** — drive combo (likely "no drives"), track list empty state.
   - **Inställningar** — tool cards, app-update card, library card; theme
     toggle light ↔ dark.
   - **Queue drawer** — start a (even failing) download, open drawer, rows +
     log panel + Rensa buttons.
   - **Resize / overflow** — narrow (≈900×600) and wide (≈1600×900); this is
     where text overflow shows. Long-title handling.
   - **Keyboard** — accelerators (Ctrl+F search, Ctrl+Q queue, Ctrl+I
     settings, Ctrl+T theme), Tab order, Enter/Space activation.
2. **Build + publish.** Per app:
   `cd video-piper && dotnet build VideoPiper/VideoPiper.csproj -f net10.0-windows10.0.26100 -c Release`
   (or `VideoPiper.Simple/VideoPiper.Simple.csproj` for the simple app),
   then `dotnet publish ... -c Release -r win-x64 --self-contained false -o publish`.
   Existing per-app publish dirs from `vpp publish`
   (`publish-advanced/`, `publish-simple/`) can be reused instead of
   republishing. Check `git status` first — work from a clean base; create
   the fix branch (`fix/e2e-defects`) before touching code.
   **`launch-once.ps1` currently launches the advanced exe**
   (`video-piper/publish/VideoPiper.exe`); for the simple app use the
   `cmd.exe /c start "" VideoPiperSimple.exe` detached-launch pattern below
   (or extend the script with an exe parameter).
3. **Seed data (optional but recommended; advanced app only).** Back up the
   user's `%APPDATA%\VideoPiper\preferences.json` first. Create a temp
   library root (e.g. `D:\e2e-library`) with a few media files and a
   `.videopiper/library.json` built from `tools/seed.json` (replace
   `<SEED_LIBRARY_ROOT>`), including at least one **very long title** item
   (150+ chars — the overflow canary) and one **missing-file** item. Point
   `preferences.json` `LibraryRoot` at it. The file is **shared by both
   apps** (one cross-process mutex) — restore it at the end, no matter which
   app you tested.
4. **Launch** with `launch-once.ps1` (unblock + SmartScreen auto-dismiss +
   detached; advanced exe only — see step 2 for the simple app). Verify the
   PID is alive after ~10 s.
4b. **Rebuild + restart the app after every code fix** (step 10) so the
    re-verification in step 11 actually runs the fixed binary — a rebuild
    without relaunch tests the old process and silently "passes" nothing.
5. **Navigate every view** via `uiapress.ps1` (UIA Invoke on nav-rail Buttons)
   and **screenshot each view/state** to `.local/e2e-shots/`, named per test
   (`01-startup.png`, `02-library.png`, …).
6. **Overflow scan** (the user's recurring complaint): for every visible text
   element, check it does not spill its container. `overflow-scan2.ps1` flags
   TextBlocks wider than a threshold; cross-check visually in the screenshots
   (zoom into regions with `run-e2e.ps1 -Action region`). Look for: text over
   borders, rows taller than intended, chips/labels wrapping ugly, nav-rail
   labels clipping, title-strip pill squeezing, player-stage meta under
   buttons, section-chip counts overflowing, dialog text clipping.
7. **Resize** to ≈900×600 and ≈1600×900 (`resize.ps1`), re-screenshot every
   view at each size.
8. **Keyboard**: accelerators, Tab order, Enter/Space on rows/buttons.
9. **Defect log**: every defect with view, element, screenshot path, measured
   evidence, severity.
10. **Fix** confirmed defects surgically on the `fix/...` branch, following
    the `designer` skill conventions (Vp* tokens, radii 4/8/12, 4px grid,
    Swedish strings, tooltips + AutomationProperties.Name on icon-only
    buttons). This step is opt-in for campaign mode: file GitHub issues
    (campaign §3) and fix only what the user asks for.
11. **Re-verify**: rebuild, relaunch, re-screenshot the fixed views
    (before/after), re-run the reflection suite
    (`dotnet fsi <RunTests2.fsx> video-piper/tests/VideoPiper.Tests/bin/Release/net10.0/VideoPiper.Tests.dll`).
    The suite's expected pass count drifts as tests are added — trust the
    runner's summary, not a hardcoded number.
11b. **File GitHub issues for every confirmed bug** (campaign §3) before
     or while fixing — an issue per defect, deduplicated against existing
     issues first.
12. **Restore the environment**: restore `preferences.json` from the backup,
    kill **both** apps' processes (process names `VideoPiper` and
    `VideoPiperSimple`), remove seed data. Leave the machine clean.
13. **Commit** on the fix branch with a conventional message referencing the
    defects. **Do NOT push / open a PR / merge** unless explicitly told to.

## Report format

- Per-test pass/fail table (from the plan/spec doc — campaign coverage
  **X/Y per app**).
- Screenshot inventory (paths).
- Defect list: severity + evidence (view, element, measurement, screenshot).
- GitHub issues filed: numbers + one-line titles (or "none — no confirmed
  bugs").
- Build + test results after fixes.
- Environment-restored confirmation (prefs back, no stray processes from
  either app).
- Commit log on the fix branch (if fixes were done).

## GitHub issue filing

Campaign rule (details in **Whole-app QA campaign mode §3**): repo
`mi222eh/Video-Piper`, gh at
`"C:\Program Files\GitHub CLI\gh.exe" issue create --repo mi222eh/Video-Piper`.
One bug per issue, English titles matching existing convention, body =
what happened / expected / exact repro steps from the spec / app+version /
evidence / severity label. Deduplicate with
`gh issue list --search ... --repo mi222eh/Video-Piper` and comment on the
existing issue instead of re-filing. Outside campaign mode the standing
rule still applies: **read-only against GitHub unless the task says file.**

## Pitfalls (all hit in the 3.3.0 Studio Black campaign — do not rediscover)

- **UIA mangles Swedish strings.** Through UIA, `ö`→`` ` ``, `å`→`„`, `ä`→`†`
  (e.g. "Inställningar" → "Inst„llningar", "Växla tema" → "V„xla tema").
  **Match with wildcards/regex, never literals** (`"Button \| 'Inst.*llningar'"`,
  `"Text \| '*Laddar*'"`). The Describe output in dumps shows the mangled form —
  filter on the mangled pattern or a stable ASCII substring.
- **`ListView.ItemClick` needs real mouse clicks at BoundingRectangle centers.**
  `SelectionItemPattern.Select()` and `InvokePattern.Invoke()` do **not** fire
  `ItemClick` (they change UIA selection state but never reach the VM). UIA
  `Invoke()` **does** work on `Button`s — use it for nav rail / buttons; use
  `run-e2e.ps1 -Action click` (real `SendInput` mouse) for list rows.
- **WinUI `SelectionMode.None` suppresses `ItemClick`.** A ListView with
  `IsItemClickEnabled(true)` but default `SelectionMode.None` never raises
  ItemClick. Every interactive list needs `.SelectionMode(ListViewSelectionMode.Single)`.
  (This was a real regression in the redesign — D2.)
- **`WrapGrid` APPCRASHES WinUI 3 at startup** (`0xc000027b` in
  Microsoft.UI.Xaml.dll). Never use it for wrapping/chips. Use a horizontal
  `ScrollViewer` (with a bounded-width parent, e.g. a Star-column Grid) or
  explicit column layouts instead.
- **Background bash-job timeouts kill the app's whole process tree.** Never
  launch the app from a short-timeout bash job — the job's death takes the app
  with it. Launch fully detached: `launch-once.ps1` (advanced exe only), or
  `cmd.exe /c start "" VideoPiperSimple.exe` from the publish dir, or
  `nohup … &`. Verify with `tasklist | grep -iE "videopiper"` after (matches
  both exe names). If the app seems gone after a rebuild, suspect an
  un-relaunched stale process (step 4b) before debugging the app.
- **SmartScreen prompts on every launch of the unsigned exe.** `Unblock-File`
  the publish exes first (launch-once.ps1 does this), and run
  `dismiss-dialog.ps1` / the launch wrapper's dismiss poll to auto-click
  "Run anyway". `Add-MpPreference -ExclusionPath` needs **admin** — if it
  fails with access-denied, note it and minimize launches. Never disable
  SmartScreen system-wide.
- **GPU screen capture can come back near-black.** WinUI composition defeats
  some capture methods. Tried in order and working: **PrintWindow with
  `PW_RENDERFULLCONTENT` (0x2)** and **BitBlt/CopyFromScreen from the desktop
  DC** (`E2E.Screenshot`/`ScreenshotWindow`). If a capture is black, switch
  method or capture the monitor region where the window sits.
- **The "phantom App.xaml CRLF diff".** The committed `App.xaml` blob has CRLF
  while `.gitattributes` says `eol=lf` — git shows a byte-identical file as
  modified. Ignore/bypass it (`git checkout -- <file>` is safe; the content is
  unchanged). Do not "fix" it.
- **C# Markup `.Visibility(x => x.Binding(...))` on computed VM properties may
  not re-evaluate.** If overlays stack or states never hide, drive visibility
  from code (`PropertyChanged` → set `.Visibility` directly) instead of the
  markup binding. (This was D1 — the overlay text-soup.)
- **A Grid with no `ColumnDefinitions` stacks its children in one cell.** If a
  label and a badge overlap, check the content Grid actually declares columns
  and each child has `.Grid(column: n)`. (This was D5/D3.)
- **`Add-Type -Path` needs the right `-ReferencedAssemblies`**:
  `@('UIAutomationClient','UIAutomationTypes','PresentationCore','WindowsBase','System.Drawing')`.
  Old PowerShell/csc rejects `using` declarations and expression-bodied members
  in `E2E.cs` — keep it C# 7.0-compatible.
- **The reflection test runner** is at
  `C:/Users/micke/AppData/Local/Temp/RunTests2.fsx` (machine-specific; if
  missing, rebuild an MSTest reflection runner). The expected pass count
  drifts as tests are added — trust the runner's summary.

## Seed data template

`tools/seed.json` is a valid `.videopiper/library.json` with `<SEED_LIBRARY_ROOT>`
placeholders. Copy it, replace the placeholder with your temp seed dir, add real
media files (any `.mp3`/`.mp4` — Windows `.wav` copied to `.mp3` works for UI
tests), and point `preferences.json` `LibraryRoot` at the seed dir. Include a
150+ char title item and a missing-file item to exercise overflow + the
"Filen saknas på disk" state.

## Constraints

- Do NOT touch app code outside an explicit fix task; a QA pass is read-only
  against `video-piper/VideoPiper/**` and `video-piper/VideoPiper.Simple/**`
  until you're fixing a confirmed defect.
- Swedish for any user-facing string you add/change.
- The user's desktop is live: no stray processes, no installers. GitHub
  access is read-only outside campaign mode — filing issues (`gh issue
  create`) only when the task is a whole-app campaign or explicitly says to.
- If the app crashes on launch, capture the crash (Application event log /
  stderr) and report it as a **critical** defect first.