# User experience: what a new user meets

Read by the scout and the implementer on User experience wakes.

**The user:** a neuroscientist who knows their cell and its ID, has never seen Hamr, and has not read the manual. They want
a mesh in Blender or a figure today.

## The first session

Work through the stages in order; within one, take the problem that stops or misleads the most people first.

| # | Stage | A new user should be able to |
|---|---|---|
| 1 | Install and start | install from the link, start Hamr, and see what it is for and what to do first |
| 2 | Sign in or not | see whether an account is needed for their volume, skip sign-in for a public one, and understand a failed one |
| 3 | Find the cell | pick a volume by name, enter one or more IDs, and be told at once when an ID is wrong, missing or not a cell |
| 4 | Load and mesh | see what is happening, how far it is, and stop it; keep a window that responds |
| 5 | Look | find the cell on screen, turn, zoom and reset the view with the mouse; read what the colours mean |
| 6 | Problems | read what went wrong in plain words, what it means for the mesh, and what to do next |
| 7 | Export | find Save, choose where files go, see where they went, and open the result in Blender the right way up and size |
| 8 | Again | mesh another cell, change a setting and see that it took effect, and come back tomorrow to the same settings |
| 9 | Help | find hotkeys, the manual and the version from inside the window |

## Finding a problem

1. Build the current tree and **run it** on a hidden desktop ([gates.md](gates.md), The window). Go through one stage as the user above would, on RC1 (public). Structure 180 is
   small; 410 is large. Never enter a password: test the signed-out path, and read the code for the rest.
2. Break it on purpose: a wrong ID, an empty box, letters, no network (an endpoint that doesn't answer), a second Mesh
   while one runs, closing the window while meshing, an output folder that can't be written, 100% and 200% display scale.
3. Take a screenshot of what the user sees. That is the evidence in the ledger, and the "before" of the change.
4. Check `STEERING.md` and Hamr questions on the review site: what James said there comes before what the scout found.

## Judging a change

- It removes a step, a question or a surprise. Adding a control is the last resort (new options are James's).
- One term per thing in the window, the manual and the file names. Units are shown. IDs can be copied.
- An error says what happened, to which cell or slice, and the next step. Exception text goes to the log.
- Keyboard and screen reader: every control has a label and a tab order, and no meaning is carried by colour alone.
- Verify in the running window: the "after" screenshot, plus a HamrTests test for any logic (parsing, messages, state).

## With Docs RC

Docs RC writes the getting-started page and the first-run walkthrough and tests the wording on readers. Send it, by
SendMessage, each change to what a user sees in stages 1-9 once it is pushed, with the screenshot. Its findings from
following the walkthrough are candidates, ahead of the scout's own.
