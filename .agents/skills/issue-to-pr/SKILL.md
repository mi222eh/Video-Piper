---
name: issue-to-pr
description: This skill should be used when the user asks to "pick a GitHub issue", "open a PR from an issue", "do a fix from an issue", "implement issue N", "make a PR for the next thing", or asks to review a PR someone/something opened. Owns the triage → implement → PR → subagent-review loop. Not for pure status/list queries (use gh directly) and not for code-only questions (use the code scouts).
---

# Pick an issue → PR → review

Turn one open GitHub issue into an approved PR that a subagent has reviewed.
Fast, disciplined loop — not a batch job. One issue, one branch, one PR, one review.

## Language

Documentation and GitHub-facing text are always in English: README files,
`docs/`, `AGENTS.md`, PR titles/descriptions, issue text, commit messages, and
release notes. This does NOT change user-facing application strings, which
remain Swedish.

## Prerequisites

- `gh` CLI (Windows: `"C:\Program Files\GitHub CLI\gh.exe"`; it is not on PATH).
  Authenticated as the repo owner; do NOT re-auth.
- `git` on PATH.
- Branch state must be clean before you start: `git status --short` shows no
  uncommitted changes and you are on `master` (or a feature branch you own).

## 1. Pick the issue

```bash
"C:\Program Files\GitHub CLI\gh.exe" issue list --state open --limit 20 --json number,title,labels,assignees --template '{{range .}}#{{.number}}  [{{range .labels}}{{.name}} {{end}}]  {{.title}}{{"\n"}}{{end}}'
```

Triage, don't blind-pick:

- **Skip** issues already closed, already in an open PR, blocked by a decision
  the user hasn't made, or that need a platform-only/device check (e.g. live
  CD burn, streaming on Windows) unless the user says otherwise.
- **Prefer** small, self-contained issues with a concrete acceptance criterion
  (e.g. "remove stray file", "add a test", "fix an accessibility name").
- **Flag, don't silently take** issues whose change is destructive or touches
  the shared default branch — ask the user first.
- Read the issue body before writing any code:

```bash
"C:\Program Files\GitHub CLI\gh.exe" issue view <n> --json title,body,state --template '{{.title}}\n---\n{{.body}}'
```

Confirm the pick with the user in one line (issue number + why) before
implementing — unless the user already named the issue.

## 2. Branch, implement, test

- Branch from `master`: `git checkout master && git checkout -b fix/<slug>`.
  Slug from the issue, e.g. `fix/imapi-stray-interop`.
- Implement the issue's acceptance criteria, nothing more. No drive-by
  refactors. Swedish localization for any user-facing strings.
- **Do NOT push or open the PR before the acceptance criteria pass locally.**
- Tests: this repo's `dotnet test` is flaky (testhost can crash — see
  the known issue). Run the test file(s) that exercise the change; if the
  testhost fails, use the reflection runner or report the block honestly —
  do not claim green.
- Do not touch untracked or never-committed files without a user confirm.

## 3. PR

```bash
git add -p   # stage only your change
git commit
git push -u origin fix/<slug>
"C:\Program Files\GitHub CLI\gh.exe" pr create --base master --head fix/<slug> --title "<type>: <short summary>" --body "$(cat <<'EOF'
Closes #<n>

## What
<1-3 bullets>

## Acceptance
- [x] <criterion> — <how verified>
- [ ] <criterion> — <why not / what remains>
EOF
)"
```

- Title: conventional commit (`feat:`, `fix:`, `chore:`, `test:`).
- Body: `Closes #<n>` + real verification state; unchecked acceptance boxes are
  fine and must be honest.
- Do **not** merge or close the PR yourself. Leave it open for review. Merge
  only on explicit user instruction after an approved review.

## 4. Subagent review (required, after the PR exists)

Spawn a reviewer agent on the PR — do not review your own diff. Pass the PR
number, the issue number, the branch, and the acceptance criteria. Ask the
reviewer for a findings list with severity, file references, and a verdict
(approve / request changes). Have the reviewer verify the PR actually does
what the issue asks, not just that the diff exists.

If findings are real, fix them on the same branch (new commit), re-push, and
re-run the review or note the delta. Do not silence or ignore findings by
editing them away.

## 5. Hand back

Report: issue → branch → PR URL → review verdict → remaining unchecked
acceptance items → anything the user must do (merge, live check, decision).
Do not merge. Do not close the issue (the PR's `Closes #` handles that on merge).

## Notes & caveats

- Do not delete branches or push to `master` without explicit user approval.
- `imapi_interop.cs`-style untracked strays: never delete without a user confirm.
- gh notifications/hints (e.g. `gh event listen` hints) are noise — ignore.
- If the issue requires a user-side decision (delete vs move, audio vs data
  CD, etc.), stop at the branch step and ask.
