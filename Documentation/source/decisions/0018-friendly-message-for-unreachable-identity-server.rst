0018. Show the friendly network message when the identity server is unreachable
===============================================================================

:Status: accepted
:Date: 2026-10-22
:Decision id: D-token-conn, Viking client improvement loop

Context
-------

When the identity server could not be reached, the login dialog showed the generic .NET Framework text "An error
occurred while sending the request." ``TokenErrorHelper`` looked for connectivity keywords only in the outer exception
message, and the real cause ("Unable to connect to the remote server") sits on the inner exception. A fix (``6d187772``)
had been reverted. ``Clients/WCFTokenInjector`` is in the protected authentication area, so re-applying it needed the
owner's answer. The options were:

- yes: re-apply ``6d187772`` by reverting its revert.
- no: leave the helper as it was.

Decision
--------

Yes. The answer is recorded in the ledger as:

    yes

-- James Anderson, chat 2026-10-22

Consequences
------------

- ``TokenErrorHelper`` checks the inner exception message first, so the friendly network message appears. The five
  callers only display the string; no token handling changed. Commit ``26de9f631``.
- ``TokenErrorHelperTests`` in ``WebAnnotationTests`` pin the behavior.
