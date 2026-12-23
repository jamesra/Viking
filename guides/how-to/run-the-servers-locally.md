# Run the servers locally for development

Start a throwaway annotation server, SQL Server and Identity server in Docker on your own machine, run the
integration tests against them, and run the segmentation server without a production certificate.

Nothing here touches a real volume. The test stack has its own database, ports and image tag, and the tests refuse
to run against anything else. The IIS services (OData, Export and the WCF annotation server) have no local stack.

| Server | Address | Certificate | Data |
|---|---|---|---|
| DevTest Identity (`identity-devtest`) | `https://host.docker.internal:5020` | Self-signed, made at start | In memory: one test user and the test clients (`Servers/IdentityServer/DevTest/Config.cs`) |
| gRPC annotation server | `https://localhost:5019` | Self-signed, made at start | `AnnotationTest` |
| SQL Server (`viking-annotation-sql`) | `localhost,1433` | — | `AnnotationTest`, rebuilt each start |
| Segmentation server (by hand) | `localhost:<port>` you choose | Self-signed from `dev_cert` | SAM2 weights you supply |

Every server is HTTPS only; there is no plain-HTTP port to fall back on.

## Before you start

- Windows with Docker Desktop (it provides `host.docker.internal`), PowerShell 7, and the Viking `dev` checkout
  ([Build and test the tools from source](build-and-test-from-source.md)).
- Port 1433 free on the host. If a SQL Server already listens there, set `ANNOTATION_SQL_HOST_PORT` to another port
  before starting.
- One test stack per machine. The containers have fixed names (`identity-devtest`, `viking-annotation-sql`,
  `annotation-test-stack-grpc-annotation-service-1`), so the script reuses or recreates a stack someone else on the
  machine started, and drops its `AnnotationTest` database. Check `docker ps -a` and ask first.

## 1. Start the annotation test stack

```powershell
Viking/Servers/GrpcAnnotationService/scripts/Start-AnnotationTestStack.ps1 -Build
```

`-Build` rebuilds the images from your checkout; leave it out when only the database must be reset. In order, the
script:

1. Creates `D:\Docker\Builds\AnnotationSql\.env` (the SQL Server `sa` password) from
   `Servers/AnnotationDatabase/config-template/build/env-template.txt` if it does not exist. Give another file with
   `-AnnotationSqlEnv`. On a machine without a `D:` drive, give another root with `-DockerRoot` (or set
   `NORNIR_DOCKER_USER_ROOT`; `stack.ps1` calls the same folder `-Root`); the `D:\Docker` paths on this page then start from that root.
2. Starts `identity-devtest`.
3. Starts `viking-annotation-sql` and waits until it is healthy.
4. Drops `AnnotationTest` and the container's own `VikingShared` catalog, creates an empty `VikingShared` with
   `AnnotationTest` as its only member, builds `AnnotationTest` with the deploy script `CreateUpdateDatabase.sql`,
   checks it reached the last `DBVersion`, and inserts the seed rows (StructureType 1, Structure 1, Location 1).
5. Starts the gRPC server from image `viking-annotation:test-stack`, never `:latest`, which real volumes run.
6. Copies both self-signed certificates to `%TEMP%\annotation-test-stack-stack.pem` and
   `%TEMP%\viking-identity-test-stack.pem`.

Run it again before each test run: every run starts from the same data. The Viking reference
[gRPC annotation server deployment](https://connectomes.pitt.edu/reference/viking/server/deployment/annotation_grpc.html) (section
"Local test stack") has the details.

## 2. Run the integration tests

```powershell
dotnet test Viking/Clients/WebAnnotationModel.gRPC.Tests/WebAnnotationModel.gRPC.Tests.csproj
dotnet test Viking/gRPC_Tests/gRPCAnnotationServiceTests.csproj
```

They sign in to the DevTest Identity server as its test user, then create, edit and delete annotations in
`AnnotationTest`. Endpoints and certificate paths come from the test project's `appsettings.json`
(`GrpcServer:Endpoint`, `GrpcServer:CertificatePath`, `IdentityServer:CertificatePath`); empty paths mean the
`%TEMP%` files above.

Two guards keep a test run off real data:

- The server answers `GET /test-stack` with `{"testStack": true, "database": "AnnotationTest"}` only when
  `TestStack__Enabled=true`, which only `docker-compose.test-identity.yml` sets. Before the first call the tests
  check that answer and that the database is in `GrpcServer:TestDatabases`.
- The start script refuses a `-GrpcEnvFile` whose connection string names any server but `annotation-sql` or any
  database but `AnnotationTest`.

## 3. Run the Identity tests

`Servers/Identity.Tests` creates and drops a database named `IdentityTest<random letters>` per test collection. Point
it at the test stack's SQL Server with the `sa` password from the `.env` file of step 1:

% check: skip needs the local SQL Server container

