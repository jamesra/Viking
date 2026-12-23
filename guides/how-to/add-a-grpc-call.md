# Add a gRPC call end to end

Add an RPC (or a field) to the annotation service: the `.proto`, the server, the client, the tests, the reference
page and the submodule pointer, in that order.

[Make a change that spans repositories](make-a-cross-repo-change.md) has the rules that keep released clients working
and the commit order across repositories. This page is the worked path for one annotation RPC. It uses the existing
`AnnotateStructures.NumberOfLocations` call as the example, because it touches every layer and nothing else.

| Layer | File (Viking `dev`) |
|---|---|
| Contract | `gRPC_Protos/Annotation/<Service>.proto` (submodule, branch `master`) |
| Generated C# types | `gRPCAnnotationServiceTypes/AnnotationServiceTypes.gRPC.csproj` (generates at build time, nothing committed) |
| Server | `Servers/GrpcAnnotationService/Services/<Service>Service.cs`; `Startup.cs` for a new service |
| Retry policy | `Clients/WebAnnotationModel.gRPC/ClientsAndFactories/GrpcChannelDefaults.cs` or the `Mutations` list in `GrpcChannelDefaultsTests.cs` |
| Client | `Clients/WebAnnotationModel.gRPC/ClientsAndFactories/<Type>sClient.cs`, and the store if the app calls it |
| Tests | `Clients/WebAnnotationModel.gRPC.Tests`, `gRPC_Tests` |
| Reference | `Documentation/source/developerdocs/grpc/annotate-*.rst` |

Viking Net4.8 needs no change for an annotation RPC: the WCF client it ships does not use the annotation
protos, and it holds no gRPC annotation server or annotation types project (its `gRPC_Protos` submodule serves the
segmentation, section-correction and geometry types). Viking `dev` and gRPC_Protos are the source.

## 1. Add the RPC to the proto

1. Put the submodule on `master` before you edit. Protos live only in `gRPC_Protos`, never in a project folder:

   ```powershell
   git -C Viking/gRPC_Protos switch master
   git -C Viking/gRPC_Protos pull
   ```

2. Add the `rpc` line to the service, with a request and a response message of its own, named after the call:

   ```proto
   service AnnotateStructures {
     ...
     rpc NumberOfLocations (NumberOfLocationsRequest) returns (NumberOfLocationsResponse);
   }

   message NumberOfLocationsRequest {
     int64 id = 1;
   }

   message NumberOfLocationsResponse {
     int64 result = 1;
   }
   ```

   Own messages per call let you add fields later without touching other calls.

3. A new `.proto` file (a new service) also needs a line in `gRPCAnnotationServiceTypes/AnnotationServiceTypes.gRPC.csproj`,
   in the same shape as the others:

   ```xml
   <Protobuf Include="..\gRPC_Protos\Annotation\MyService.proto" ProtoRoot="..\gRPC_Protos" GrpcServices="Both" />
   ```

### Adding a field to `Structure` or `Location`

Declare every new field on the shared `Structure` and `Location` messages (`AnnotationTypes.proto`) as `optional`,
with the next free number. Never renumber or reuse a number:

```proto
message Structure {
  ...
  google.protobuf.Timestamp last_modified = 13;
  optional string my_field = 14;
}
```

The server's `ApplyUpdate` (`StructureService.cs`, `LocationService.cs`) copies the client's message onto the stored
row. A client released before your change doesn't send the field, so an unconditional copy would erase the value
whenever that client saves. Copy it only when it was sent:

```csharp
if (src.HasMyField)
    dst.MyField = src.MyField;
```

`Has<Field>` exists only for `optional` fields. Leave the existing fields as they are: adding presence to them
changes the contract for every client. A field that also needs a database column follows
[Add a structure type or an annotation field](add-a-structure-type-or-annotation-field.md).

## 2. Build to generate the types

```powershell
dotnet build Viking/Servers/GrpcAnnotationService.sln
```

`Grpc.Tools` generates `AnnotateStructures.AnnotateStructuresBase` (server) and
`AnnotateStructures.AnnotateStructuresClient` (client) with the new method, in the namespace
`Viking.AnnotationServiceTypes.gRPC.V1.Protos`.

## 3. Implement it on the server

Override the method in the service class. Follow the shape of the calls around it:

```csharp
public override async Task<NumberOfLocationsResponse> NumberOfLocations(NumberOfLocationsRequest request, ServerCallContext context)
{
    try
    {
        var count = await _context.Locations.AsNoTracking()
            .CountAsync(l => l.ParentId == request.Id, context.CancellationToken);
        return new NumberOfLocationsResponse { Result = count };
    }
    catch (Exception e) { throw AnnotationRpc.Failure(_logger, nameof(NumberOfLocations), e, context); }
}
```

- Reads use `AsNoTracking()` and pass `context.CancellationToken`.
- Errors go through `AnnotationRpc.Failure`, which logs them and turns them into an `RpcException`. Throw
  `RpcException` with `StatusCode.NotFound` (or another status) yourself for an expected refusal, and rethrow it
  before the general `catch`, as `GetStructureByID` does.
- Writes stamp the author with `AnnotationRpc.CallerName(context)`, never with a name from the message.
- Write a `/// <summary>` that says what the call returns, including the empty and unknown-ID cases.

A new service class also needs mapping in `Startup.cs`, behind the same scope policy as the others:

```csharp
endpoints.MapGrpcService<MyService>().RequireAuthorization(ProtectedScopePolicy);
```

