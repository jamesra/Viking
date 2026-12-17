# 0012. Restart with permitted links enforced; fix the client's Flip later

Status: accepted
Date: 2026-12-16
Decision id: D-LinkFlipUnderEnforcement, viking-server-improve-loop

## Context

With permitted structure links enforced in the gRPC annotation service ([0004](0004-enforce-permitted-structure-links.md),
commit 62abcff5), the gRPC client's Flip deletes a link and then creates it reversed. When no `PermittedStructureLink`
row allows the reverse pair, the create is refused and the link is lost (an error is shown). The client also never
checks permitted types before linking, so a refused `LinkStructureAction` fails without telling the user. Options:

- (a) fix the client before the RC1/RC2 services restart: Flip checks that the reverse is permitted first (or creates
  before it deletes), and the link tools check `IsValidStructureLinkTarget` first;
- (b) restart anyway and fix the client later (only gRPC test clients use the RC1/RC2 gRPC services);
- (c) hold enforcement (revert 62abcff5) until the client is fixed.

## Decision

Option (b): no code change now.

> "b"
>
> — James Anderson, review site q002079, 2026-12-16

## Consequences

- The RC1 and RC2 gRPC annotation services may be restarted with enforcement on. Restarting them is the user's step;
  the improvement loop does not restart or deploy servers.
- Until the follow-up lands, flipping a link whose reverse type pair is not permitted deletes the link in the gRPC
  client. Only gRPC test clients are affected; the WCF client and its service are unchanged.
- Follow-up work (option (a)): in the gRPC client, Flip checks that the reverse pair is permitted before it changes
  anything (or creates the reversed link before deleting the old one), and the structure link tools check
  `IsValidStructureLinkTarget` before they send a link, so a refused link is explained instead of failing silently.