```powershell
$env:SQL_SERVER_PASSWORD = (Select-String '^MSSQL_SA_PASSWORD=(.+)$' D:\Docker\Builds\AnnotationSql\.env).Matches[0].Groups[1].Value
dotnet test Viking/Servers/Identity.Tests/Identity.Tests.csproj
```

`SQL_SERVER_HOST`, `SQL_SERVER_PORT` and `SQL_SERVER_USER` default to `localhost`, `1433` and `sa`. If you moved
SQL Server with `ANNOTATION_SQL_HOST_PORT`, set `SQL_SERVER_PORT` to the same port.

## 4. Run the segmentation server

The unit tests need no server and no GPU: SAM2 is replaced by fakes in each test
([Build and test the tools from source](build-and-test-from-source.md), Sam2Trainer step 3).

To run a real server on your machine:

1. Install both packages from `Sam2Trainer/SegmentationServer` (this pulls the pinned SAM2):

   ```bash
   cd Sam2Trainer/SegmentationServer
   pip install -e segmentation_grpc -e "segmentation_server[dev]"
   ```

2. Make a self-signed certificate for `localhost`. The command prints the two variables to set:

   ```bash
   python -m segmentation_server.dev_cert --out ./dev-cert
   ```

3. Set `SSL_CERT_PATH` and `SSL_KEY_PATH` to the printed paths and `SAM2_CHECKPOINT` to a Meta-format SAM2
   checkpoint, then start the server. It uses CUDA when present, else Apple MPS, else the CPU (slow).

   ```bash
   python -m segmentation_server --tls-port 8443
   ```

4. Send it a picture with the example client, trusting your certificate:

   ```bash
   python Example/client_example.py --server localhost:8443 --ca-cert ./dev-cert/cert.pem --image path/to/image.png --coordinates 100,200 --labels 1
   ```

Viking cannot use this server: its segmentation channel trusts only certificates that validate
(`GrpcChannelManager.cs`), and a self-signed one does not. Test Viking against a server with a real certificate.

## How certificate trust works here

- **Tests pin one certificate.** `TestServerTls` accepts a server certificate that validates normally, or one whose
  hash equals the saved `.pem` file. Any other certificate fails the handshake, as it would for a real server.
- **The annotation container trusts only DevTest Identity.** The override mounts the `identity-devtest-certs` volume
  and sets `SSL_CERT_FILE` to that one certificate, so the server can check tokens with the test Identity server and
  no other.
- **gRPC clients accept self-signed certificates on loopback only.** VikingAU and the gRPC Viking client accept a
  certificate that fails validation when the host is `localhost`, `127.0.0.1` or `::1`, and nowhere else.
  `host.docker.internal` is not loopback, so a client signing in to DevTest Identity needs its certificate trusted. Test code
  trusts it by pinning (`TestServerTls`); Viking and VikingAU need both certificates in the Windows
  store ([run client code against the local test stack](run-client-code-against-the-local-test-stack.md)).

## Troubleshooting

| Message | Cause | Fix |
|---|---|---|
| `Refusing to run the gRPC integration tests against https://localhost:5019: GET /test-stack failed (...)` | The stack is not running, or the server certificate was not saved. | Run `Start-AnnotationTestStack.ps1` again. |
| `... GET /test-stack answered 404, so it is not the test stack.` | Something other than the test stack answers on the endpoint. | Point `GrpcServer:Endpoint` at `https://localhost:5019`. |
| `Refusing to start: ... must point ConnectionStrings__AnnotationConnection at Server=annotation-sql and Database=AnnotationTest, the local test container.` | Your `-GrpcEnvFile` names another database. | Use the default env file, or name `annotation-sql` and `AnnotationTest`. |
| `annotation-sql reported unhealthy. Check: docker logs viking-annotation-sql` | SQL Server failed to start, often a password the policy rejects or port 1433 in use. | Read the log; set a password with upper and lower case, a digit and a symbol, or change `ANNOTATION_SQL_HOST_PORT`. |
| `CreateUpdateDatabase.sql stopped at DBVersion '<n>', not <m>.` | A step in the deploy script failed on `AnnotationTest`. | Read the `Msg` lines printed above it. |
| `Could not copy the service certificate to ...; the tests will fail the TLS handshake unless a real certificate is mounted.` | The gRPC container had not made its certificate yet, or did not start. | `docker logs annotation-test-stack-grpc-annotation-service-1`, then run the script again. |
| `MSSQL_SA_PASSWORD not found in D:\Docker\Builds\AnnotationSql\.env` | The `.env` file has no password line. | Add `MSSQL_SA_PASSWORD=...` or delete the file so the script copies the template. |

The stack runs as compose project `annotation-test-stack`. Never run `docker compose down` on project
`viking-annotation`: that is the production stack.

To stop the stack, stop its three containers:

% check: skip needs Docker

```powershell
docker stop identity-devtest viking-annotation-sql annotation-test-stack-grpc-annotation-service-1
```
