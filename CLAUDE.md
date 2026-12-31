# Viking – instructions for Claude Code

The rules and skills for this repo are authored for Cursor and live in `.cursor/`. They are the single source of
truth; this file links to them instead of copying them, so edits in `.cursor/` apply to both tools.
User-level rules are imported from `~/.claude/CLAUDE.md` (which links `~/.cursor/rules`).

## Always-apply rules (loaded every session)

@.cursor/rules/Solution-Overview.mdc
@.cursor/rules/repo-roles.mdc
@.cursor/rules/commenting-to-build.mdc
@.cursor/rules/user-changelog.mdc
@.cursor/rules/imported/cursor-rules/.cursor/rules/commenting-code.mdc
Slack: post only to `#ai` or `#ai-requests`, and Viking Test release announcements to `#betatest` (`deploy-viking-test`
skill); never `#general` or other human channels. Read the `slack-ai-channel` skill
(`.cursor/skills/slack-ai-channel/SKILL.md`) before posting; the full rule is `.cursor/rules/slack-ai-protocol.mdc`.

## Path-scoped rules (loaded automatically from `.claude/rules/`)

Each `.cursor/rules/**/*.mdc` rule with `globs:` is mirrored into `.claude/rules/<name>.md` with a `paths:` list, so
Claude loads it when it reads or edits a matching file. After adding or editing a `.cursor/rules` `.mdc` file, rerun
`python .claude/sync_claude_rules.py` and commit the result; never edit `.claude/rules/` by hand
(`python .claude/sync_claude_rules.py --check` reports drift). The table is an index of this repo's own rules; the
generic rules under `.cursor/rules/imported/` (C#, .NET configuration, generated code, PowerShell, Python) load the
same way.

| Rule | Applies to |
|------|-----------|
| `.cursor/rules/Content-Pipeline.mdc` | Monogame content pipeline (`Content.mgcb`, `Content/**`) |
| `.cursor/rules/annotation-schema-changes.mdc` | Annotation database schema: every change is a new DBVersion step in `Servers/SQL/DatabaseCreateUpdate/CreateUpdateDatabase.sql`, mirrored into the `.sqlproj`, `minimal-schema.sql` and EF copies |
| `.cursor/rules/Database-persistence.mdc` | `DataContext*`/`DataModel*`, `Migrations/**`, `Servers/SQL/**`, `appsettings*.json` |
| `.cursor/rules/annotation-volume-geometry.mdc` | How annotations are drawn, hit-tested and mapped between mosaic and volume: mosaic is the truth, the stored volume columns are a cache, every view draws from `LocationVolumeGeometry` (`Clients/Viking/WebAnnotation`, `Clients/VolumeModel`, `SqlGeometryAnnotationExtensions`, `Clients/WebAnnotationModel*`) |
| `.cursor/rules/cell-boundaries-never-overlap.mdc` | Cell outlines of different structures never overlap on a section: every path that creates, proposes or edits an outline clips against the other cells and re-clips pending proposals when one changes (`Clients/Viking/WebAnnotation`, `VikingAU`, `WebAnnotationModel*`, `VolumeModel`) |
| `.cursor/rules/circle-mapping-scale.mdc` | Circle annotations: centre from `X,Y`/`VolumeX,VolumeY`; radius across mosaic/volume by five-point mean scale (`Clients/VolumeModel`, mapping/annotation geometry, `WebAnnotation`, annotation servers) |
| `.cursor/rules/contours-to-mesh.mdc` | `MorphologyMesh/**`, Hamr (`Clients/Hamr/**`), BajajTest files in MonogameTestbed, `Geometry/**/Meshing/**` |
| `.cursor/rules/coordinate-precision.mdc` | `Geometry/Transforms`, `Primitives`, `CurveFitting`, `Meshing`, `Clients/VolumeModel` |
| `.cursor/rules/coordinate-spaces.mdc` | `Geometry`, `Annotation*`, `WebAnnotation`, `Morphology*`, views/viewmodels (mosaic vs volume vs screen) |
| `.cursor/rules/request-coordinate-space.mdc` | Server requests from the client: mosaic space for storage and every single-section request, viewer volume space mapped to mosaic at the request boundary, volume space only for cross-section requests (`WebAnnotation`, `VolumeModel`, `NGVV`, `SqlGeometryAnnotationExtensions`) |
| `.cursor/rules/section-correction-changes.mdc` | Section correction fit and service (`JointRegistrationField`, `SectionCorrectionParameters`, `NeighborCorrectionField`, `Servers/SectionCorrection*`, `Servers/GrpcSectionCorrectionService`): read the parameters page, measure jump and outline overlap on unseen structures, results go to James before a deploy |
| `.cursor/rules/curve-fit-link-length.mdc` | `MorphologyAlgorithms.cs`, CurveFit tests, FsCheck tests |
| `.cursor/rules/difficult-cases.mdc` | `MorphologyMesh/**`, `MorphologyMeshTest/DifficultCases/**`, `Clients/Hamr/**`, Bajaj testbed files |
| `.cursor/rules/deploy-hosts.mdc` | Which host runs which stack (see the environment map), that the dev box has no SSH to them (ask the host's session via the dispatcher), where image tags are pinned (`deploy/**`, `Servers/proxy`, `Servers/certbot`, compose files) |
| `.cursor/rules/docker-exec-from-git-bash.mdc` | Git Bash rewrites in-container paths in `docker exec`/`run`; use PowerShell or `MSYS_NO_PATHCONV=1` (compose files, Dockerfiles, `*.ps1`, `*.sh`, server scripts) |
| `.cursor/rules/docker-config-and-builds-location.mdc` | `docker-compose*.yml`, `Dockerfile*`, `config-template/**` (config/builds live in `D:\Docker`) |
| `.cursor/rules/geometry-placement.mdc` | `MorphologyMesh/**`, `Clients/MonogameTestbed/**`, `Clients/Hamr/**`, `ColladaIO/**` |
| `.cursor/rules/graphics-library-choice.mdc` | MonogameTestbed, Hamr, Clients/Viking, MonogameXNAGraphicsShared (XNA/Monogame) |
| `.cursor/rules/grpc-protos-folder.mdc` | `*.proto` (must live in gRPC_Protos) |
| `.cursor/rules/identity-list-order.mdc` | Identity management site lists: every list ordered through `ListOrder` (organization tree, natural names, people by family name, permissions in declaration order); permission grid columns and cells share one order |
| `.cursor/rules/editing-hand-formatted-files.mdc` | Editing JSON, scripts and config that hold Windows paths: Edit tool or line edits, never re-serialize or shell-escape through Python; keep line endings |
| `.cursor/rules/https-only-servers.mdc` | Servers that can write (annotation, section correction, Identity, ...) are HTTPS only: compose files publish only the TLS port, test stacks use the container's self-signed certificate and clients trust it explicitly (`docker-compose*.yml`, `Dockerfile*`, `Servers/**/Program.cs`, `Servers/**/scripts`, `deploy/**`) |
| `.cursor/rules/net48-language-features.mdc` | C# in net48/netstandard2.0 projects: no `init`/`record` (CS0518 IsExternalInit); build every target |
| `.cursor/rules/odata-conventions.mdc` | `*OData*`, `*OpenData*` projects |
| `.cursor/rules/volume-consumers.mdc` | How a volume reaches each program through Identity (contexts, endpoints, service assignments) and what to check before changing a context (Identity, section correction and gRPC annotation servers, `WebAnnotationModel.gRPC`) |

## Skills (`.cursor/skills/<name>/SKILL.md`)

Same `SKILL.md` format as Claude skills. Read the SKILL.md when the task matches. If `.claude/skills` exists
(a local junction to `.cursor/skills`), they also appear in the Skill tool.

| Skill | Use for |
|-------|---------|
| `bajaj-stage-walkthrough` | Diagnosing a bad Bajaj slice mesh stage by stage (BajajTest in MonogameTestbed, whole-cell runs in Hamr) |
| `bajajtest-cli` | Dumping/reviewing MonogameTestbed BAJAJTEST screenshots via CLI |
| `contours-to-mesh` | Contour-to-3D-mesh work with MorphologyMesh |
| `mesh-difficult-cases` | Maintaining and re-checking the DifficultCases regression list |
| `sam2-grounding` | Pointer: the segmentation server and its SAM2 skill moved to Sam2Trainer (`SegmentationServer/`) |
| `deploy-viking-test` | Publishing the VikingTest Velopack build and announcing in Slack #betatest |
| `deploy-identity-server` | Rebuilding and restarting the Identity server / management site container on this workstation and checking it came back |
| `deploy-iis-services` | Building and deploying the IIS-hosted services (OData, Export, the WCF AnnotationService from Viking-Net4.8) to the Debug and Release folders every volume runs from |
| `docker-letsencrypt-sidecar` | Adding HTTPS to a container from the single `viking-certs` renewer (`/certs`, `viking.tls-reload`) |
| `mosaic-annotation-remap` | Moving a section's annotations to a rebuilt `.mosaic` through tile coordinates (VikingAU `remap-to-tiles` / `remap-from-tiles`): checks, dry runs, report, undo |
| `slack-ai-channel` | Posting/reading Slack #ai with the `[Viking-Server]` protocol |
| `viking-server-ai-watch` | Launching the Slack #ai server watch (driven by pushed Slack channel events) |
| `viking-server-improve-loop` | Launching the timed gRPC client / server / SQL improvement loop (branch `dev`) |
| `viking-hamr-improve-loop` | Launching the timed improvement loop for Hamr (Viking Mesh), focused on user experience before its first release (branch `dev`) |

`viking-server-ai-watch` and `viking-server-improve-loop` set `disable-model-invocation: true`, so they are not in the model's skill list: the user launches
them by typing `/viking-server-ai-watch` or `/viking-server-improve-loop` in a session started in this repo. Their
client counterparts (`viking-client-ai-loop`, `viking-client-improve-loop`) live in `d:\src\git\Viking-Net4.8`.

`viking-server-ai-watch` is written for Cursor. In Claude Code: a `Task` worker is an Agent tool subagent
(`general-purpose`), and resuming it by `agentId` is `SendMessage` to that agent; Slack messages arrive as
`slack-viking-server` channel events, so no sleeper is armed; `GetDynamicTools` is `ToolSearch`.

Plans in `.cursor/plans/` are historical working notes (gitignored); read one only if asked.
