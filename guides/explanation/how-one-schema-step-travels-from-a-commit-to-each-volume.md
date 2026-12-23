# How one schema step travels from a commit to each volume

What happens between a developer committing a new `DBVersion` step and every volume's annotation servers using
it, who does each part, and which servers must be rebuilt.

A volume's traced cells, synapses and links live in its own annotation database. The schema of those databases
changes one numbered step at a time. A pushed step changes no database and no server: each volume's database
moves when James applies the step to it, and each server sees the change only when it is rebuilt and deployed
with code that uses it. Between those moments, volumes and servers can be at different steps, and that is where
failed saves and wrong export values come from.

```mermaid
flowchart TB
  accTitle: How one schema step reaches each volume
  accDescr: Step N is added to CreateUpdateDatabase.sql on Viking dev, with its copies and models updated in the same commit, and tested on the throwaway AnnotationTest database. Pushing changes no database or server. James then applies step N to each volume's database, and the servers that use the change are rebuilt and deployed.
  A["Step N added to<br/>CreateUpdateDatabase.sql<br/>(Viking dev)"] --> B["Copies and models<br/>updated in the same commit"]
  B --> C["Tested on the<br/>throwaway AnnotationTest"]
  C --> D["Pushed: no database<br/>and no server changed"]
  D --> E["James applies step N<br/>to each volume's database"]
  E --> F["Servers that use the change<br/>are rebuilt and deployed"]
```

## 1. One script, one commit

Every deployed annotation database is created and upgraded by one file:
`Servers/SQL/DatabaseCreateUpdate/CreateUpdateDatabase.sql` on Viking `dev`. Each step is guarded by its number
(`if not exists ... DBVersionID = N`) and ends by writing that number into the database's `DBVersion` table. So
the script can be run on any database at any step, and runs only the steps that database lacks. Earlier steps are
never edited; a mistake is fixed by a new step.

Viking `Net4.8` has no copy of its own any more: since 2026-12-06 its file of that name only points to the `dev`
script.

In the same commit, the developer mirrors the change into the copies the code and tests use: the SSDT project,
the smoke-test schema, and the EF Core model the gRPC service is built from. `SchemaDriftTests` replays the whole
script and fails when the EF Core model has drifted from it. The developer's steps:
[Add a structure type or an annotation field](../how-to/add-a-structure-type-or-annotation-field.md); the rule in
the code: [annotation-schema-changes](https://github.com/jamesra/Viking/blob/dev/.cursor/rules/annotation-schema-changes.mdc).

The step is run only on the test stack's `AnnotationTest` database before the push, never on a volume.

## 2. Each volume's database moves separately

James applies new steps to the volumes' databases himself. Nobody else runs the script, or any part of it, on a
real database, and the docs never suggest it.

Until he has, a volume's database stays at its old step, and different volumes can be at different steps. What an
operator does is read-only: compare a database's highest `DBVersionID` with the highest step in Viking `dev` and
hand the numbers to James.

Some steps change data, not only structure. Step 105 fixed the units of a structure's volume and recomputed the
stored values, so an export of the same cell gives a different `Volume` before and after that step reached its
database. A scientist comparing exports across time or across volumes needs to know the step each one was taken
at ([Make an analysis reproducible](https://connectomes.pitt.edu/how-to/make-an-analysis-reproducible.html)).

## 3. Which servers must be rebuilt

No server checks the schema version when it starts, and none changes the database when it is deployed. Each one
was built against a data model, and finds a missing object only when a request needs it.

| Server | Who uses it | Built from | Model | Rebuild when the step | Deployed by |
|---|---|---|---|---|---|
| gRPC annotation service | VikingAU (dev box, one container per volume); the web host's stack | Viking `dev` | EF Core (`ConnectomeDataModelCore`), updated in the step's own commit, plus procedure calls in `AnnotationContextProcedures.cs` | adds or changes a table, column or procedure signature the service maps or calls | The person who runs the server (James approves RC1 and RC2); [Deploy and update stacks](https://github.com/jamesra/connectomes-deploy/blob/main/guides/how-to/deploy-and-update-stacks.md) |

A step that only changes a procedure's body (same name and parameters), an index or a grant needs no rebuild: the
servers call the procedure by name, and the change is live on a volume as soon as James has applied it there.

## 4. The order that keeps every volume working

The two kinds of deploy differ in how many volumes one deploy reaches:

- **IIS services:** one copy of the binaries serves every volume. A new OData or WCF build that needs
  step N breaks every volume whose database lacks it. So every volume served from the IIS host needs the step
  before that build goes there.
- **The dev box's gRPC containers:** one per volume, so RC1 and RC2 can move separately. But they share the
  `viking-annotation:latest` tag, and a container takes whatever the tag holds when it is next recreated.

Developers make the code work against a database both before and after the step, so a server deploy and a
database step never have to happen at the same moment. When that is not possible, the database comes first.

## What goes wrong when they are out of step

| Out of step | What users see |
|---|---|
| The database has step N; no server was rebuilt | Nothing breaks. The new column or object is simply not served yet. |
| A step that recomputes values reached some volumes only | Exports of different volumes, or of one volume at different dates, disagree for the same measure. |

## Who does what

| Who | Does |
|---|---|
| Developer | Writes the step and mirrors it, tests it on `AnnotationTest`, pushes. |
| James | Applies the step to each volume's database. |
| Operator | Checks each volume's step read-only and hands the numbers to James; after his go-ahead, rebuilds and deploys the servers in section 3. |
