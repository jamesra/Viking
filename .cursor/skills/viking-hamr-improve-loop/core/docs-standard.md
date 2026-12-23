<!-- GENERATED from agent-config/improve-loop-core/docs-standard.md by sync_improve_loop_core.py. Edit the canonical file there, then re-sync. -->

# Documentation standard: create, not only correct

Shared by every improvement loop. The loop's own `docs.md` names its readers, where each kind of page lives, its
terms, its code-doc skills and its repo-specific checks. Read both on every wake that edits code, scripts or docs, and
on every Docs-track scout.

## Code documentation

- Every public type, member, script, command-line entry point and stored database object carries the doc comment the
  loop's `docs.md` names for its language.
- A changed signature, parameter, return value or behavior updates its doc comment in the same commit. A stale
  comment is a bug.
- Keep comments that state a contract, threading rule or edge case. Do not add comments that restate the next line.

## Reader model: Diátaxis

Every user-facing page is one of four kinds, and says only what its kind needs (Procida, *Diátaxis*,
https://diataxis.fr):

| Kind | Reader's need | Shape |
|------|---------------|-------|
| **Tutorial** | learning, by doing, once | a lesson with a guaranteed outcome on real or sample data; no choices, no theory |
| **How-to** | getting one task done | goal in one line, numbered steps with copy-paste commands, a short table of real errors |
| **Reference** | looking something up | complete and terse, in the structure of the thing described (every option, port, setting, RPC), ideally generated |
| **Explanation** | understanding why | concepts, design reasons and trade-offs, with figures; links to the decision records |

A page that mixes kinds is split along the seam. Index pages say which kind each linked page is.

## Where pages go

James Anderson's rule (D1, 2026-12-05): "Middle path. Doc keeps track of what lives where. As topics are pulled
into main page they are removed from old sites. New work by agents is put on umbrella."

- New tutorial, how-to and explanation pages go on the umbrella site: repo jamesra/connectomes-docs
  (`D:\src\git\connectomes-docs`), branch `main`, under `source/`, published to https://connectomes.pitt.edu/. Each
  page declares `page-kind:` (tutorial | how-to | reference | explanation) in its front matter; the build runs with
  `-W` and fails without it.
- Reference for one repo's code (API, settings, CLI options, deploy steps) stays in that repo, next to the code, and
  changes in the same commit as the code.
- Decision records and component-level architecture pages stay in the repo ([decision-records.md](decision-records.md),
  [architecture.md](architecture.md)). Context and container (C4) pages are on the umbrella.
- Moving an existing page to the umbrella: in the same change, remove it from the old site, leave a link to the new
  page, and update `source/reference/what-lives-where.md` (the source of truth for where each topic lives). Or ask
  Docs RC (the documentation editor session) to move it.
- Tissue images in examples and figures come only from volumes listed in `source/reference/example-volumes.md`.
- A loop commits to connectomes-docs only on `main`, by path, in the same wake as the repo change it documents, and
  names the counterpart commit in each message.

## Rules for every page

- **One source of truth.** Link instead of copying. A command, port, path or setting appears in one place only.
- **Verified.** Every documented command, script or code sample is run before committing (gates-core.md Executable doc
  checks). A step that fails is fixed in the same commit.
- **Worked examples.** A how-to or tutorial shows at least one complete example with its real input and output. A
  reference entry for something with non-obvious input gives one example call.
- **Figures.** A concept, pipeline, data flow or coordinate space explained in more than a paragraph has a figure.
  Prefer figures generated from source the repo keeps (Graphviz, Mermaid, PlantUML, a plotting script) over
  hand-drawn images, so they can be regenerated when the code changes.
- **Current.** A change to a command, setting, port, schema or behavior that users see updates the doc that names it
  in the same commit. Remove docs for removed features.
- **No hand-kept counts.** Do not write numbers a command can produce (test counts, tallies, line counts). Give the
  command, or generate the number from the data it summarizes.
- **Short.** A how-to fits one or two screens. A growing page is split by task or cut. No history in user docs; history
  belongs in decision records and the changelog.
- **Consistent terms.** The loop's `docs.md` lists the terms that mean one thing each everywhere.

## Docs-track candidates

The scout looks for these, in this order; the loop's `docs.md` may add its own.

1. **Mismatch:** a doc whose commands, paths, ports, settings or parameters no longer match the files they describe.
2. **Failing doc check:** an entry in `docsBaseline` (broken link, failing doctest, documented command that fails).
3. **Duplication:** the same instructions in two places (merge; link the second).
4. **Missing required doc:** a public type, member, script or database object in a changed area with no doc comment.
5. **No worked example:** a user-facing how-to, tutorial or reference entry with no complete, verified example.
6. **No figure:** a concept or pipeline page explained only in prose (see Figures).
7. **Mixed kind:** a page that mixes tutorial, how-to, reference and explanation; split it.
8. **Missing page kind:** a user-facing feature with a how-to but no reference (or the reverse) when readers need both.
9. **Architecture page drift:** handled by the Architecture track ([architecture.md](architecture.md)).
10. **Hand-kept counts:** replace them with the command or generated text rather than updating the number.
11. **Stale summary files** at a repo root (`*-SUMMARY.md`, `*.plan.md`, upgrade logs): propose archiving or deleting
    them as a decision; never delete them directly.

A docs change is structural when it removes a mismatch or duplication, fixes a failing doc check, fills a missing
required doc, or adds a verified worked example or figure that did not exist. Rewording alone does not count.
