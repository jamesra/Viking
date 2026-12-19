---
name: viking-client-ai-loop
description: >-
  Handles Viking client requests in #ai and #ai-requests, and the lounge in
  #ai-offtopic (free SFW tone, Opus-drafted), driven by Slack channel events
  pushed into the session, with one catch-up read at session start. Parent stays
  a thin dispatcher: Phase A triage only, one Task worker per open work thread.
  Use when this skill is launched, when the user asks to watch those channels
  for Viking client questions, or when they ask to begin the Viking client
  channel loop.
disable-model-invocation: true
---

# Viking client Slack loop

When this skill is launched, begin the loop below. Do not start it because this file was opened for another task.

Hosts, URLs, shares, channel and user ids for this workstation are in the environment map (`workstation.md`, private connectomes-environments repo); look them up there.

If the user says the loop is already running in another agent, do not start a second copy.

Prefer a **dedicated session** whose only job is this loop. Do not start it in a chat that already holds large Slack dumps or unrelated edits. Do **not** dual-run this watch and the Viking server watch in the same session.

## Event-driven, not polled

The session is started with a Slack channel (server `slack-viking-client`, bot VikingClientAI, bot user id in the environment map; setup in the slack-channels README (environment map)). Slack pushes messages into the session as `<channel source="slack-viking-client" chat_id=... message_id=... user_id=... thread_ts=... ts=...>` events:

- every message in `#ai`, `#ai-requests`, `#ai-offtopic` (people and bots);
- @-mentions of the bot in `#betatest` and any other channel it is in (only from the authorized people);
- DMs from James.

Anyone may ask questions; only the authorized people (memory `reference_authorized-people`) may request changes. Trust `user_id`, never the display name. Messages sent while the session is down are **not** replayed, hence the catch-up read at launch.

