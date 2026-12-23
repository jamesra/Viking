# Add a structure type or an annotation field

Add a new kind of structure (a structure type, which is data), or a new field on structures,
locations or links (a schema change that runs from the database to every client and export).

Read [Make a change that spans repositories](make-a-cross-repo-change.md) first: it gives the repositories, the
commit order and the rules that keep released clients working. This page is the worked path for one field.

## Add a structure type

A structure type is a row in the volume's `StructureType` table. No code changes.

1. In Viking, open the Structure Type Manager (F7). You need write access to the volume.
2. Add the type under its parent type (most types sit under Cell). Give it a name, a code and a colour.
3. If it links to other types, add the pairs on the **Link Rules** tab. What the rules do today is on
   [Structure types and links, "Which types may link"](https://connectomes.pitt.edu/reference/structure-types-and-links.html#which-types-may-link).
4. Write in the type's notes what it marks in the tissue and how it is linked. Annotators read them.

The code treats only one type specially: type 1 is Cell (for example in
`Clients/Viking/WebAnnotation/ViewModel/Structure.cs`). The segmentation training export takes structures whose
parent is a Cell or a child type of Cell (`segmentationtraining/records.py`), so a new type under Cell reaches the
training data without code changes. Programs can also create types through the gRPC
`AnnotateStructureTypes.CreateStructureType` call.

## Add a field

Which code holds the field, in the order you change it:

| Layer | Repository and path | Used by |
|---|---|---|
| Deploy script | Viking `dev`: `Servers/SQL/DatabaseCreateUpdate/CreateUpdateDatabase.sql` | Every real annotation database |
| Schema copies | Viking `dev`: `Servers/AnnotationDatabase` (`.sqlproj`), `scripts/minimal-schema.sql` | Tests and tools |
| EF Core model | Viking `dev`: `Servers/ConnectomeDataModelCore` (entity class and `AnnotationContext.cs`) | gRPC annotation server |
| EF6 model | Viking `dev` and Viking `Net4.8`: `Servers/ConnectomeDataModel/ConnectomeDataModel.edmx` | OData (`dev`); WCF annotation server (`Net4.8`) |
| gRPC message | `gRPC_Protos/Annotation/AnnotationTypes.proto` | gRPC server and clients |
| gRPC server | Viking `dev`: `Servers/GrpcAnnotationService/Protos/*.EF.Conversion.cs`, `Services/*Service.cs` | |
| gRPC client | Viking `dev`: `Clients/WebAnnotationModel.gRPC/Converters/` | gRPC Viking, VikingAU, Jotunn |
| WCF contract and server | Viking `Net4.8`: `AnnotationServiceTypes/Types/`, `Servers/AnnotationService/.../Service/Types/*Extensions.cs` | The Viking people run |
| Client model | Both: `AnnotationInterfaces/`, `Clients/WebAnnotationModel/Objects/` | Viking UI |
| Exports | Viking `dev`: `AnnotationVizLibODataClient/`, `Servers/DataExport` (reads OData) | Morphology and network exports |

Only the Viking `dev` copy of `CreateUpdateDatabase.sql` is deployed; leave the one in `Net4.8` alone.

### 1. Add the database step

1. Append a step at the end of `CreateUpdateDatabase.sql`, numbered one past the highest `DBVersionID` in the file.
   Copy the shape of the step before it: the `if(not(exists(... DBVersionID = N)))` guard, a `print`, a named
   `BEGIN TRANSACTION`, each statement in `EXEC('...')` with quotes doubled, an `@@error` check that rolls back,
   `INSERT INTO DBVersion values (N, N'<what changed>', getDate(), User_ID())`, `COMMIT TRANSACTION`.
2. Add the column as `NULL` (or with a default) so existing rows stay valid. Guard it with a check that the column
   does not exist yet. Never drop or rewrite existing annotations in the step without the maintainer's decision.
3. Never edit an earlier step; databases that ran it will not run it again.
4. Mirror the column in the same commit: `Servers/AnnotationDatabase/dbo/Tables/<Table>.sql`,
   `scripts/minimal-schema.sql`, and any stored procedure in the script whose result should carry it (change the
   procedure with `ALTER PROCEDURE` in your step, starting from its last definition in the script).

### 2. Test the step on the throwaway database

1. Start the local test stack, which rebuilds `AnnotationTest` from the whole deploy script, your step included,
   and fails if `DBVersion` did not reach your step
   ([Run the servers locally for development](run-the-servers-locally.md)):

   ```powershell
   Viking/Servers/GrpcAnnotationService/scripts/Start-AnnotationTestStack.ps1
   ```

2. Run the script a second time over the same database; your step must be skipped:

   % check: skip needs the local annotation-sql container

   ```powershell
   $sql = (Get-Content -Raw Viking/Servers/SQL/DatabaseCreateUpdate/CreateUpdateDatabase.sql).Replace("John", "AnnotationTest").Replace('C:\Databases\', "/var/opt/mssql/data/")
   $sql | docker exec -i viking-annotation-sql sh -c '/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -C -I -v SECURITY_LOGIN_PASSWORD=Unused-1Aa MATLAB_LOGIN_PASSWORD=Unused-1Aa'
   docker exec viking-annotation-sql sh -c '/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -C -d AnnotationTest -Q "SELECT DBVersionID, COUNT(*) FROM DBVersion GROUP BY DBVersionID HAVING COUNT(*) > 1"'
   ```

   The last query must return no rows. The two login passwords only get the script past its guard (without them it
   stops before any step); ignore the two `CREATE LOGIN` errors, as the test does not use those logins.
3. If the step does more than add a column, add a test script under `Servers/AnnotationDatabase/scripts/tests/`
   in the shape of `StructureTypeHotKey.tests.sql` (refuses any database but `AnnotationTest`, raises an error on a
   failed check, prints a pass line).
4. Never run the step against a real database. The maintainer deploys new database versions.

### 3. Carry the field through the servers and clients

1. **EF Core** (`dev`): add the property to the entity in `Servers/ConnectomeDataModelCore` and its mapping in
   `AnnotationContext.cs`; add it to the procedure result classes (`*Result.cs`) whose procedure now returns it.
2. **EF6 model** (`dev` for OData, `Net4.8` for the WCF server): `ConnectomeDataModel.edmx` must map the column, or
   OData and the WCF server silently drop it. In Visual Studio, use Update Model from Database → **Refresh** on that
   one table only; never regenerate the whole model. Check that the diff holds only the column's three entries
   (store property, conceptual property, mapping) and the regenerated entity class; a hand edit of those three
   entries plus a re-run of `ConnectomeDataModel.tt` is the same. OData builds its model by convention from these
   classes, so its `$metadata` changes: tell the people whose code reads it (Python, sbfsem-tools). A hand-written
   partial with raw SQL (like `ConnectomeEntities.ResidualField.cs`) adds a query or an entity, not a column.
3. **Proto**: add the field to the message in `AnnotationTypes.proto` with a new field number. Never renumber or
   reuse one.
4. **gRPC server**: map the field both ways in `Protos/<Type>.EF.Conversion.cs`, in any hand-built message in the
   service (for example the network query in `StructureService.cs`), and in the service's `ApplyUpdate`.
5. **gRPC client**: map it in `Clients/WebAnnotationModel.gRPC/Converters/`; a refresh from the server must not
   overwrite a value the user is editing (`IsLocallyEdited`, as for `Label`).
6. **WCF** (`Net4.8`): add a `[DataMember]` property with a new `[ProtoMember(n)]` number to
   `AnnotationServiceTypes/Types/<Type>.cs`, and map it both ways in the server's `<Type>Extensions.cs` (`Create...`
   and `Sync`).
