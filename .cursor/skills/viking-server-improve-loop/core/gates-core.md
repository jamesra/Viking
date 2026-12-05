<!-- GENERATED from agent-config/improve-loop-core/gates-core.md by sync_improve_loop_core.py. Edit the canonical file there, then re-sync. -->

# Gates core: what every loop's change must pass

Shared by every improvement loop. Read together with the loop's own `gates.md`, which names the tools, builds, test
projects, language traps and repo rules. Where the two disagree, the loop's `gates.md` wins.

## Accept a change only if all hold

- **Not protected.** The change edits nothing in the loop's `protected.md`.
- **Real callers.** Every generalization serves two or more existing call sites. No code for hypothetical callers.
- **Net simpler.** For refactoring, production code gets shorter, or a rule that lived in several places now lives in
  one. Performance changes may add a little code if the benchmark gain is real and the code stays readable.
- **No new flags.** Do not merge functions with a `bool` or mode parameter that picks between old bodies.
- **Structural, not cosmetic.** Renames, formatting, style changes, attribute- or decorator-only edits and import
  sorting do not count as a wake's change on their own. They may ride along with a structural change in the same
  lines. In docs, a verified worked example or a figure that did not exist counts as structural ([docs-standard.md](docs-standard.md)).
- **Semantics traps checked.** The loop's `gates.md` lists the traps of its language (value equality, copy semantics,
  laziness, async timing, mutable defaults, ...). Check each caller for the trap that applies.
- **Same behavior.** A test pins the old behavior before the edit and passes after it. Bug fixes are the one
  exception; they follow Bug fixes.
- **Reviewable size.** About 300 changed lines at most. Larger work goes to `deferred` with a one-line plan; do a
  smaller slice now if one exists.
- **No new warnings.** Each file the change touches ends with no more compiler or linter warnings than
  `warningBaseline` records for its project. New code is warning-free.
- **Complexity does not grow.** In a file listed in `complexity`, no changed function ends longer than about 60 lines
  or nested deeper than three levels unless it already was, and an already-over function does not get worse. The gate
  never requires a split that neither removes a copy nor reads more easily. Refresh the file's `complexity` entries
  after the commit.
- **Architecture holds.** The dependency-rule check passes with no new violation, and no exemption is added to make
  it pass ([architecture.md](architecture.md)).
- **Builds everywhere it is used.** Every build the loop's `gates.md` names for the touched code, for every target the
  project declares.
- **Documentation.** Follow [docs-standard.md](docs-standard.md): API docs on new or changed code; any user doc that
  names a changed command, setting, port or behavior is updated in the same commit; the executable doc checks pass.

If no candidate passes, revert and add `{ path, category, reason }` to `rejected`. Skip rejected paths later unless the
code around them changed.

## Bug fixes

The loop may fix bugs likely to occur in real use without asking first. A bug qualifies when ordinary use, real data
or real server responses can reach it: crashes and unhandled exceptions on real input, wrong results (off-by-one,
wrong coordinate space, unit mix-ups, culture-sensitive parsing, exact float equality, the math errors below),
resource leaks, and concurrency defects (races, blocking waits on a UI or event loop, swallowed exceptions). Bugs that
need contrived input, or that sit only in dead or test-only code, are not worth a wake; log them in `rejected`.

1. Reproduce it first with a test that fails on the current code. Prefer a property test that generates the inputs
   that trigger it. Commit the test only if it passes after the fix; never commit a failing test.
2. Make the smallest fix that turns the test green without breaking other tests. The other gates still apply.
3. Fix only the defect. A fix that would change user-visible behavior beyond removing the defect (UI flow, defaults,
   what gets saved) becomes a decision instead.
4. Record a user-visible fix where the loop's `gates.md` says (a changelog line, a release note).
5. A bug in a protected area, or one that cannot be reproduced outside a UI or live server, becomes a proposal with
   the evidence and the likely fix.
6. **Sweep for siblings.** Name the defect's pattern in one line (the loop's `categories.md` Bug patterns; add it if
   new). Search the loop's paths for other instances and add each hit to `deferred` with file, line and pattern. Fix
   only the wake's instance.

## Math and precision

This is scientific code: geometry, transforms and measurements feed research results. A math or precision error
counts as a bug likely in real use whenever real data can reach it. Check types against the magnitudes they hold.

Errors to look for: integer division or overflow where a real or wide result is meant; truncation where floor is
meant, modulo of negative numbers, banker's rounding where away-from-zero is meant; degrees versus radians; swapped
x/y or row/column; a wrong coordinate space or missing unit conversion; catastrophic cancellation; normalizing a
zero vector or inverting a singular transform, and NaN or infinity spreading silently; long sums that drift; lossy
precision round trips (narrowed for one parameter, widened again by the next step). Narrow once, at the true
boundary where the lower precision is consumed, and check or clamp there.

Comparisons use a relative or ULP-based tolerance sized to the data, never a fixed absolute epsilon across
magnitudes; name the constant and say where its value comes from. Changing a numeric type in a serialized,
persisted or wire format is a format change: write a proposal.

## Test coverage

Every change is covered by a test that would fail if the change were wrong.

