0002. Clamp concurrent texture requests to the 32-worker texture pool
======================================================================

:Status: accepted
:Date: 2026-10-29
:Decision id: D-TextureWorkerCap, Viking client improvement loop

Context
-------

``TextureRequestQueue`` starts 32 worker loops, but the concurrent-request setting accepted up to 256 and the Auto
value picked 64 or more for small tiles. Any limit above 32 was silently capped at 32, so Viewer Preferences promised
more than the pool could deliver. The loop offered three options:

- A: start workers up to the configured limit (up to 256), which raises real HTTP concurrency to the tile server.
- B: keep 32 and clamp the setting and the Auto value to 32.
- C: leave it as it is.

Decision
--------

Option B. The answer is recorded in the ledger as: "B: keep 32 workers; clamp the concurrent-request setting and its
Auto value to 32 so the UI and docs match." (James Anderson, chat 2026-10-29; not a verbatim quote.)

Consequences
------------

Commit ``ff816f8eb`` implements it. One constant, ``TextureRequestQueue.MaxSupportedWorkers``, holds the pool size.
``SetMaxWorkers``, the Auto value and the Viewer Preferences range all clamp to it, so the dialog never offers a limit
the pool cannot reach. Saved settings stay an integer and are clamped when loaded. To raise the real concurrency later,
change that constant and start more workers; that is a new decision, because it increases load on the tile server.
