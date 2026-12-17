# 0009. The gRPC annotation service checks its own database; the deploy script polls it

Status: accepted
Date: 2026-12-16
Decision id: D-DeployDbCheck, viking-server-improve-loop

## Context

Step 4 of the per-database deploy target (verify after start) needs to know that the new service can reach its
annotation database. The deploy script only knew that the service answered `GET /`, which it does with the database
down. Options:

- A: a health endpoint in the gRPC annotation service that checks the database from inside the container (gRPC health
  service and `GET /health`); the script polls it and never reads credentials;
- B: the script opens a `SqlConnection` from the host with the env file's connection string (touches credentials, and
  fails for server names that resolve only inside the container);
- C: drop the database check from step 4.

## Decision

Option A.

> "A"
>
> — James Anderson, review site q002076, 2026-12-16

## Consequences

- Commit cc2ab07c5. `AnnotationDatabaseHealthCheck` opens a connection to the configured database. It backs the standard gRPC health
  service (`grpc.health.v1.Health`) and `GET /health`, both reachable without a token. `GET /health` answers 200
  `Viking annotation service: Healthy` or 503 `Viking annotation service: Unhealthy` and names no server or database
  ([gRPC annotation service deployment](../deployment/annotation_grpc.rst), Health).
- `Deploy-AnnotationGrpc.ps1` waits for that reply after `up`, and `-Status` reports `not ready` for a running service
  whose database is unreachable. The script still never reads the env file's connection string.
- Anyone who can reach the port can learn whether the database is up; nothing else is exposed.
- Takes effect on each volume when its service is next rebuilt; until then the script reports a service built from
  older code as not ready, because it has no `/health`.
- Still to build in step 4: a metadata call.
