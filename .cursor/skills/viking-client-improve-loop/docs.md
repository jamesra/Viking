# Documentation: the client loop's deltas

Read with [core/docs-standard.md](core/docs-standard.md) (Diátaxis reader model, rules for every page, Docs-track
candidates 1-11) on every wake that edits code, scripts or docs, and by the scout on Docs wakes. This file names the
client's readers, page locations, terms and extra checks.

## Code documentation

C#: load the `csharp-xml-docs` skill. PowerShell: comment-based help (`.SYNOPSIS`, `.DESCRIPTION`, `.PARAMETER`,
`.EXAMPLE`) on every script and exported function. Python: the `python-comments` skill.

## Readers and where pages live

Readers are lab members who run Viking to trace cells and their connections, and developers of the client.

| Kind | Where |
|------|-------|
| New tutorial, how-to and explanation pages | the umbrella site https://connectomes.pitt.edu/: `D:\src\git\connectomes-docs\source\` (branch `main`), each page with `page-kind:` front matter (James, 2026-12-05: new docs from agents go on the umbrella) |
| Client reference (settings, commands, hotkeys, version history) | Sphinx docs in `Documentation/source/Client/`, next to the code |
| What it is, how to build | `README.md` |
| User-visible changes | `VikingChangelog.md` (the `user-changelog` rule) |
| Decision records | `Documentation/source/decisions/NNNN-short-slug.md` (MyST Markdown), listed by a glob toctree in `Documentation/source/decisions/index.md` ([core/decision-records.md](core/decision-records.md)); the first record's commit adds `myst_parser` to `Documentation/source/conf.py` if it is missing |
| Architecture component page | `Documentation/source/Client/architecture.rst`; C4 context and container pages are on the umbrella ([core/architecture.md](core/architecture.md)) |

Moving an existing client page to the umbrella: in the same change, remove it from `Documentation/source/`, leave a link to its new place, and update `connectomes-docs/source/reference/what-lives-where.md` (or ask the docs editor session named in the environment map). Stage by path in each repo.

Reference pages for hotkeys and mouse or pen help come from their `KeyBinding` tables and `HelpEntry` lists (the
`help-entries` rule); generate them rather than copying.

## Terms

"WCF client", "gRPC client", "annotation database" and "gRPC annotation service" mean one thing each everywhere.
Coordinate spaces are "mosaic", "section", "volume" and "screen".

## Client Docs-track candidates (after the core list)

12. **A user-facing command or tool with no worked example:** a menu item, hotkey, command, dialog or export that no
    page shows in use (what to click or press, on what, and the result). Add a how-to with a worked example on a real
    volume, run before committing.
13. **A concept with no figure or screenshot:** registration and transforms, sections and adjacent sections, structure
    links, pen modes, overlapped locations. Add a figure generated from kept source, or a screenshot captured from the
    current build (the `wpf-offscreen-preview` skill for WPF controls), with a caption saying what to look at.

Both are structural (core: a verified worked example or a figure that did not exist).
