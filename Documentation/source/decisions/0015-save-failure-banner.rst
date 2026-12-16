0015. Show failed annotation saves as a throttled banner with Retry; keep the store's retry
===========================================================================================

:Status: accepted
:Date: 2026-10-29
:Decision id: D-SaveFailureNotice, Viking client improvement loop

Context
-------

When an annotation save fails (server unreachable, timeout, a refused edit), the location and structure stores put the changed objects back in their changed set (``StoreBaseWithKey.RestoreChangedObjects``), so the next save sends them again. When the question was asked, about 20 callers ignored ``Save()``'s result and the user was never told. The options were:

- one notice (status bar or banner) that edits failed to save and will be retried; keep the retry.
- check the result in each caller, show the error and revert the local change.
- only delete the dead ``FaultException`` catches and document the retry.
- leave it as it is.

Commit ``6d3f00401`` (2026-12-07, found by a documentation session) later routed every store save through ``AnnotationOverlay.Save*WithMessageBoxOnError``, which opened a modal "Change not saved" box for each failure, and gave most callers a rollback on a false return.

Decision
--------

A banner, shown at most once every 2.5 minutes while saves keep failing; the retry stays. The answer is recorded in the ledger as:

    A, as a banner: show a banner when edits fail to save and will be retried; keep the retry. Show it at most once every 2.5 minutes while saves keep failing, so the user is warned and keeps getting reminded periodically.

-- James Anderson, chat 2026-10-29

Consequences
------------

- ``AnnotationOverlay.SaveWithMessageBoxOnError`` shows ``SectionViewerControl.ShowNoticeBanner`` (hosted on the viewer form, above the view) instead of a modal box. The banner has **Retry** (saves every store now), **Details** (the cause in a copyable box, which the modal box used to hold) and **Dismiss**.
- ``UnsavedChanges.SaveFailureReminder`` decides when it shows: the first failure, then at most once per 2.5 minutes measured from the last showing. A save that leaves no store with pending changes hides the banner and resets the interval; Retry resets it too, so a failed retry is shown at once. ``UnsavedChangesTests`` cover the interval.
- The rollbacks ``6d3f00401`` added stay: a caller that reverts its edit on a failed save still does, and the store then resends the reverted state. Removing them would be the second option above, which was not chosen; the banner's text says only that unsaved changes are sent again.
- Failures that are not store saves keep their modal box (``ShowFaultExceptionMsgBox``): creating a structure or linked location, and a failed undo, which stays on the undo list.
- Clip recording still turns a failed save into a failed step (``State.NoteForRecording``) without a banner. Closing the viewer with pending changes still retries once and asks.