## 4. Say whether the client may retry it

Every annotation RPC is either a read, which the client retries after a dropped connection, or a mutation, which
it never retries (a repeat would write twice). Add the method name to one list:

- A read: `ReadMethods` in `Clients/WebAnnotationModel.gRPC/ClientsAndFactories/GrpcChannelDefaults.cs`, under its
  service.
- A mutation: `Mutations` in `Clients/WebAnnotationModel.gRPC.Tests/GrpcChannelDefaultsTests.cs`, as
  `"<Service>/<Method>"`.

`RetryPolicy_CoversEveryReadRpcAndNoMutation` fails with
`RPCs neither retried nor listed as mutations; add reads to GrpcChannelDefaults.ReadMethods` when you forget.

## 5. Call it from the client

Add the method to the client interface and its implementation in `Clients/WebAnnotationModel.gRPC/ClientsAndFactories/`,
converting between proto messages and client types there:

```csharp
// IStructureRepository
Task<long> NumberOfLocations(long ID);

// StructuresClient
public async Task<long> NumberOfLocations(long ID)
{
    var request = new NumberOfLocationsRequest() { Id = ID };
    var response = await Client.NumberOfLocationsAsync(request);
    return response.Result;
}
```

The app reaches it through a store (here `StructureStore.TryRemoveIfOrphan`). A call the UI needs gets a store method
that takes the client from its factory (`StructureClientFactory.GetOrCreate()`).

## 6. Test it against the local test stack

1. Start the test stack ([Run the servers locally for development](run-the-servers-locally.md)). Use `-Build` so it
   runs your server code:

   ```powershell
   Viking/Servers/GrpcAnnotationService/scripts/Start-AnnotationTestStack.ps1 -Build
   ```

2. Add a test in `Clients/WebAnnotationModel.gRPC.Tests`. Call the raw client through the helpers in `Test.cs`
   (`RequestAccessTokenAsync`, then `CreateAuthenticatedChannel`; `UpdateLocation_AndNumberOfLocations_Roundtrip` calls `NumberOfLocationsAsync` before and after a
   change). Or call your client method through the stores with `AnnotationStoresTestHost`
   ([Run client code against the local test stack](run-client-code-against-the-local-test-stack.md)). Create what
   the test reads, with a unique name, rather than relying on rows other tests leave.

3. Run both gRPC test projects, and the channel-defaults test from step 4:

   % check: skip needs the local test stack

   ```powershell
   dotnet test Viking/Clients/WebAnnotationModel.gRPC.Tests/WebAnnotationModel.gRPC.Tests.csproj
   dotnet test Viking/gRPC_Tests/gRPCAnnotationServiceTests.csproj
   ```

## 7. Document the call

Add a row for the RPC to the service's page under `Documentation/source/developerdocs/grpc/` (for example
`annotate-structures.rst`), in the same commit as the code. The site copies those pages into the
[gRPC protocol reference](https://connectomes.pitt.edu/reference/viking/server/developerdocs/grpc/toctree.html) at each build.

## 8. Commit the proto, then the pointer

1. Commit and push the proto in the submodule:

   ```powershell
   git -C Viking/gRPC_Protos commit -am "AnnotateStructures.NumberOfLocations: count a structure's locations"
   git -C Viking/gRPC_Protos push
   ```

2. Commit the server, client, tests, reference page and the new pointer together in Viking `dev`, naming the
   `gRPC_Protos` commit in the message:

   ```powershell
   git -C Viking add gRPC_Protos Servers/GrpcAnnotationService Clients/WebAnnotationModel.gRPC `
       Clients/WebAnnotationModel.gRPC.Tests Documentation/source/developerdocs/grpc
   git -C Viking commit -m "NumberOfLocations RPC: server, client, tests (gRPC_Protos <sha>)"
   git -C Viking push
   ```

   `git -C Viking submodule status` shows `+` before `gRPC_Protos` until the pointer is committed.

3. Deploy the server before you release a client that calls the new RPC. A released client calling a server that
   doesn't have the method gets `Unimplemented`.

## Troubleshooting

| Message | Cause | Fix |
|---|---|---|
| `RPCs neither retried nor listed as mutations; add reads to GrpcChannelDefaults.ReadMethods` | The new RPC is on neither list | Step 4 |
| `retried names that are not RPCs (typo or removed RPC)` | A name in `ReadMethods` matches no RPC | Fix the spelling, or remove a deleted RPC |
| `no suitable method found to override` (CS0115) | The server builds against an older generated base class, or the name differs from the proto | Build `AnnotationServiceTypes.gRPC` again; check the RPC name and the message types |
| `Status(StatusCode="Unimplemented", ...)` | The server you call doesn't have the RPC: the test stack wasn't rebuilt, or the server isn't deployed yet | Run the start script with `-Build`; deploy the server before the client |
| `Status(StatusCode="Unauthenticated", ...)` or `PermissionDenied` | No token, a token from another issuer, or a token without the `Viking.Annotation` scope | Sign in as the tests do (`RequestAccessTokenAsync` in `Test.cs`, or `AnnotationStoresTestHost`) |
| A field set by a new client empties when an old client saves | `ApplyUpdate` copies the field without the `Has<Field>` check | Declare the field `optional` and copy it only when `Has<Field>` is set |
| `+` before `gRPC_Protos` in `git submodule status` | The pointer is not committed | Step 8.2 |
