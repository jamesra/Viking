# 0002. Leave the texture request worker cap at 32

Status: accepted
Date: 2026-11-23
Decision id: D-TextureWorkerCap, viking-server-improve-loop

## Context

`TextureRequestQueue` (`Clients/Viking/NGVV/Threading/TextureRequestQueue.cs`) starts 32 worker loops, but the
concurrent-request setting accepts up to 256 and the Auto value picks 64-128 for small tiles. Any limit above 32 is
therefore capped at 32 without notice. Options:

- A: start workers up to the configured limit (real HTTP concurrency to the tile server rises for large limits);
- B: keep 32 and clamp the setting and the Auto value to 32;
- C: leave as is.

## Decision

Option C. The answer recorded in the ledger is "C: leave as is" (chat 2026-11-23, James Anderson).

## Consequences

- The cap of 32 stays. A setting above 32 has no further effect; this is known and accepted, not a defect.
- Later improvement wakes do not raise this question again unless the code around it changes.
