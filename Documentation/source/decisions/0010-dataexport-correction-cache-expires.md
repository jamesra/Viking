# 0010. DataExport's cached residual field and Scale expire

Status: accepted
Date: 2026-12-16
Decision id: D-ResidualFieldNullCacheSticky, viking-server-improve-loop

## Context

DataExport made its morphology residual-field cache process-wide (commit 8a89c53a). The loader turns a correction
service that is down into "no field" and falls back to `Corrections:RootDirectory`, so an outage at the first export
was cached as "no field" until DataExport restarted, and a correction set published after startup was never seen
without a restart. Options:

- A: cache "no field" only when no service is configured or the service answered without lattices; a transport
  failure is not cached and the next export retries;
- B: also expire the cached field (and the Scale) after a time to live, or on a `Corrections:Refresh` request, so a
  newly published set is seen without a restart;
- C: keep it (restart DataExport after publishing a set or after an outage at the first export).

## Decision

Option B.

> "B"
>
> — James Anderson, review site q002077, 2026-12-16

Built as a time to live only (commit c98074b16): `MorphologyExportCache.Lifetime`, 10 minutes, for both values. A failed load is still
not cached, and an expired value whose reload fails is not served stale.

## Consequences

- A correction set published, or a correction service that comes back, after DataExport started reaches exports within
  10 minutes, with no restart (`Servers/DataExport/QUICK_START.md`, Caching).
- Exports reload the Scale and the field once every 10 minutes; a correction service outage at that moment gives
  uncorrected exports for up to 10 minutes.
- Follow-up, not built: the refresh request. An endpoint that drops the cache needs its own decision on who may call
  it; the expiry already removes the restart.
