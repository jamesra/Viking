0017. Re-apply the fix for saved passwords that contain a pipe character
========================================================================

:Status: accepted
:Date: 2026-10-21
:Decision id: D-cred-pipe, Viking client improvement loop

Context
-------

``WindowsCredentialManager`` stores a saved login as one text value: server URL, user name, password and a timestamp,
joined with ``|``. On load it split the text on ``|``, so a password that contained ``|`` was cut short and the saved
login failed. A fix (``ee955000``) had been reverted. The file is in the protected credentials area, so re-applying it
needed the owner's answer. The options were:

- yes: re-apply ``ee955000`` by reverting the revert.
- no: leave the loader as it was.

Decision
--------

Yes. The answer is recorded in the ledger as:

    yes

-- James Anderson, chat 2026-10-21

Consequences
------------

- ``WindowsCredentialManager`` (the ``Common`` copy and the ``Viking`` NGVV copy) takes the password as the text between
  the first and the second-from-last separator. The server URL and the timestamp never contain ``|``. Malformed text
  throws ``FormatException``. Commit ``d079db0d3``.
- ``WindowsCredentialManagerTests`` in ``CommonTests`` pin the behavior.
- A user name that contains ``|`` is still not handled.
