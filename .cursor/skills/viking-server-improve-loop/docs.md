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

| Kind | Where |
|------|-------|
| Tutorial | `Documentation/source/Client/` (annotators), `Documentation/source/deployment/` (a first deploy end to end) |
| How-to | `Documentation/source/deployment/` (one task per page); `Servers/AnnotationDatabase/config-template/README.md` (database setup); `Servers/GrpcAnnotationService/config-template/README.md` (service setup and deploy) |
| Reference | `Documentation/source/server/`, `Documentation/source/developerdocs/grpc/` (RPCs, ports, settings); `README.md` per project (what it is, how to build, where things are) |
| Explanation | `Documentation/source/server/architecture.rst` (the C4 architecture page, [scope.md](scope.md) Architecture); `Documentation/source/decisions/` (decision records) |

Add a file only when none of these fits. Index pages (`toctree.rst`, `index.rst`) say which kind each linked page is.

## Terms

"WCF client", "gRPC client", "annotation database", "gRPC annotation service", "section correction service",
"Identity server" and "segmentation server" mean one thing each everywhere.

## Decision records

`Documentation/source/decisions/NNNN-short-slug.rst`, listed in `Documentation/source/decisions/index.rst` (create both
on first need and link the index from `Documentation/source/index.rst`), per
[core/decision-records.md](core/decision-records.md).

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
