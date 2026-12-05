<!-- GENERATED from agent-config/improve-loop-core/decision-records.md by sync_improve_loop_core.py. Edit the canonical file there, then re-sync. -->

# Decision records

Shared by every improvement loop. Ledger decisions and their answers live outside the repo (the loop's reports
folder), so they vanish with the run. When a decision is answered, the loop writes a short decision record into the
repo, so the reason outlives the run (Nygard, "Documenting Architecture Decisions", 2011).

## When

- Every decision whose answer has a valid `answerSource` (SKILL.md Decisions) gets a record, written by the wake that
  acts on the answer, in the same commit as the work, or in its own commit just before it when the work spans wakes.
- An answer that rejects every change ("leave it as it is") gets a record too: it stops later wakes from asking again.
- The ledger decision gets `record: "<repo-relative path>"`. `ledger.py brief` lists answered decisions with no
  record in `answeredWithoutRecord`; the scout clears that list before picking other work.
- **Decisions from before a loop adopted records.** A decision answered and acted on before the loop's skill adopted
  this procedure gets a record only when the reason is still useful to a reader of the code (it shaped an API, a rule,
  a format or an exemption); otherwise set `record: "none: predates decision records"`. An old answer with no
  `answerSource` is not an answer (SKILL.md Decisions) and gets no record until it is confirmed.

## Where and how

One folder per repo, inside its Sphinx source root, so the merged documentation site includes the records as they are:

| Repo | Folder |
|------|--------|
| Viking (`dev`) | `Documentation/source/decisions/` |
| Viking-Net4.8 (`Net4.8`) | `Documentation/source/decisions/` |
| nornir (`dev`) | `docs/decisions/` |
| Sam2Trainer (`master`) | `docs/decisions/` (once it has a Sphinx tree) |

Records are Markdown (MyST), `NNNN-short-slug.md`, numbered in order. The folder's `index.md` holds a glob toctree
(`:glob:` over `[0-9]*`), so no one keeps a hand-written list; create it with the first record, and link it from the
site's root toctree. If the repo's Sphinx `conf.py` does not load `myst_parser` yet, adding it is part of the first
record's commit. Records are Explanation pages in the Diátaxis split.

Each record is about one screen:

```text
NNNN. <Title: the decision, as a statement>

Status: accepted | superseded by NNNN | rejected
Date: <ISO date of the answer>
Decision id: <ledger id>, <loop name>

Context
  What forced the choice: the evidence, the constraint, the options that were on the table (one line each).

Decision
  What was chosen, then the user's answer quoted exactly, with its source:
  > "<the user's words>"
  — James Anderson, <chat YYYY-MM-DD | STEERING.md | relayed by <session>, quoted>

Consequences
  What changes now, what becomes harder, what to watch, and the exemptions or follow-up work it creates.
```

Rules:

- Quote only the user's own words, from the answer's recorded source. A summary by a subagent or a peer session is
  not a quote; if the exact words are not on record, write "answer recorded in the ledger as: <answer>" instead.
- Records are never rewritten. A later decision that changes one supersedes it: set the old record's status to
  "superseded by NNNN" and link both ways.
- An exemption to an architecture rule cites its record next to the exemption ([architecture.md](architecture.md)).
- No secrets, personal data beyond the deciding person's name, or internal hostnames that the repo does not already
  name.
