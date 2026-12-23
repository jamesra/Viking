---
name: viking-hamr-improve-loop
description: >-
  Runs a timed improvement loop over Hamr (Viking Mesh), the cell-meshing tool in Clients/Hamr on branch dev: one
  user-experience, bug-fix, test, performance or docs change per wake, checked in the running window, gated by tests
  and committed when green, with a Hamr Test build after every six Hamr commits. Focus: a new user's first session,
  before the first release. Use when James or the Dispatcher asks to run the Hamr improve loop, or a wake payload says
  to follow viking-hamr-improve-loop.
---

# Hamr improvement loop

Hamr loads a cell from the annotations, builds a 3D mesh and exports it. This loop makes it easier to use, and more
reliable, one change per wake.

It works like `viking-server-improve-loop`. Read [that SKILL.md](../viking-server-improve-loop/SKILL.md) for Arguments,
Session and context, Sync, Time box, Launch, Each wake, Steering, Decisions, Ledger and Model routing, and follow them
with the substitutions below. This file and its folder win where they differ.

| In the server loop | Here |
|---|---|
| `/viking-server-improve-loop` in a wake prompt | `/viking-hamr-improve-loop` |
| reports, `STEERING.md`, `.loop\ledger.json` in `...\Automatic Improvement Reports\Server\` | the same names in `...\Automatic Improvement Reports\Hamr\` |
| tracks and `scope.md` | the tracks below |
| `protected.md` | Protected, below |
| `gates.md` | [gates.md](gates.md) |
| `categories.md` | [ux.md](ux.md) for the User experience track; the server file's categories 1-14 and 16-19 for Code |
| `parity.md`, `deploy.md`, mirroring, `parity` in the ledger | not used |
| `countsSincePublish` | one count, `Hamr` |

`core/` holds generated copies of `D:\src\git\agent-config\improve-loop-core`; never edit them. Re-sync with
`python -I D:/src/git/agent-config/improve-loop-core/sync_improve_loop_core.py --target viking-hamr`.

## Tracks

| Track | Paths | What it looks for |
|---|---|---|
| **User experience** | `Clients/Hamr/**`, and the shared controls it shows (`Clients/Viking.UI.WPF`), under Shared code below | [ux.md](ux.md) |
| **Code** | `Clients/Hamr/**` | bugs, untested code, dead weight, duplicates, performance |
| **Docs** | `Documentation/source/Client/hamr.rst`; new tutorials and how-tos through Docs RC | [core/docs-standard.md](core/docs-standard.md); every documented step run in the current build |

While `STEERING.md` says `focus: user experience`, at least three of every four wakes are User experience wakes, worked in
the order of the first session (ux.md). A crash or wrong mesh that a user can reach goes first in any case.

**Shared code.** Hamr also uses MorphologyMesh, AnnotationVizLib, the OData client and the Viking login controls. Change
them only when the cause of a Hamr problem is there, as a high-risk commit that builds and tests every program using
them. For mesh geometry, follow the `contours-to-mesh` and `mesh-difficult-cases` skills. MonogameTestbed stays out of
scope except to keep it building.

**Other sessions.** Before picking a candidate, the scout runs `git status -- Clients/Hamr` and
`git log --since=midnight -- Clients/Hamr`. Files with someone else's uncommitted edits are out of bounds for that wake.
Never stage, revert or build on them.

## Protected (proposal only)

- Sign-in, tokens and stored credentials: `HamrLoginWindow`, `Clients/Viking.UI.WPF/LoginWindow*`, `LoginViewModel.cs`.
- What an exported file holds: `MeshExporter`, units, axes, names and colours in the `.dae`.
- Deep links (`VikingDeeplinkLauncher`), pack ids, feeds and the signed release path.
- Anything an `avoid:` line in `STEERING.md` matches.

## What goes to James

- **Decide yourself:** wording, layout, order, icons, progress and error text, tooltips, and buttons for existing commands
  (his cosmetic-changes rule, 2026-12-17).
- **Ask first:** new options, changed defaults, new or changed hotkeys, removed features, anything that changes the mesh or
  the exported file, and a look he should judge by eye.
- Questions go on the review site with before and after screenshots, through review-kit's client
  (`project viking-server`), one question per decision with a recommendation first. Put the question id in the ledger
  decision. Then work on something else.

## Publish

On the sixth Hamr commit, follow "Hamr Test" in the `deploy-viking-test` skill, with its announcement and at most one test
release a day on weekends and University of Pittsburgh holidays; then set the count to 0. First check that the tree holds
no one else's uncommitted Hamr edits, because the build packs the working tree; if it does, hold the publish. The signed
release is James's.
