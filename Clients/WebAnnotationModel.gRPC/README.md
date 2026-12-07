# WebAnnotationModel.gRPC

The gRPC client for the annotation database: the stores and gRPC clients that Viking and VikingAU use to talk to the gRPC annotation service. Feature and speed parity with the WCF client is tracked in [PARITY.md](PARITY.md).

## Point the client at a server

Viking reads the endpoint from the `Endpoint` attribute of the `VolumeToEndpoint` element in the VikingXML volume file. `AnnotationBootstrap` passes it to `ConfigureAnnotationModel` as `GrpcRepositorySettings.Endpoint`.

- Viking is .NET Framework 4.8 and uses `WinHttpHandler`, which only speaks gRPC over TLS. Use the HTTPS endpoint (default `https://localhost:5011`).
- If the XML still says `http://`, `GrpcChannelManager` rewrites it to `https://` and keeps the port. The rewrite is traced as `[gRPC] WinHttpHandler requires TLS`. Fix the XML anyway.
- Servers that can write are HTTPS only (`.cursor/rules/https-only-servers.mdc`); no service publishes a plain `http://` gRPC port.
- The bearer token comes from the registered `IAnnotationAccessTokenProvider`. Ports, compose variables and the test stack are described once, in the [gRPC annotation service README](../../Servers/GrpcAnnotationService/config-template/README.md).

## Run the tests

Tests without a server (stores, converters, `GrpcChannelManager`):

```powershell
dotnet test Clients\WebAnnotationModel.gRPC.Tests\WebAnnotationModel.gRPC.Tests.csproj --filter "TestCategory!=LiveServer"
```

The remaining tests (category `LiveServer`: `Test.cs`, `AnnotationStoresSmokeTests`, `VolumeRightsTests`) fail without the test stack; a failure there with no stack running is not a bug. They call a live service and sign in to identity. They read `appsettings.json` in the test project: gRPC at `https://localhost:5019`, the DevTest stack's own port (the container's self-signed certificate, which `Start-AnnotationTestStack.ps1` saves to `%TEMP%\annotation-test-stack-stack.pem` and the tests trust by pinning it; `GrpcServer:CertificatePath` overrides the path), identity at `https://host.docker.internal:5020` (its certificate pinned from `%TEMP%\viking-identity-test-stack.pem`, or `IdentityServer:CertificatePath`). Start the test stack first, from the repo root, as described in the service README:

```powershell
.\Servers\GrpcAnnotationService\scripts\Start-AnnotationTestStack.ps1 -Build
```

Then run `dotnet test` on the project without the filter. These tests run only against the throwaway `AnnotationTest` database in the local SQL container, which the script rebuilds with seed rows (StructureType 1, Structure 1, Location 1) on every start, so run it again before each test run; never a real annotation database. Before the first call `TestStackGuard` reads `GET /test-stack`, which only the test stack answers, and stops the run ("Refusing to run ...") unless it names a database in `GrpcServer:TestDatabases`; production volumes (5011, 5013, ...) never answer it.

## Troubleshooting

| Symptom | Cause and fix |
|---|---|
| `Error connecting to https://host.docker.internal:5020/.well-known/openid-configuration` | The identity DevTest container is not running. Start the test stack (above). |
| gRPC calls return HTTP 401 | The token's issuer does not match the service's identity server, for example a token from identity.codepharm.net sent to the DevTest stack. See the identity overlay note in the service README. |
| Viking cannot connect to `http://localhost:5011` | `WinHttpHandler` needs TLS. Set the VikingXML `Endpoint` to `https://localhost:5011`. |
| Tests fail the TLS handshake (`RemoteCertificateValidationFailed`) | The pinned test-stack certificate is missing or from an older container. Re-run `Start-AnnotationTestStack.ps1`, which saves it again. |
| `[gRPC] No access token; request will be sent without Authorization.` in the trace | No token provider is registered, or it returned an empty token. Sign in again. |
