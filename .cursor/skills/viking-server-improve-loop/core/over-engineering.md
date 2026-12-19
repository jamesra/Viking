<!-- GENERATED from agent-config/improve-loop-core/over-engineering.md by sync_improve_loop_core.py. Edit the canonical file there, then re-sync. -->

# Over-engineering: find it and remove it

Over-engineering is one source of candidates. The loop's Priority order decides when it is taken: a higher-priority
issue (a bug likely in real use, an answered decision) goes first, and a wake removes at most one instance. The aim is
fewer parts doing the same job.

## What to look for
- Options, flags and settings nobody uses: no user report asks for them, and every caller passes the default.
- Layers, interfaces, wrappers or caches with one caller.
- Two code paths that do the same thing.
- Code paths for cases that no longer occur (there is one installation; no legacy support).
- Configuration read in two places.
- Features no user or report asked for.
- Tests that exercise only their own mocks.

## How to measure
Count lines, files, settings and options before and after, and put the counts in the commit message and the ledger
entry. A change qualifies when it leaves fewer parts with the same behaviour.

## How to change it
- Delete what the change leaves unused, in the same commit.
- One change per commit.
- Behaviour stays the same, unless fixing a user-visible bug is the point of the change.
- Run the whole test project before and after.
- A change that touches stored data, annotation or registration geometry, or hotkeys becomes a decision for James.

## Before adding anything
Apply the simplicity-and-robustness rule (agent-config `claude/rules/simplicity-and-robustness.md`): choose the
simplest design that meets the stated need, and ask "could this be half as long and still do the job?"