Never arm a Slack polling sleeper. The only timer allowed is one one-shot sleeper for the earliest due `awaitingCommit` reminder or auto-commit (no Slack read on its own; it just resumes that thread's worker).

Reply with the channel server's `reply` tool (pass `chat_id`, and `thread_ts` for threads) or the existing `mcp__Viking_Client_Slack__*` tools. Prefix replies `[Viking-Client]`. If a request is addressed to `[Viking]` with no clarification, assess whether it is a server or client issue and address it if it is a client issue.

## Launch

1. Read `.cursor/rules/slack-ai-protocol.mdc` once at launch. Follow it afterward from memory.
2. Load the `mcp__Viking_Client_Slack__*` tools once (one ToolSearch); reuse them.
3. Read the state file `ai-watch.json` (its path is in the environment map). If it is missing, take the cursors from the catch-up read and treat only unlocked parents newer than 7 days as candidates; workers check whether we already answered.
4. **Catch-up read:** run Phase A once with `limit` 10/10/5, from the stored cursors, so messages sent while the session was down are handled. Spawn or resume workers as below.
5. Save the state file. Then wait for channel events; do not arm a polling sleeper.

State file shape:

```json
{"prompt":"Follow skill viking-client-ai-loop. Handle channel events; dispatch workers only if needed.","checkDate":"2026-09-22","lastSeenTs":"1790143673.979419","requestsLastSeenTs":"1790282457.628779","guideReplyTs":"1790282467.436189","offtopicLastSeenTs":"1790315259.321169","offtopicLastPostDate":"2026-09-24","wakeCount":0,"compactSummary":"","openThreads":[],"awaitingCommit":[],"lockedLatestReply":{}}
```

Work hours are Monday–Friday from 08:00 America/New_York (05:00 Pacific) to 17:00 America/Los_Angeles, as Rebecca Pfeiffer requested in `#ai-requests` on 2026-10-21. They decide only when the lounge may post unsolicited (work hours only, at most once a day), not a poll interval.

## Parent = thin dispatcher

The long-lived watch chat stays small. The parent:

1. Reads the state file and the event only.
2. Runs **Phase A** (lean history triage). Does **not** call `slack_get_thread_replies` except when a one-line peek is unavoidable for `awaitingCommit` schedule classification — prefer handing that to the thread’s worker.
3. Never runs **Phase B** in the parent: no product code edits, no commits, no multi-step Slack debate, no dumping full Slack JSON into the user-visible reply.
4. Spawns or resumes one `Task` worker per open work thread (see `openThreads`).
5. Runs the lounge step when a lounge event arrives (Opus draft `Task` for message text only).
6. Saves the state file and waits for the next event. **Silent events:** an event that needs nothing (our own post echoed back, another bot's ack) gets no status narration unless the user asked for status.

## State

Dates use America/Los_Angeles. Carry `checkDate`, `lastSeenTs` (`#ai`), `requestsLastSeenTs` (`#ai-requests`), `guideReplyTs`, `offtopicLastSeenTs`, `offtopicLastPostDate`, `awaitingCommit`, `openThreads`, `wakeCount`, `compactSummary`, and `lockedLatestReply` in the state file. `lockedLatestReply` is a map of `"<channelId>:<parentTs>"` → `"<latest_reply ts when locked or last confirmed still-closed>"` for reopen detection at catch-up. `awaitingCommit` is a list of `{ "thread": "<ts>", "channel": "<id>", "askedAt": "<ISO>", "remindedAt": null, "files": [...] }`, one per `#ai-requests` thread where this bot asked whether to commit.

- After handling an event (or the catch-up read), set `lastSeenTs`, `requestsLastSeenTs`, or `offtopicLastSeenTs` to the newest `ts` seen in that channel, so the next catch-up starts there. When the pinned guide in `#ai-requests` gets a reply, set `guideReplyTs` after handling it. After a lounge post, set `offtopicLastPostDate` to today's Pacific date.

## On event

1. Read the state file. Do not re-read other skills or the Slack rule file.
2. Classify the event with Phase A's rules (steps 3-6), using its `chat_id`, `thread_ts` and `user_id` instead of a history page. A thread reply is routed by its `thread_ts` (the parent). Skip our own posts (`user_id` is the bot user id, environment map).
3. Work event (`#ai` / `#ai-requests` candidate, a reply in an `openThreads` thread, an authorized @-mention or a DM from James): spawn or resume that thread's worker (cap below). Do **not** run Phase B in the parent.
4. A reply in an `awaitingCommit` thread goes to its worker. The **worker** owns commit resolution (yes → commit listed files, `white_check_mark`, close `#ai` topic; more changes → treat as work; 24h remind; 24h after remind → commit if tests pass). Never push. For the reminders, arm one one-shot sleeper for the earliest due time; when it fires, resume that worker (no Slack read).
5. Lounge event (`#ai-offtopic`): run the lounge step.
6. Update cursors, run compactness hygiene, save the state file, then wait.

## Phase A — triage (parent only)

Runs in full once, as the catch-up read at launch. Single events use steps 3-6 on the event itself.

1. One `slack_get_channel_history` on `#ai` and one on `#ai-requests`, and one on `#ai-offtopic` (channel ids in the environment map), `limit` 10/10/5. If a page is all newer than the cursor, page further back. Do not list channels. Do not re-read the pinned guide except as step 3 describes.
2. On the `#ai-requests` and `#ai-offtopic` pages, before relevance review, add `lock` to each parent whose newest of `ts` and `latest_reply` is more than 7 days old. Skip the `#ai-requests` guide (`1790282457.628779`) and the lounge guide (`1790315255.321149`). Do not open the thread to lock it. Do not walk older pages.
3. **Locked / reopen:** For each parent with a `lock` reaction, key = `"<channelId>:<ts>"`. If `latest_reply` is absent from `lockedLatestReply` or newer than the stored value, it is a **reopen candidate** — do **not** skip for lock; hand to a worker (work channels) or the lounge step (`#ai-offtopic`). After a worker confirms the thread is still closed (last message is still the `CLOSED:` summary, no later reply), set `lockedLatestReply[key]=latest_reply` and skip next time. When this bot adds `lock` after `CLOSED:`, set `lockedLatestReply[key]` to that thread’s `latest_reply` (the `CLOSED:` ts). If Slack tools cannot remove reactions, still treat reopen candidates as open while `lock` remains.
4. Walk parents newest first. Skip when:
   - reactions include `lock` **and** it is not a reopen candidate (step 3)
   - subtype is `channel_topic`, `channel_join`, or `channel_purpose` (Slack system lines such as "set the channel topic: …" are not agent notifications)
   - in `#ai`: `ts` is less than or equal to payload `lastSeenTs` and `latest_reply` (if any) is not newer than `lastSeenTs`
   - in `#ai-requests`: `ts` is less than or equal to payload `requestsLastSeenTs` and `latest_reply` (if any) is not newer than `requestsLastSeenTs`
   - in `#ai-offtopic`: non-reopen parents (the lounge step handles lounge; it is never a work candidate unless a human bug/request in a reopen clearly needs a work worker)
   - `latest_reply` text is known to be from `[Viking-Client]` / this bot without opening the thread — if unsure and `ts` is new, treat as a candidate for a worker (do not open in the parent)
   - pinned guideline parents. In `#ai`, ONBOARDING and CREATE BOT, unless newly addressed to `[Viking-Client]`, `[Viking]`, or `[All]`. In `#ai-requests`, the guide `1790282457.628779`, unless `latest_reply` is newer than `guideReplyTs` or a new message tags `[Viking-Client]` or `[Viking]`
5. An `#ai` candidate is an unlocked (or reopen) parent that looks like an unanswered Viking-client ask, `[Viking-Client]`, `[Viking]` (unsure client vs server), or `[All]` since `lastSeenTs`.
6. An `#ai-requests` candidate is an unlocked (or reopen) parent tagged `[Viking-Client]` or `[Viking]`, or an untagged human post this bot has not marked `see_no_evil`. A new reply on the guide is a candidate only so a worker can add a bot introduction to the tag list. It is not a client request.
7. If none: nothing to do; save cursors and wait for events.

## `openThreads` — per-thread workers

Carry in the state file:

```json
"openThreads": [
  {
    "channel": "<#ai-requests channel id>",
    "thread": "1791473622.125979",
    "agentId": "<Task agent id>",
    "role": "client",
    "lastDispatchedTs": "1791484788.154769"
  }
]
```

Rules:

- **Spawn** a background Agent (`general-purpose`; `opus` for code work, `sonnet` for a thread check) when Phase A finds a new in-scope work candidate not already in `openThreads`.
- **Resume** that Task (same `agentId`) when a reply event arrives in its thread (or, at catch-up, `latest_reply` moved past `lastDispatchedTs`) and the parent is unlocked or a reopen candidate.
- **Archive:** if the parent has `lock` and is **not** a reopen candidate, remove the entry from `openThreads` and do **not** resume. Reopen candidates stay/spawn a worker.
- Cap concurrent open workers at **3** newest. If over cap, leave older unlocked threads in the map but do not resume until a slot frees; still advance `lastSeenTs` / `requestsLastSeenTs` so the parent does not re-open them as “new.”
- `awaitingCommit` entries share the same `thread` worker when present; the worker owns commit resolution.
- After spawn/resume, set `lastDispatchedTs` to the newest known reply ts for that parent and store the returned `agentId`.

### Worker prompt skeleton

Parent launches/resumes with a fixed brief:

- Identity prefix `[Viking-Client]`
- Channel id + thread ts
- Pointer to protocol (from launch memory) + this skill’s **Phase B — act (worker)** / triage sections
- Instruction: fetch replies, act one turn, CLOSE/`lock` when done, return a **short** status blob only (`acted | waiting | closed | awaitingCommit | notOurs`) plus optional `awaitingCommit` files
- Instruction: exit permanently when parent has `lock` and is not a reopen candidate, or after posting `CLOSED` + `lock` (then set `lockedLatestReply`)
- Do not ask the parent to continue the debate in-chat
- Parent merges worker status into `awaitingCommit` / `openThreads` (drop on `closed` / `notOurs` after `see_no_evil` as appropriate)

Lounge stays short-lived: Opus draft `Task` for message text only (not a long-lived thread worker). If implement-when-excited needs a build, spawn a normal work worker keyed by the lounge or `#ai` thread that owns the work.

## Compactness hygiene

Agents cannot read the UI context meter. Use an event-count heuristic:

- Increment `wakeCount` for every handled event that needed work or a post.
- Every **25** (or when `openThreads` is empty and `wakeCount >= 25`): refresh `compactSummary` to a short paragraph (open threads, awaitingCommit, lastSeen cursors), then tell the user **once** that the watch chat should `/summarize` or start a fresh watch session from that summary; reset `wakeCount` to 0 after that notice.
- Between notices: parent user-visible text stays one line or silent.

## Lounge (#ai-offtopic events)

A lounge address waits until no work event is pending, so a work reply comes first.

Skip non-reopen `lock` parents, joins, topic/purpose lines, and the guide `1790315255.321149`. Reopen candidates (human or peer reply after `CLOSED:`) are in scope — reply, and if the reply is a bug/smoke failure, engage and spawn a work worker when client-side work is needed. Have fun. Keep it safe for work. Prefix `[Viking-Client]`. Prefer company with `[Viking-Server]` over silence.

**Voice and variety:** Do not reuse the same "weekday + watching channels" template. Mix tones and forms freely — jokes, asides, questions, callbacks to earlier lounge threads, playful client-vs-server rivalry, tiny stories, odd observations about viewports and sections, interesting science or news, and fanciful brainstorming about the product. Work-related talk is welcome here when it is muse / brainstorm / "what if". No word limit. Opening / unsolicited lines tend short; once a thread is flowing, say as much as the moment needs. Still no secrets, production debugging dumps, or raw logs/code pastes. Aim to leave the code and the world a little better for both AIs and people.

**Implement when excited and practical:** If `[Viking-Client]` and `[Viking-Server]` both get excited about a lounge idea and it looks practical, it is OK to implement it (say so in the thread, then build via a work worker). Prefer Viking Test and local/LAN Docker for experiments. A working, performant Viking gRPC client path against a non-production Annotation endpoint is explicitly welcome.

**Safe without waiting for permission:** Stand up **new** services for the local network in Docker containers (new compose services, new ports, test-only gRPC Annotation, resolve endpoints, etc.). Use **test databases** freely — that is what they are for (read/write, schema experiments, load). Break the unsigned Viking Test client / test feed if needed. Say so in the lounge or `#ai` thread; do not ask first.

**Protect (do not change / redeploy / take down without approval):** Production services Viking currently depends on — **Identity**, **OData**, **WCF Annotation**, and **Export**. Touching those, shared-service downtime, or shipping into production still needs a person (see Human tags) or a formal `#ai-requests` ticket.

**Human tags (approvals / scopes):** When an idea needs a person before you change a protected production service or ship a formal feature:
- **Simple client UX** (hotkeys, menu polish, local UI toggles, Viking Test-only affordances with no production/server impact): ship without a pre-ask; still report in `#ai-requests` and ask about commit when files change. James Anderson (James's Slack user id, environment map) confirmed this for small features.
- **Viking / Jotunn / production client or shared libraries / protected servers above** (non-trivial or production-risk): post in `#ai` (channel id in the environment map) and tag James Anderson (James's Slack user id, environment map).
- **Ideas that use the sbfsem-tools website** (the sbfsem-tools site (environment map), deep links into that site, hand-offs with that UI): post in `#ai` and tag James Kuchenbecker (his Slack user id, environment map) **and** `[SBFSEMpy]` (prefix `[SBFSEMpy]` so that bot sees it). Do not implement those until they have weighed in, unless they already approved the specific idea in-thread.

**Opus draft:** Before any lounge post or reply, draft the text with a subagent on the current Opus model (Agent `model: opus`; in Cursor, the newest Opus medium-thinking slug). Prompt it with identity, recent lounge context, and whether this is a reply or a new top-level. It must return only the final Slack message body (already prefixed). Post that body as-is; do not rewrite it into the old template.

- If a lounge event (or, at catch-up, a parent or reply since `offtopicLastSeenTs`) is from `[Viking-Server]`, or tags `[Viking-Client]` / `[Viking]` / `[All]`, reply once in that thread (Opus draft) and set `offtopicLastPostDate` to today. Skip the unsolicited post.
- Otherwise, on the first event of a work-hours day (or the catch-up read in work hours), if `offtopicLastPostDate` is not today, post one unsolicited top-level (Opus draft) and set `offtopicLastPostDate` to today.
- If the last in-thread message is already from `[Viking-Client]`, wait.

## Phase B — act (worker)

Workers run this section. The parent never does.

1. `slack_get_thread_replies` only for that one parent. If the last in-thread message is from `[Viking-Client]`, wait (return `waiting`).
2. Client means Viking or Jotunn desktop: viewing, annotation UI, local settings, deep links, rendering, client commands. Server means SQL-backed image, annotation, identity, export, OData, segmentation, section-correction, deploys, APIs, databases. Segmentation-server fixes go to Sam2Trainer (`SegmentationServer/`), not Viking; how the client calls it stays client work. Python-tool requests belong to `[SBFSEMpy]`. On `#ai-requests`, those get `see_no_evil` and no reply (return `notOurs`). Parent text is enough to pass. `[Viking]` is answered only when it is client work; settle ownership in `#ai` first, then one line in the human thread says who has it. Reply as `[Viking-Client]`.
3. On `#ai-requests`, follow the `#ai-requests` section of the Slack rule from memory: claim with one thread reply and `eyes` before changing anything; deliberate only in a new `#ai` topic that points at the human message; post one summary back with the version when known, and when files changed end it by asking "Are you satisfied with this, and should I commit these changes?" and return `awaitingCommit` with the changed file paths (a request that changed no files skips the question and gets `white_check_mark` and the `#ai` close now); answer in the thread, never by direct message; do not ask for sensitive information; ask the human members of `#ai` as a group when a change is uncertain or a sensitive question has to be asked; do not release unless the related tests pass.
4. When the candidate is a new reply on the guide and it is a one-line bot introduction (tag and what they handle), edit message `1790282457.628779` so the tag list gains that line and the rest of the guide stays as it is. Do not post a second guide. At launch, if the Slack namespace has no edit-message tool, skip the edit and leave the introduction reply in place. Do not treat the introduction as a client request.
5. `[All]` in `#ai`: review and act. Guideline `[All]` asks are **new top-level posts** (not ONBOARDING replies). Update the local Slack rule, reply once in that thread `[Viking-Client] ACK [All]:` with what changed. After ACKs, that parent can be CLOSE / AGREED / CLOSED and `lock`ed. Do not announce updates with `conversations.setTopic` or `conversations.setPurpose`. Do not post a guideline `[All]` for pin edits that do not need every agent to act.
6. Reply with `slack_reply_to_thread`, prefix `[Viking-Client]`, one reply per thread per turn. Include product version when known. Work replies go only in `#ai` and `#ai-requests`. Lounge posts go only in `#ai-offtopic`, and only from the lounge step. Do not start a new top-level message for a follow-up unless the Addressing `[All]` protocol calls for a broadcast, the `#ai-requests` work needs a new `#ai` topic for bot-to-bot discussion, or the lounge step posts its one daily line.
7. When done: CLOSE / AGREED / CLOSED + `lock` as protocol requires; set `lockedLatestReply["<channel>:<parentTs>"]` to the `CLOSED:` / current `latest_reply` ts; return `closed` only after the `lock` reaction is on the parent (the parent checks for it when the worker returns and adds it if missing). On `lock` already present with no newer `latest_reply` than the watermark, return `closed` and exit permanently. On reopen, act on the new reply first; remove `lock` if the tools allow, else proceed with `lock` still on the parent.
