---
name: issue-organizer
description: This skill should be used when the user asks to "organize the issues", "triage the issues", "clean up the issue tracker", or after a QA campaign filed a batch of issues — it dedupes, labels, closes stale issues, and groups open issues into actionable sets for the Video-Piper repo (mi222eh/Video-Piper).
---

# Issue Organizer

Triage and organize the repo's GitHub issues on demand. Read-only inventory
first; every mutation (close, label, milestone, tracker issue) is proposed to
the user before it is executed.

Repo: `mi222eh/Video-Piper`. Use the GitHub CLI at
`"C:\Program Files\GitHub CLI\gh.exe"` (authenticated; not on PATH — or add it
to PATH first).

## When to use

- The user asks to organize, triage, dedupe, or clean up the issues.
- After a QA campaign filed a batch of issues that need sorting.
- Periodic hygiene: the tracker has accumulated stale or duplicate reports.

## Existing labels

The repo already has these labels — use them, don't invent near-duplicates:

- Default: `bug`, `documentation`, `duplicate`, `enhancement`,
  `good first issue`, `help wanted`, `invalid`, `question`, `wontfix`
- Area: `area:app`, `area:burn`, `area:accessibility`, `area:startup`,
  `area:tooling`, `area:docs`, `area:cleanup`, `area:ci`

If a genuinely new label is needed (e.g. `severity:crash`), propose it and
create it only with user approval — label creation is a repo mutation:

```bash
gh label create "severity:crash" --color "d73a4a" --description "Crashes on launch"
```

## Procedure

1. **Inventory (read-only).** Always re-fetch; never work from a cached list.

   ```bash
   gh issue list --state open --limit 200 \
     --json number,title,labels,assignees,createdAt,comments
   ```

   Group by area using title + labels (the `area:*` labels mostly match app
   surfaces: library/downloads/player → `area:app`, startup crash →
   `area:startup`, CD burning → `area:burn`, a11y → `area:accessibility`).

2. **Dedupe.** For each cluster of similar titles, open both issues and read
   the bodies — title similarity alone is not a duplicate. The canonical issue
   is the oldest or the most detailed one. For each duplicate:

   ```bash
   gh issue close N --comment "Duplicate of #M. Continuing discussion in #M."
   ```

3. **Label.** Apply existing labels where the issue clearly fits:

   ```bash
   gh issue edit N --add-label "area:app"
   ```

   Missing label → propose it (see above), never create silently.

4. **Stale.** Flag issues with no recent activity that are superseded by
   shipped fixes (check `git log` / release notes for the fix). Propose
   closing them with a reason:

   ```bash
   gh issue close N --comment "Superseded by the fix shipped in vX.Y.Z."
   ```

   NEVER auto-close. List the full proposal (issue number, reason, suggested
   comment text) and wait for an explicit yes.

5. **Group into actionable sets.** Present a short table grouping open issues
   by a sensible axis — by app area, by severity (crash/bug/polish), or by
   epic. Example shape:

   | Set | Issues | Theme |
   |-----|--------|-------|
   | Startup | #35, #39 | 0xC000027b crash |
   | App polish | #7, #71 | Playlist UX |

   Optionally create a tracking issue linking the set, with approval:

   ```bash
   gh issue create --title "Epic: finish startup crash fix" \
     --body "Tracks #35, #39." --label "area:startup"
   ```

   Milestones are also fine (`gh api` / repo settings UI) but only on request.

6. **Report.** Summarize what changed: closed issues (with numbers and
   reasons), labels applied, groups formed. Use real issue numbers.

## Safety rules

- Inventory is read-only. Everything else is a mutation: list it as a
  proposal first, execute only after a yes.
- Never delete an issue (gh can't delete them anyway — don't work around it).
- Never close an issue the user authored in the same session without an
  explicit yes.
- One proposal round is enough; don't re-ask for items already approved.

## Anti-patterns

- Re-labeling without reading the issue body.
- Closing based on title similarity alone.
- Organizing from a stale `gh issue list` cache — always re-fetch.
- Creating labels or milestones without asking.
- Closing issues because they look old; age alone is not staleness.