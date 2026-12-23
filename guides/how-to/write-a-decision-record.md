# Write a decision record

Record why the code is the way it is, when a choice between real options was made, so nobody has to ask again or
undo it by accident.

A decision record is a one-screen page in the repository it is about, written when the choice is made and never
rewritten afterwards (Nygard, "Documenting Architecture Decisions", 2011). Scientific reasons (a citation, a formula,
why an algorithm was chosen) go in the repository's `docs/publication_notes.md` instead; a record may link to them.

## When you need one

- A choice between options was made, especially one the maintainer answered: what the code does, what it refuses, a
  format, a rule.
- The answer was "leave it as it is". The record stops the question being asked again.
- A rule gets an exemption, or an architecture test enforces a rule: the record holds the reason, and the code cites
  it.

You do not need one for a plain bug fix, or for a choice that has only one sensible answer.

## Where records go

| Repository (branch) | Folder | Records today |
|---|---|---|
| Viking (`dev`) | `Documentation/source/decisions/` | Yes; also shown on this site under [Viking decision records](https://connectomes.pitt.edu/reference/viking/server/decisions/index.html) |
| Viking (`Net4.8`) | No `decisions/` folder (see below) | Short `D-<Name>` decisions in changelog comments and commit messages |
| Nornir (`dev`) | `docs/decisions/` | None yet |
| Sam2Trainer (`master`) | `docs/decisions/`, once it has a Sphinx tree | None yet |

Records stay in their code repository ([What lives where](https://connectomes.pitt.edu/reference/what-lives-where.html)). This site pulls
Viking `dev`'s records at each build.

**Viking `Net4.8` decisions.** A `D-<Name>` id there is a short label, not a missing record. The record is the
developer comment in `VikingChangelog.md`, or the commit message, that carries the id, with who decided, when and
what, for example:

% check: skip a changelog comment, not a command
```text
<!-- … Decision D-FaultedStosLoad, user, 2026-12-05: keep the abort when a .stos load throws; fix the chained gap. -->
```

The commit that carries it out names the id too (`Flag sections registered through a failed .stos
(D-FaultedStosLoad)`), and so does its port to `dev`.

## Steps

1. Find the next number: one past the highest `NNNN-` file in the folder (`0001` for the first).
2. Create `NNNN-<short-slug>.md`, the slug a few words of the decision, for example
   `0004-enforce-permitted-structure-links.md`.
3. Write it in this shape (copy an existing record, such as Viking's `0004`):

   ```text
   # NNNN. <The decision, as a statement>

   Status: accepted
   Date: <date of the answer, YYYY-MM-DD>
   Decision id: <ledger id>, <loop name>

   ## Context

   What forced the choice: the evidence, the constraint, and the options, one line each.

   ## Decision

   What was chosen, and the maintainer's answer quoted exactly, with where it was given.

   ## Consequences

   What changes now, what becomes harder, what to watch, and any exemptions or follow-up work.
   ```

   - **Title:** the decision itself ("Leave the texture request worker cap at 32"), not the question.
   - **Status:** `accepted`, `rejected`, or `superseded by NNNN`.
   - **Decision id:** the ledger id and loop name when an improvement loop asked the question. Every record so far
     came from a loop; for a decision made elsewhere, name where it was made (for example `chat 2026-12-05`).
   - **Quote** only the maintainer's own words from where they were given. If you have only someone's summary, write
     "answer recorded as: …" instead of a quote.
   - No secrets, no personal data beyond the deciding person's name, and no host names the repository does not
     already show.
4. The first record in a folder also needs:
   - an `index.md` with a glob toctree, so no one keeps a list by hand (copy Viking `dev`'s
     `Documentation/source/decisions/index.md`):

     ````text
     ```{toctree}
     :glob:
     :maxdepth: 1

     [0-9]*
     ```
     ````

   - a link to `decisions/index` from the documentation's root toctree (Viking `dev` has it in `index.rst`);
   - `myst_parser` in that Sphinx `conf.py`'s extensions, if it is not there. Viking `Net4.8`'s `conf.py` does not
     load it; Nornir's does.
5. Where the code carries out the decision (a test, a rule, an exemption), add a comment that cites the record, as
   Viking's architecture tests do:

   ```text
   // Decision record: Documentation/source/decisions/0006-every-project-reference-resolves.md.
   ```

6. Commit the record with the work it describes, or just before it, and name the decision in the commit message.
7. Build the repository's documentation to check the page appears. For Viking `dev`, from the folder that holds the
   checkout, into a folder outside it:

   ```powershell
   python -m pip install sphinx myst-parser sphinxcontrib-httpdomain sphinx-argparse
   python -m sphinx -b html Viking/Documentation/source viking-docs-html
   ```

   The new record is `viking-docs-html/decisions/NNNN-<short-slug>.html`. For Nornir, follow its
   [publishing documentation](https://github.com/jamesra/nornir/blob/dev/docs/development/publishing_documentation.rst)
   page (the packages must be installed first).

## Changing a decision

Do not edit an accepted record. Write a new one, set the old one's status to `superseded by NNNN`, and link the two
both ways. That status line is the only change an old record gets.

## Related pages

- [Make a change that spans repositories](make-a-cross-repo-change.md): where the reason for a change is recorded
  in each repository.
- [Add or change a page on this site](https://github.com/jamesra/connectomes-docs/blob/main/maintenance/how-to/contribute-to-this-site.md): for documentation that belongs here instead.
