# 0003. Delete stale root summary and plan files

Status: accepted
Date: 2026-11-23
Decision id: D-RootSummaryFiles, viking-server-improve-loop

## Context

The repository root held finished one-off notes: `*-SUMMARY.md` files from past refactorings, `*.plan.md` working
plans, `REFACTORING_ASSESSMENT.md` and Visual Studio `UpgradeLog*.htm` reports. They describe work already merged
and drift from the code. Options: delete (one commit), move to `Documentation/archive`, or keep.

## Decision

Delete them with `git rm`, in one commit. The answer recorded in the ledger is "delete (git rm, one commit)"
(chat 2026-11-23, James Anderson).

## Consequences

- Removed: the 17 tracked root-level files the decision names (the summary, plan and assessment files and
  `UpgradeLog.htm` to `UpgradeLog7.htm`). History keeps them (`git log -- <file>`).
- Out of scope, so kept: the `UpgradeLog*.htm`, `IMPLEMENTATION_SUMMARY.md` and `MODERNIZATION_SUMMARY.md` files in
  `Clients/` and `Servers/` subfolders, which the decision did not name.
- `Everything.sln` listed `DOCKERFILE-RELOCATION-SUMMARY.md` as a solution item; that entry is removed with the file.
