# Docker Configuration

The root `docker-compose.yml` includes each service's own compose file so `docker compose config` /
`up <service>` keeps working from the repo root; it is not a one-command, all-services stack. See the
comment at the top of that file for the variables it needs and why `stack.ps1` (nornir-docker) is the
normal way to run it.

## Services

- **GrpcAnnotationService** — ports, environment variables, TLS, and the per-database deploy script
  are documented once in
  [`Documentation/source/deployment/annotation_grpc.rst`](Documentation/source/deployment/annotation_grpc.rst).
  For local gRPC annotation plus a throwaway SQL container (integration tests), run
  `Servers/GrpcAnnotationService/scripts/Start-AnnotationTestStack.ps1 -ApplySchema -Build`.
- **GrpcSectionCorrectionService** — included the same way; see its own `docker-compose.yml` and
  `Dockerfile` under `Servers/GrpcSectionCorrectionService`.
- **SegmentationServer (SAM2)** — moved out of this repo to the Sam2Trainer repository on 2026-11-20
  and no longer builds or runs from here; see
  [`Servers/SegmentationServer/MOVED.md`](Servers/SegmentationServer/MOVED.md). Setup, ports and
  models are documented in `SegmentationServer/README.md` in
  [Sam2Trainer](https://github.com/jamesra/Sam2SegmentationTrainer)
  (`D:\src\git\Sam2Trainer\SegmentationServer` on this workstation).

## Configuration files

`Servers/GrpcAnnotationService/docker-compose.yml` mounts `appsettings.json` and
`appsettings.Development.json` from that folder into the container read-only, so editing either file
and restarting the container (not the process inside it) picks up the change without a rebuild.
Everything else about the service's configuration — connection strings, Identity settings, TLS
certificate paths — comes from the environment; see `annotation_grpc.rst` above.

## Troubleshooting

| Symptom | Check |
|---|---|
| `docker compose` fails with "required variable ... is missing a value" | The root `docker-compose.yml` needs the variables `stack.ps1` exports (`STACK_RUN_DIR`, `DOCKER_CERTS_DIR`, `VIKING_HOSTNAME_IDENTITY`, ...). Use `stack.ps1 up viking-annotation` or `Start-AnnotationTestStack.ps1` instead of running `docker compose` directly from the repo root. |
| Edited `appsettings*.json` has no effect | Confirm `ASPNETCORE_ENVIRONMENT` selects the file you edited, then restart the container; it does not reload the file on its own. |
| Container exits immediately | `docker logs <container-name>` for the first error; `annotation_grpc.rst` and `Start-AnnotationTestStack.ps1` cover the required environment. |
