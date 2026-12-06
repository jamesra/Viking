# 0006. Every project reference resolves; dead references are removed

Status: accepted
Date: 2026-12-05
Decision id: D-ArchDanglingRefs, viking-server-improve-loop

## Context

The architecture tests (`ArchitectureTests/`) read every `.csproj` and its `ProjectReference` items. The proposed
rule "every ProjectReference resolves to an existing project" failed on six references:

- `Clients/Jotunn/MonogameWPFLibrary` -> `Clients/MonogameXNAGraphicsShared/Monographics.csproj` (the project moved to
  `Clients/Monographics`, which targets .NET 9 while MonogameWPFLibrary targets .NET Framework 4.8);
- `Clients/Viking/VikingTests` -> `Clients/WCFTokenInjector` (retired with WCF on `dev`; no code in VikingTests uses it);
- `Servers/IdentityServer/source/AspNetIdentity.Tests` -> `AspNetIdentity/AspNetIdentity.csproj`, `Core.Tests`,
  `Core` (none of the three exists);
- `Servers/ConnectomeDataModel` -> `Servers/Libs/EntityFrameworkExtras` (vendored library, outside the graph; the
  file exists).

Options:

- a: remove the five dead references, treat `Servers/Libs` as external, add the rule;
- b: add the rule with the references exempted by name;
- c: drop the rule.

## Decision

Option a. The answer recorded in the ledger is "a: remove the 5 dead ProjectReferences, treat Servers/Libs as
external, add the rule" (James Anderson, chat 2026-12-05, relayed by the Dispatcher session: "135. Option 1").

The five references are removed. `ProjectReferences_AllResolve` fails for any reference whose target is neither a
project in the graph nor an existing file in a folder the graph treats as external (`gRPC_Protos`, `Servers/Libs`,
`Servers/docs`).

## Consequences

- A reference to a moved or deleted project now fails the architecture tests instead of only breaking the build of
  a project nobody builds.
- MonogameWPFLibrary (used only by MorphologyView) and AspNetIdentity.Tests are in no solution and still do not build:
  MonogameWPFLibrary uses `VikingXNAGraphics` types, and AspNetIdentity.Tests derives from a `Core.Tests` base class
  that no longer exists. Reviving or deleting them is a separate decision.
- References into the external folders are checked only for the file's existence; rules about their contents do not
  apply.
