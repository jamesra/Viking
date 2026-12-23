# Make a change that spans repositories

Change a `.proto` file, the annotation database or the OData model, or a Viking client fix, so that every repository
that reads it is updated in the same piece of work and released clients keep working.

The repositories, branches and build commands are on [Build and test the tools from source](build-and-test-from-source.md).
What each server does is on [Containers](https://connectomes.pitt.edu/explanation/architecture/containers.html).

## Who reads what

| You change | Also update |
|---|---|
| `gRPC_Protos/` `Annotation/*.proto` | Viking `dev`: `Servers/GrpcAnnotationService`, `Clients/WebAnnotationModel.gRPC` |
| `gRPC_Protos/` `SectionCorrection/*.proto` | Viking `dev`: `Servers/GrpcSectionCorrectionService`, `Clients/Viking.SectionCorrectionClient`; Viking `Net4.8`: `SectionCorrectionServiceTypes.gRPC` |
| `gRPC_Protos/` `Segmentation/SAM2/*.proto` | Sam2Trainer: `SegmentationServer/segmentation_grpc` (committed Python stubs) and the copies in `annotation-gallery/seg_proto`; Viking `dev` and `Net4.8`: `SegmentationServiceTypes.gRPC` |
| `gRPC_Protos/` `Common/geometry.proto` | Everything above |
| Annotation database schema | Viking `dev`: `Servers/SQL/DatabaseCreateUpdate/CreateUpdateDatabase.sql` and its copies (below) |
| OData model (`Servers/ConnectomeODataV4`, built on the EF6 model `Servers/ConnectomeDataModel`) | Nornir `nornir-buildmanager/nornir_buildmanager/operations/segmentationtraining` (training-set export); Sam2Trainer annotation gallery and converter; outside tools that read OData |
| Viking client code (`Clients/` in `Net4.8`) | The same file under `Clients/` in Viking `dev`, where the code matches |

Before you edit, search every checkout for the name you are changing (message, field, RPC, OData property, column)
and list each hit. What each RPC does is in the [gRPC protocol reference](https://connectomes.pitt.edu/reference/viking/server/developerdocs/grpc/toctree.html).

## Keep released clients working

Installed Viking clients and outside tools cannot update the moment a server changes.

- In a `.proto`, add a field with a new number. Never renumber, reuse or change the type of a field.
- Removing or renaming a field or RPC that released clients send or read needs the maintainer's agreement first.
- A server-side fallback for an old client lasts only until the next client release; note in the commit which release
  removes it. Otherwise migrate the data and delete the old path.

## Change a `.proto`

1. Edit the file in `gRPC_Protos` (never anywhere else) inside your Viking `dev` checkout. Check the submodule is on
   `master`, not detached, then commit and push it:

   ```powershell
   git -C Viking/gRPC_Protos switch master
   git -C Viking/gRPC_Protos commit -am "<what and why>"
   git -C Viking/gRPC_Protos push
   ```

2. In Viking `dev`, update the servers and gRPC clients, build (the C# types are regenerated at build time), test,
   and commit the code with the new `gRPC_Protos` pointer:

   ```powershell
   git -C Viking add gRPC_Protos
   ```

3. In Viking `Net4.8`, if its projects use the changed file, move its own `gRPC_Protos` checkout to the same commit,
   build, and commit the pointer.

4. In Sam2Trainer, for segmentation or geometry protos: move its `gRPC_Protos` submodule to the same commit,
   regenerate the server stubs, run the server tests, and commit:

   ```bash
   cd Sam2Trainer/SegmentationServer/segmentation_grpc
   python -m segmentation_grpc
   ```

   The annotation gallery keeps its own copy of the proto and stubs in `annotation-gallery/seg_proto`, with the
   source commit in `PROTO_COMMIT`; update both, as its
   [README](https://github.com/jamesra/Sam2SegmentationTrainer/blob/master/annotation-gallery/seg_proto/README.md)
   ("Regenerating") describes.

5. Name the counterpart commits (repository and short SHA) in each commit message, so either side can be traced.

## Change the annotation database

Real annotation databases are created and upgraded only by `Servers/SQL/DatabaseCreateUpdate/CreateUpdateDatabase.sql`.

1. Append a new step numbered one past the highest `DBVersionID` in the script, in the same shape as the steps
   before it. Never edit an earlier step: databases that ran it will not run it again.
2. Mirror the change in the copies that hold the same object, in the same commit: the SSDT project
   (`Servers/AnnotationDatabase`), `Servers/AnnotationDatabase/scripts/minimal-schema.sql`, and the EF models in
   `Servers/ConnectomeDataModelCore` (gRPC) and `Servers/ConnectomeDataModel` (EF6, OData). A change made only in a copy never reaches a deployed database.
3. Test the step on the throwaway `AnnotationTest` database, then run the script again over the same database to show
   the step is skipped. The steps are in
   [add a structure type or an annotation field](add-a-structure-type-or-annotation-field.md);
   `Reset-AnnotationTestDatabase.ps1` drops the database each time, so it cannot show the skip.

4. Never run it against a real database. The maintainer deploys new database versions.

If the change shows in OData, update the OData consumers in the table above and the
[annotation records](https://connectomes.pitt.edu/reference/annotation-records.html) page.

(change-viking-client-code)=
## Change Viking client code

1. Make the fix in Viking `Net4.8` (the client people run) and build and test there.
2. Make the same edit under `Clients/` in Viking `dev` where the code matches, and build both
   `Clients/Viking.sln` and `Everything.sln`.
3. A fix made first in `dev` that affects the WCF client goes back to `Net4.8` the same way.

## Order of commits and deploys

1. `gRPC_Protos` (`master`).
2. Viking `dev` (pointer, servers, gRPC clients).
3. Viking `Net4.8` (pointer, WCF client).
4. Nornir: commit in the submodule, then the umbrella pointer
   ([Ship a Nornir change across submodules](https://github.com/jamesra/nornir/blob/dev/guides/how-to/ship-a-nornir-change-across-submodules.md)).
5. Sam2Trainer (`master`): pointer, regenerated stubs.

Deploy servers before clients: protocol and server changes first, then models, then a client release.
Record the reason for the change in each affected repository's `docs/publication_notes.md`.
