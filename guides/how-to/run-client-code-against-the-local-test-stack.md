# Run client code against the local test stack

Run the Viking app, VikingAU or your own client code against the throwaway annotation server and DevTest
Identity on your machine, without touching a real volume or a real Identity server.

This page is for the gRPC clients in a Viking `dev` checkout. The Viking client annotators install (`Net4.8`) talks
WCF and cannot open this volume; to run a `Net4.8` server change locally, see
[Run the WCF annotation server against a local SQL Server](https://github.com/jamesra/Viking/blob/Net4.8/guides/how-to/run-the-wcf-annotation-server-locally.md).

Viking and VikingAU can sign in to the test stack and open its `AnnotationTest` volume. The volume has no images, one blank section and the seed rows, so it suits testing sign-in, rights and annotation code, not tracing.

## 1. Start the test stack

Follow [Run the servers locally for development](run-the-servers-locally.md), step 1. It leaves two certificate
files in `%TEMP%`:

| File | Certificate of | Names it is valid for |
|---|---|---|
| `annotation-test-stack-stack.pem` | The gRPC annotation server, `https://localhost:5019` | `localhost`, `127.0.0.1` |
| `viking-identity-test-stack.pem` | DevTest Identity, `https://host.docker.internal:5020` | `host.docker.internal`, `localhost`, `identity-devtest`, `127.0.0.1` |

The annotation certificate changes every time the script recreates the annotation container. The Identity
certificate lasts as long as the `identity-devtest-certs` Docker volume.

Check that both servers answer. `--cacert` trusts a certificate for that one command only:

% check: skip needs the local test stack

```powershell
curl.exe --cacert "$env:TEMP\viking-identity-test-stack.pem" https://host.docker.internal:5020/.well-known/openid-configuration
curl.exe --cacert "$env:TEMP\annotation-test-stack-stack.pem" https://localhost:5019/test-stack
```

The first prints the Identity discovery document. The second must print
`{"testStack":true,"database":"AnnotationTest"}`: only the test stack answers that route.

## 2. Open the volume in Viking or VikingAU

### Trust the two certificates

Viking and VikingAU check certificates against the Windows store, so import both files into the current user's
trusted roots (Windows asks you to confirm each one):

% check: skip changes the Windows certificate store and needs the local test stack

```powershell
Import-Certificate -FilePath $env:TEMP\viking-identity-test-stack.pem -CertStoreLocation Cert:\CurrentUser\Root
Import-Certificate -FilePath $env:TEMP\annotation-test-stack-stack.pem -CertStoreLocation Cert:\CurrentUser\Root
```

Import the annotation certificate again after every run of `Start-AnnotationTestStack.ps1`. Remove both when you are
done: `Get-Help Start-AnnotationTestStack.ps1 -Full` has the command and the rest of this procedure.

### The volume file

`Servers/IdentityServer/DevTest/AnnotationTest.VikingXML`, which DevTest Identity also serves at
`https://host.docker.internal:5020/volumes/AnnotationTest.VikingXML`, names:

- annotations: `https://localhost:5019`
- sign-in: `https://host.docker.internal:5020/`, with the Permissions routes under `/webapi/`
- images: none

DevTest Identity has one user, `testuser`. Its password is set in `Servers/IdentityServer/DevTest/Config.cs` and
printed in the start script's help. It grants that user Read, Annotate and Review on `AnnotationTest`.

### VikingAU

% check: skip needs the local test stack

```powershell
VikingAU -v <path or URL of AnnotationTest.VikingXML> -u testuser --identity-server-url https://host.docker.internal:5020/
```

VikingAU asks `Password for testuser: ` and does not show what you type; type the test password. It takes the
`VIKING_PASSWORD` environment variable instead when that is set, which a script needs
([where the password comes from](https://connectomes.pitt.edu/reference/vikingau-commands-and-options.html#vikingau-password)).

Without `--identity-server-url`, VikingAU signs in to the real Identity server. With no verb VikingAU runs
`update-positions`, which writes to the database: here that is the throwaway `AnnotationTest` database.

### Viking

1. Start Viking. In the login window, set **Identity Server** to `https://host.docker.internal:5020/`.
2. Sign in as `testuser`.
3. Pick `AnnotationTest` in the volume picker after login (under "Local test stack"), or open the volume by the
   path or URL of `AnnotationTest.VikingXML`.

## 3. Write the client code as a test

The second route needs no certificates in the Windows store and no running app. `AnnotationStoresTestHost` in
`Clients/WebAnnotationModel.gRPC.Tests` composes the annotation stores as Viking and VikingAU do
(`ConfigureAnnotationModel`). It signs in as the DevTest test user, trusts the two pinned certificates, and binds the
process-wide `Store`. Add an NUnit fixture in that project:

```csharp
[TestFixture]
public class MyFeatureTests
{
    private AnnotationStoresTestHost _host;

    [SetUp]
    public async Task SetUp() => _host = await AnnotationStoresTestHost.CreateAsync();

    [TearDown]
    public void TearDown() => _host?.Dispose();

    [Test]
    public async Task SeedStructure_HasItsLabel()
    {
        var structure = await _host.Stores.Structures.GetObjectByID(1, CancellationToken.None);
        Assert.That(structure.Label, Is.EqualTo("seed-1"));
    }
}
```

`AnnotationStoresSmokeTests.cs` shows more: reading the seed rows, creating, moving, linking and deleting through
the stores. Give anything you create a unique label (the smoke test uses a GUID). The database is rebuilt only when
you run the start script again.

## 4. Run it

% check: skip needs the local test stack

```powershell
dotnet test Viking/Clients/WebAnnotationModel.gRPC.Tests/WebAnnotationModel.gRPC.Tests.csproj --filter "FullyQualifiedName~MyFeatureTests"
```

Before the first call, the host checks that the server is the test stack (`TestStackGuard`). The refusals it
prints are listed under Troubleshooting on [Run the servers locally for development](run-the-servers-locally.md).

## Trusting the DevTest certificates in your own code

The code trusts each self-signed certificate by pinning it in code, not by installing it in the Windows certificate
store. No script in the repository installs either one in the store.

- **Pin the file.** `TestServerTls.CreateHandler(TestServerTls.LoadPinnedIdentityCertificate(config))` returns an
  `HttpMessageHandler` that accepts a certificate that validates normally, or one whose hash matches the `.pem`
  file. It refuses any other. Use it for Identity calls (discovery, token). Use `TestServerTls.CreateHandler(config)`
  for the gRPC channel. The paths come from `IdentityServer:CertificatePath` and `GrpcServer:CertificatePath` in the
  test project's `appsettings.json`. An empty path means the `%TEMP%` file.
- **Loopback names need no pinning in the apps.** The gRPC handlers in `AnnotationBootstrap.cs` (Viking, Jotunn) and
  both builds of VikingAU (net48 and net9.0) accept a certificate that fails validation only when the host is
  `localhost`, `127.0.0.1` or `::1`. `host.docker.internal` is not on the list, and the Identity sign-in code has no
  such exception.
- **Inside the annotation container**, `SSL_CERT_FILE` points at the DevTest certificate (from the shared
  `identity-devtest-certs` volume), so the server trusts that issuer and nothing else.

## Troubleshooting

| Message | Cause | Fix |
|---|---|---|
| `schannel: SEC_E_UNTRUSTED_ROOT (0x80090325) - The certificate chain was issued by an authority that is not trusted.` (curl) | `--cacert` is missing or names the other server's file | Use `viking-identity-test-stack.pem` for port 5020 and `annotation-test-stack-stack.pem` for 5019 |
| `{"error":"invalid_client"}` from `/connect/token`, or "Authentication configuration error. Please contact support." in Viking or VikingAU | The `identity-devtest` container was built from an old checkout and has no `Viking` client | Run `Start-AnnotationTestStack.ps1` again from an updated checkout |
| HTTP 401 or 404 from `https://host.docker.internal:5020/webapi/Permissions/AccessibleVolumes` | The same old container (no Permissions routes), or the request has no token (401 is correct without one) | Run the start script again from an updated checkout |
| Viking or VikingAU says the certificate is not trusted | The two `.pem` files are not in `CurrentUser\Root`, or the annotation certificate is from an earlier run | Step 2, Trust the two certificates |
| VikingAU signs in to the real Identity server | `--identity-server-url` is missing | Add it (step 2) |
| The TLS handshake fails in a test after the stack was rebuilt | The `.pem` in `%TEMP%` is older than the container's certificate | Run `Start-AnnotationTestStack.ps1` again. It copies both certificates afresh |
