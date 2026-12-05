# Documentation: Viking server deltas

Read by the implementer on every wake that edits code, scripts, or docs, and by the scout on Docs wakes, after
[core/docs-standard.md](core/docs-standard.md) (the Diátaxis reader model, the rules for every page, the Docs-track
candidates). This file adds what is specific to Viking; where the two disagree, this file wins.

## Code documentation

C#: load the `csharp-xml-docs` skill. Python: load the `python-comments` skill. PowerShell: comment-based help
(`.SYNOPSIS`, `.DESCRIPTION`, `.PARAMETER`, `.EXAMPLE`) on every script and exported function. SQL: a header comment on
each stored procedure, function, and view stating purpose, parameters, and callers.

## Readers and where pages live

Readers are lab members who run Viking and operators who deploy a database or server.

New tutorial, how-to and explanation pages go on the umbrella site, connectomes-docs
([core/docs-standard.md](core/docs-standard.md) Where pages go). What stays in this repo:

| Kind | Where in Viking |
|------|-----------------|
| Reference | `Documentation/source/server/`, `Documentation/source/developerdocs/grpc/`, `Documentation/source/deployment/` (RPCs, ports, settings, deploy steps); `Servers/AnnotationDatabase/config-template/README.md`, `Servers/GrpcAnnotationService/config-template/README.md`; `README.md` per project |
| Explanation | `Documentation/source/server/architecture.rst` (the component page, [scope.md](scope.md) Architecture); `Documentation/source/decisions/` (decision records) |

Existing Viking tutorials, how-tos and explanations (`Documentation/source/Client/`, parts of `deployment/`) move to
the umbrella only as the core rule says (remove here, link, update `what-lives-where.md`). Add a file only when none
of these fits. Index pages (`toctree.rst`, `index.rst`) say which kind each linked page is.

## Terms

"WCF client", "gRPC client", "annotation database", "gRPC annotation service", "section correction service",
"Identity server" and "segmentation server" mean one thing each everywhere.

## Decision records

`Documentation/source/decisions/NNNN-short-slug.md` (MyST), with the glob-toctree `index.md`, per
[core/decision-records.md](core/decision-records.md). Link the index from `Documentation/source/index.rst`.

## Doc checks

Run from `Documentation/` (Sphinx; extensions in `source/conf.py`):

- **Build:** `python -m sphinx -b html -W --keep-going source build/html` on the changed pages: no new warning.
- **Links:** `python -m sphinx -b linkcheck source build/linkcheck`; record failures in `docsBaseline`. Links into
  hosts the workstation cannot reach (Pitt VLAN) are recorded once as unreachable, not as failures.
- **Doctest:** `sphinx.ext.doctest` is not enabled; Python samples are checked by running them. Enabling it is a
  candidate when a page gains runnable Python.
- **Commands:** run documented commands against the throwaway stack ([gates.md](gates.md) Server, SQL, and gRPC-client
  changes). Commands that need a production host are marked in the page as not checked by the loop.

## Viking-specific checks (Docs track)

In addition to the core list:

- README claims about WCF or gRPC status that disagree with `PARITY.md`.
- Ports, env names and compose service names in docs that differ from the compose files and `deploy/` scripts.
