# How Nornir, Viking and Sam2Trainer fit together for a developer

The three code bases never call each other's code. They meet only through files and services: the volume files Nornir
writes, the annotations Viking saves, the training sets and models Sam2Trainer reads and writes, and the shared
`.proto` files. This page shows those meeting points, so you know which other repository a change can reach.

That matters for accuracy. Every outline an annotator draws is stored against the tissue image Nornir placed, and every
outline SAM2 proposes was learned from outlines annotators drew. A change that one side reads differently from the
other moves an outline off its membrane without an error. What runs where is on
[Containers](https://connectomes.pitt.edu/explanation/architecture/containers.html); this page is about what the repositories hand each other.

## The data loop

```mermaid
flowchart TB
    accTitle: The data loop between Nornir, Viking and Sam2Trainer
    accDescr: Nornir's nornir-build turns raw TEM tiles into volume files, which annotators trace in the Viking client, saving annotations to SQL Server. ExportTrainingData reads the annotations over OData with the volume files to make a training set, Sam2Trainer trains a model on it, and the segmentation server serves the model and sends proposed outlines back to Viking.
    raw[("Raw TEM tiles")] --> nb["nornir-build<br/>(Nornir)"]
    nb --> vf[("Volume files: tiles,<br/>.mosaic, .stos, VikingXML")]
    vf --> vk["Viking client<br/>(Viking Net4.8)"]
    vk --> ann[("Annotations<br/>(SQL Server)")]
    ann -->|"OData"| ex["ExportTrainingData<br/>(Nornir)"]
    vf --> ex
    ex --> ts[("Training set")]
    ts --> tr["Trainer<br/>(Sam2Trainer)"]
    tr --> mo[("Model .pt and<br/>.model.json")]
    mo --> ss["Segmentation server<br/>(Sam2Trainer)"]
    ss -->|"proposed outlines"| vk
```

Summary: Nornir turns raw tiles into volume files; annotators trace on them in Viking and the outlines go to SQL Server;
Nornir exports those outlines with their image crops as a training set; Sam2Trainer trains a model on it; the
segmentation server serves the model, and Viking shows its proposals for the annotator to accept or correct.

Three readers sit beside the loop and are left out of the picture: the section-correction server (Viking `dev`) reads
the volume files and annotations and publishes correction sets; the trainer also reads the VikingXML, `.stos` files and
published correction sets, to carry an outline from one section onto the next; the segmentation server reads the
VikingXML and tiles itself when it segments a saved annotation.

## The code contract: one set of `.proto` files

```mermaid
flowchart TB
    accTitle: One set of .proto files
    accDescr: The one set of .proto files feeds three checkouts: Viking dev, Viking Net4.8 and Sam2Trainer.
    pr[(".proto files")] --> vd["Viking<br/>dev"]
    pr --> vn["Viking<br/>Net4.8"]
    pr --> st["Sam2<br/>Trainer"]
```

Summary: the gRPC messages are defined once, in the `gRPC_Protos` repository, which is a git submodule of both Viking
checkouts and of Sam2Trainer. Each parent pins its own commit of it.

C# types are generated at build time; Sam2Trainer commits its generated Python stubs. A `.proto` change reaches a
repository only when that repository moves its submodule pointer, so for a while each one may build against a different
commit. The order of the steps is on [Make a change that spans repositories](../how-to/make-a-cross-repo-change.md).

## Who writes and who reads each artefact

| Artefact | Written by | Read by | Details |
|---|---|---|---|
| Raw TEM tiles | SerialEM, on the lab NAS | Nornir | [How Nornir builds a volume](https://connectomes.pitt.edu/explanation/nornir-tem-pipeline.html) |
| Tile pyramids and tilesets | Nornir (`nornir-build`) | Viking client (through the IIS tile server), segmentation server, `ExportTrainingData` | [How a volume folder is organised](https://connectomes.pitt.edu/explanation/nornir-volume-structure.html) |
| `.mosaic`, .stos, VikingXML | Nornir (`nornir-build`, Pyre for `.stos`) | Viking `Geometry` and `VolumeModel` (both branches), corrections server, segmentation server, trainer | [Transform files across the repositories](https://github.com/jamesra/nornir/blob/dev/guides/explanation/transform-files-across-the-repositories.md) |
| Annotations | Viking client through the WCF annotation server (Viking `Net4.8`); gRPC clients through the gRPC annotation server (Viking `dev`) | OData (Viking `dev`), DataExport, segmentation server, `ExportTrainingData`, the galleries | [Annotation data model](https://connectomes.pitt.edu/explanation/annotation-data-model.html), [Annotation records](https://connectomes.pitt.edu/reference/annotation-records.html) |
| Correction sets | Section-correction server (Viking `dev`) | gRPC annotation server, DataExport, Viking client, trainer | [Operate the section-correction service](../how-to/operate-the-section-correction-service.md) |
| Training set | Nornir `ExportTrainingData` | Sam2Trainer trainer | [Export a training set](https://connectomes.pitt.edu/how-to/export-a-training-set.html) |
| Model weights (`.pt`) and manifest (`.model.json`) | Sam2Trainer `sam2-em-export-serve` | Segmentation server; Viking reads the manifest's facts from the server | [Train a segmentation model](https://connectomes.pitt.edu/how-to/train-a-segmentation-model.html) |
| `.proto` files | `gRPC_Protos` | Viking `dev`, Viking `Net4.8`, Sam2Trainer | [Add a gRPC call end to end](../how-to/add-a-grpc-call.md) |

## What it means for a change

- **Find the artefact first.** If your change alters what a file or message holds, every reader in its row must agree
  before the writer ships it. Search all checkouts for the name you change, as
  [Make a change that spans repositories](../how-to/make-a-cross-repo-change.md) says.
- **A Questionable tag keeps a trace out of training.** `ExportTrainingData` writes each crop's Questionable-tagged
  location ids to `manifest.jsonl`, and the trainer skips them. The tag is the only per-annotation switch in
  Viking; the gallery's reject is the other, and it does not touch the annotation.
- **Annotations are the slowest thing to fix.** Volume files can be rebuilt and models retrained, but an annotation
  saved against a wrong transform stays wrong until someone finds it. Changes to the volume files follow
  [Keeping annotations safe while rebuilding](https://connectomes.pitt.edu/explanation/keeping-annotations-safe-while-rebuilding.html).
- **The Viking client exists twice.** Annotators run Viking `Net4.8`; the readers of the volume files and the
  annotation model are copied in Viking `dev`
  ([Shared C# libraries across dev and Net4.8](shared-csharp-libraries-across-dev-and-net48.md)).
- **A push carries nothing to users by itself.** Each artefact's writer has its own deploy step
  ([From a commit to a running service](from-a-commit-to-a-running-service.md)).

## Related pages

- [Build and test the tools from source](../how-to/build-and-test-from-source.md): the repositories and their branches.
- [Your first change to Viking](../tutorials/your-first-change-to-viking.md): a small change, from clone to tested.
- [How automatic segmentation works](https://connectomes.pitt.edu/explanation/automatic-segmentation.html): what the model does with an annotator's prompt.
