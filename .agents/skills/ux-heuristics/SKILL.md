---
name: ux-heuristics
description: Use this skill for any UI work in Video Piper that is about *deciding* what the UI should look like and do — new views, redesigns, UX audits, "make it look better" / "it feels cluttered" requests, and pre-merge UI review. It codifies the usability heuristics (Nielsen's 10, Gestalt, visual hierarchy, spacing/type/color systems, WCAG 2.1, Fluent 2 / WinUI 3 conventions), a mechanical audit procedure (grep recipes, contrast computation, UIA dump review), and a per-change validation checklist. Complements the `designer` skill — designer covers how this app's design system *looks* (Vp* tokens, radii, C# Markup patterns); ux-heuristics covers how to *judge and drive* design decisions with usability principles. Reach for designer first for tokens/patterns; reach for this skill for hierarchy / IA / heuristic decisions and audits.
---

# Video-Piper UX Heuristics

How to **judge and drive** UI/UX design decisions in the Video-Piper app
(`video-piper/VideoPiper/`, WinUI 3 / Uno, C# Markup). This is the *decision
layer*: it tells you which heuristic governs a change, how to spot a violation,
and how to verify the result mechanically. The visual vocabulary (which token,
which radius, which C# Markup idiom) lives in the **`designer`** skill — use the
two together.

Grounded in the 2026-12 UX research + audit (`.local/ux-research.md`) and the
repo's measured baselines — essential findings are **embedded below**, since the
`.local/` paths are gitignored/per-machine (see Pointers).

## Language

Documentation and GitHub-facing text are always in English: README files,
`docs/`, `AGENTS.md`, PR titles/descriptions, issue text, commit messages, and
release notes. This does NOT change user-facing application strings, which
remain Swedish (see the Swedish-strings rule below).

## When to use

- Building a new view, screen, or feature surface.
- Redesigning a view, or a "make it look better" / "it feels cluttered" request.
- Running a UX audit (heuristic evaluation) of any view.
- Pre-merge review of a change that touches layout, hierarchy, spacing, color, or
  interaction.
- Deciding information architecture — what is the hub, where do actions live,
  what stays persistent (the player).

**Relationship to `designer`:** the two skills split the work — **designer** is
*how this app looks* (Vp* tokens, radii, spacing, type scale, C# Markup +
DataTemplate idioms); **ux-heuristics** (this skill) is *how to decide* (which
heuristic governs the change, how to detect a violation, how to audit and
verify). Order of operations: **decide with ux-heuristics** (what should this
be?), **then render with designer** (which tokens express it?).

## The 10 rules — check every UI change against these

1. **One dominant element per view (figure/ground).** Every view has exactly one
   thing the eye lands on first — Library = the list/grid, Search = the result
   list, Theater = the video, Snabb = the URL field + "Ladda ner". If you can't
   name the figure, the view is wrong. *Audit's worst violation:* a 360 px empty
   player-stage column eating ~30% of the window at all times.
2. **Visible system status.** Every slow operation shows a determinate progress
   bar + percent + a cancel control within ~100 ms of the click. Never a silent
   gap. Match the indicator to the duration: indeterminate ring for fetches,
   determinate % for downloads. Downloads are start-and-walk-away — this is the
   app's core trust contract.
3. **Real-world Swedish words.** The user's language, not the app architecture.
   "Ladda ner", not "Hämta resurs"; "Spela", not "Kör mediaström". Every
   user-facing string is Swedish.
4. **User control & freedom.** The user can always cancel, undo (cheaply), or
   back out — no locked states. Downloads are cancellable + retryable
   ("Avbryt" / "Försök igen"); destructive actions confirm with a *named*
   consequence, not a bare "Är du säker?".
5. **Consistency — one concept, limited placements.** Same action = same label +
   color + glyph everywhere. The same concept appears in a limited number of
   places (ideally one per context). *Audit found* MP3/MP4 represented in four
   places (search-row toggle, player header, selected-flag buttons, the Snabb
   ToggleSwitch) — consolidate to one control per context.
6. **Recognition over recall.** Show options (recent, matching, library) instead
   of forcing the user to remember. Enough per-row context (title, channel,
   duration, format) to identify an item without opening it.
7. **Minimalism — one accent button per view.** Remove everything not needed
   *now*. One primary accent button per view. Overlays / drawers / expandos
   appear when the user asks, not preemptively. *Audit found* five parallel
   "cards" all reporting the same thing (status band, queue drawer, log panel,
   queue-mini, selected block) — collapse into one progressive-disclosure stack.
8. **Gestalt grouping — related controls share a region.** Things that go
   together share a common region (card/section), not just space. Actions sit
   next to what they act on. *Audit:* the Bränn view's action row sits between
   progress and list — move it under the list so the user sees the list while
   choosing. One surface = one focus.
9. **A11y floor.** Min pointer target **32 px** (40 px primary), WCAG text
   contrast **4.5:1** / UI **3:1**, never an icon-only button without an
   accessible name, **4/8 spacing grid**, type scale **≤6 steps**. *Audit found*
   10 px nav labels (WCAG 1.4.5), MinHeight-28 chips breaking the app's own
   32/40/48 ladder, and a white play glyph on accent = **1.88:1**.
10. **Progressive disclosure + motion.** Show detail (logs, advanced filters,
    format choices) when the user asks. 150–300 ms eased transitions on
    visibility changes so state changes feel meaningful. WinUI defaults are
    enough; add a no-motion path (WCAG) before introducing any animation.

The deeper digests — Nielsen's 10 mapped to this app, Gestalt principles,
spacing/type/color systems, WCAG + a verified contrast snippet, Fluent 2
controls, and media-app patterns — live in **`reference.md`** next to this file.

## Audit procedure (summary)

Census the magic numbers, contrast, and automation names; review a live UIA dump
and before/after screenshots. Full recipes + the Python luminance snippet are in
**`reference.md` § Audit procedure**. In one line: *measure, don't eyeball —
every rule above has a grep-able or computable signature.*

## Validation checklist — run for any UI change

- [ ] **Build 0 errors** (`dotnet build video-piper/VideoPiper/VideoPiper.csproj`).
- [ ] **Tests pass** (reflection suite; expect the full green set on master).
- [ ] **Screenshots at 1600×900 AND 900×600** of every touched view (narrow width
      is where overflow shows).
- [ ] **Overflow scan** — no TextBlock spills its container (qa-agent
      `overflow-scan2.ps1`; the user's recurring complaint class).
- [ ] **Contrast spot-check** — any new fg/bg pair clears 4.5:1 (text) / 3:1 (UI);
      use the snippet in `reference.md`.
- [ ] **Automation names** — every new icon-only button has
      `AutomationProperties.Name` (a tooltip alone is not enough for Narrator).
- [ ] **Swedish strings** — every user-facing string is Swedish.

## Repo traps that affect UI work (do not rediscover)

These bite silently — they are the difference between "the markup looks right"
and "the UI works":

- **Never `ThemeResource.Get<Brush>(…)` inside a `.Convert(…)` lambda** — it
  returns a builder, not a `Brush`. Use `new SolidColorBrush(…)` or the runtime
  `BrushFromResource(key, fallback)` lookup. (designer skill, hard rule 3.)
- **`command.RefreshCanExecute()` gotcha** — `RelayCommand.RefreshCanExecute()`
  (`ViewModels/RelayCommand.cs:33`) just raises `CanExecuteChanged`. If you mutate
  state a command's `CanExecute` depends on, you must call it or the button stays
  stuck disabled/enabled. The VMs already do this everywhere — follow the pattern.
- **Cross-VM / cross-template markup bindings fail silently.** A command or
  binding inside an `ItemTemplate` can't reach the page/VM, and
  `RelativeSource AncestorType=…` is rejected by the Uno compiler. Wire
  `ListView.ItemClick` in code-behind instead of an ancestor binding.
- **D1 lesson — code-driven visibility, never a markup visibility binding for
  dynamic layout.** C# Markup `.Visibility(x => x.Binding(...))` on a *computed*
  VM property may not re-evaluate; overlays stack and states never hide (the D1
  text-soup). Drive visibility from code (`PropertyChanged` → set `.Visibility`
  directly), as `SyncStageVisibility` / `SyncTheater` do.
- **`ListView.ItemClick` needs real mouse clicks in E2E.** `Select()` /
  `Invoke()` change selection but never fire `ItemClick`; and
  `SelectionMode.None` suppresses it entirely. Use a real `SendInput` click at the
  row's BoundingRectangle center, and set `SelectionMode(Single)` on interactive
  lists. (qa-agent skill.)

## Pointers

- **`.local/ux-research.md`** — the 2026-12 audit: per-view file:line findings,
  ranked drastic-change list, the 10-rule checklist. **Gitignored / per-machine**
  — essential findings are embedded above; treat the path as a convenience.
- **`.local/ux-baseline/`** — before-state shots + `MANIFEST.md` (incl. G1–G3
  glitches). Same caveat.
- **`designer`** (`.agents/skills/designer/SKILL.md`) — the visual language;
  **`qa-agent`** (`.agents/skills/qa-agent/`) — the E2E harness.