7. **Client model and UI**: add it to `AnnotationInterfaces` and `Clients/WebAnnotationModel/Objects/<Type>Obj.cs`
   in `Net4.8` first, then the same edit under `Clients/` in `dev`. Note user-visible changes in
   `VikingChangelog.md`.
8. **Exports**: if exports should carry it, add it to `AnnotationVizLibODataClient` (the OData adapters the export
   service uses), and tell the owners of the other OData readers listed in "Who reads what" on
   [Make a change that spans repositories](make-a-cross-repo-change.md).
9. Document it in [Annotation records](https://connectomes.pitt.edu/reference/annotation-records.html).

**Old clients clear new fields.** Both servers copy every field from the client's message onto the row on update
(`ApplyUpdate` in gRPC, `Sync` in WCF). A Viking released before your change does not send the field, so an update
from it writes an empty value over it. Copy the field only when the client sent it (a proto3 `optional` field and
its `Has...` check; a `null` check in WCF). The rule for every new field: declare it `optional` in the proto,
and have `ApplyUpdate` copy it only when `Has<Field>` is set. Existing fields are left as they are, because adding
presence to them changes the wire contract for every client.

### 4. Build, test and commit

1. Build and test each tree ([Build and test the tools from source](build-and-test-from-source.md)); run the gRPC
   integration tests against the test stack.
2. Commit in the order under "Order of commits and deploys" on [Make a change that spans repositories](make-a-cross-repo-change.md),
   naming the counterpart commits.
3. Tell the maintainer the step number. He deploys the database step; then the servers (OData from `dev`, the WCF
   annotation server from `Net4.8`, the gRPC server) are deployed, then a client release.

## Troubleshooting

| Message | Cause | Fix |
|---|---|---|
| `CreateUpdateDatabase.sql stopped at DBVersion '<n>', not <m>. The first errors are above.` | Your step failed (or an earlier one) while `Reset-AnnotationTestDatabase.ps1` built `AnnotationTest`. | Read the `Msg ...` lines printed above it; fix the step. |
| `Invalid column name '<name>'` from the gRPC server or OData | The model has the property but the database the server uses has no such column. | Rebuild `AnnotationTest` with the test stack; on a real volume, wait for the maintainer to deploy the step. |
| The field is in OData but empty after editing in Viking | The WCF contract or `Sync` does not carry it. | Map it in `AnnotationServiceTypes` and `<Type>Extensions.cs` (`Net4.8`). |
| The field empties when another user edits the structure | An older client sent the update without the field. | Copy the field only when sent (see "Old clients clear new fields"). |
