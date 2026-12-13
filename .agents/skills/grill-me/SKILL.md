---
name: grill-me
description: This skill should be used when the user asks for a plan, a design, a spec, a proposal, or a redesign, or whenever you are about to plan or start implementing a non-trivial task. Before producing any plan, identify every uncertainty, ambiguity, and gap in the request and ask the user clarifying questions first — never guess silently, never present a plan while uncertainties remain unanswered.
---

# Grill-Me

Ask before planning. A plan built on guessed assumptions is a plan that has to
be thrown away. This skill makes uncertainty explicit and resolves it with the
user *before* a plan exists — not after.

## When to use

- The user asks for a plan, design, spec, proposal, or "how should we do X".
- You are about to plan or implement a multi-step or non-trivial change.
- A request has real ambiguity that will change the shape of the result.

**Skip it when:**

- The request is fully specified (target, behavior, constraints all stated).
- The user explicitly waived it: "just do it", "you decide", "no questions".
- It's a trivial, single-step action (typo fix, rename one identifier).

## Procedure

1. **Investigate first.** Resolve everything the repo or tools can answer:
   read the relevant files, grep, run checks. Never ask the user something the
   codebase already answers.
2. **List the remaining uncertainties.** Group them. Only ask what actually
   changes the outcome.
3. **Ask in one focused round.** Batch all questions into a single round —
   use the `ask` tool if the host agent provides one, otherwise plain
   questions in your reply. Prefer concrete multiple-choice over open-ended
   ("Add a `--json` flag? (a) yes, always (b) yes, opt-in (c) no").
4. **Wait.** Do not write the plan until the answers are in. If the user says
   "you decide" for some items, state the chosen default explicitly in the
   plan so it's visible and reviewable.

## What counts as an uncertainty

- Ambiguous scope ("redesign the library" — all views? one view?).
- Conflicting requirements (two stated constraints that can't both hold).
- Missing target files, behavior, or acceptance criteria.
- Irreversible or destructive steps (deletes, migrations, force-pushes).
- Multiple valid designs with meaningfully different outcomes.
- Unstated constraints: platform, version, naming, performance.

If an item can be answered by reading code or running a command, it is NOT an
uncertainty — go find the answer.

## Anti-patterns

- Asking questions the repo can answer.
- Grilling on trivia the user clearly doesn't care about.
- Writing the plan first and grilling afterwards — too late, the assumptions
  are already baked in.
- Grilling after the user explicitly waived it.

## Example

Bad (silent assumption):

> User: "Add export to the library view."
> Agent writes a plan exporting the whole library as JSON.

Good (grill):

> "Export: (a) the full library or only selected rows? (b) JSON or CSV?
> (c) Where should the file go — a picker dialog or a fixed folder?"