1. **Property tests** are the default (the loop's `gates.md` names the library). Good properties: round trips,
   invariants, old-versus-new equivalence on generated inputs, agreement with a slow, obviously correct reference.
   For numerical code, generate values across the real magnitude range, include near-degenerate cases and NaN or
   infinity where the input can hold them, and assert with tolerances derived from the data's precision.
2. **Example tests** when a property would only restate the code, or for one known regression input, kept next to
   the property that generalizes it.
3. **Every member of a closed set gets classified.** When code depends on a fixed list (RPCs of a service, enum
   values, command types, file formats), the test enumerates the whole set and fails for a member placed in no
   named group.
4. **Documented guarantees are tested.** "Never throws", "thread-safe", "all-or-nothing", "idempotent",
   "order-preserving" or a complexity bound needs a test that would fail if the promise broke. If the promise is
   false and the code cannot keep it, fix the doc in the same commit.
5. **Batch and boundary inputs.** A change to anything that takes a list is tested with an empty list, a repeated
   item, a self-reference where an item can name itself, one invalid item in an otherwise valid batch, and the
   largest size real use reaches.

A test-only wake picks untested code from hotspots first, and counts toward publish only if the test would have
caught a real defect. Every new or changed test goes through the Mutation check.

## Baselines

At launch and with each daily report, record the baselines below. Do not fix a baseline failure unless it is the
wake's chosen candidate.

- **Tests.** Run every test project in scope once; record failing tests in `baselineFailures`. Re-run failures once;
  a test that passes on the re-run goes in `flaky`.
- **Builds.** Every build the loop's `gates.md` names; record each failing project and target, with its first error,
  in `buildBaseline`. A failure that predates the run is a candidate of its own, ranked above other work.
- **Warnings.** Warning or lint counts per project in `warningBaseline`. A loop whose tools count per file (ruff,
  pyright, radon) may record per-file counts instead, under the keys its `gates.md` names; the gates "No new
  warnings" and "Complexity does not grow" then read those keys.
- **Docs checks.** The executable doc checks below; record failures in `docsBaseline`.
- **Architecture.** Rebuild the dependency graph and run the rule check ([architecture.md](architecture.md)); record
  violations in `architecture.violations`.

"Green" means no failure outside the recorded baselines and `flaky`, and no project with more warnings than its
baseline.

## Executable doc checks

A docs change, and any change that touches a file a doc names, runs the checks that apply (the loop's `gates.md`
gives the commands):

- **Link check** (Sphinx `linkcheck`, or the repo's equivalent) on the changed pages: no new broken link.
- **Doctest** where the docs hold runnable snippets (Sphinx `doctest`, Python `--doctest-modules`).
- **Documented commands run.** Every command, script or code sample the change adds or edits is run once against the
  test setup the loop's `gates.md` names, and its output checked against what the doc says. A step that fails is fixed
  in the same commit. A command that cannot run in a wake (needs production, a GPU, a person) is marked in the doc as
  not checked by the loop, with the reason.

## Mutation check

When a wake adds or changes tests, run the mutation tool the loop's `gates.md` names, scoped to the changed
production file. Mutants on changed lines that survive must be killed by a stronger test, or listed in the commit
message as equivalent with one line of reasoning. Run it only on a tree with no other uncommitted changes in that
project; stop after about 15 minutes and record `mutation: not run (time)`. When the tool cannot run or matches
nothing, mutate by hand: apply each mutant to the changed lines, run the covering tests, revert, and list every
mutant and its result in the commit message.

The reviewer of a high-risk commit reruns the check without relying on the implementer's results. A mutant reported
killed that survives is a gate violation: the reviewer adds the missing test in a follow-up commit.

## Benchmarking performance changes

Every performance change needs before and after numbers from the benchmark tool the loop's `gates.md` names; without
them, do not commit it. Use realistic inputs (real fixtures and real sizes), the old code as the baseline in the same
run, and the runtime the production caller uses. Accept only a statistically significant gain of at least 5% in time
or 20% in allocations with no regression on the other; re-run a marginal result with more iterations. Note whether
the machine was loaded during the run; a loaded result gets one re-run. Keep each accepted benchmark as a regression
check and put the before/after summary in the commit message and the ledger. A benchmark that needs a live server, a
GPU frame loop, UI interaction or more setup than one wake becomes a proposal.

## Before commit and commit

Read the full diff once as a reviewer: callers still compile and behave the same, no comment lost, nothing outside
scope or in protected areas changed. Run the builds, the covering tests, the mutation check, the doc checks that
apply and, for performance changes, the benchmark.

Commit only when green. Stage only the files this wake changed, by path; never `git add -A` or `git add .`, never
stash. If a file the candidate needs already has uncommitted edits the loop did not make, choose another candidate. A
new characterization test may be its own commit just before the change it protects; the pair counts as one change.
The message states what improved, the category and the line delta (plus the benchmark summary for performance
changes). Generate the facts: the line delta from `git diff --cached --shortstat` after staging, and the trailer with
`git commit --trailer "Improvement-Loop: <category>"` (plus the trailers the session requires). A category is a
number or an Architecture id (`A1`-`A4`); anything that reads the trailers (reports, reworked-commit checks) treats it
as a string. Record the shortstat in
the ledger entry's `lineDelta`. On failure, revert and log it; the wake does not count toward publish.

## Decisions

An answered decision is written into the repo as a decision record before the work it unblocks
([decision-records.md](decision-records.md)).
