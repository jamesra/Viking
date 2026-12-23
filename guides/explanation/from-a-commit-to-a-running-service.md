# From a commit to a running service

What carries a pushed commit to the people who use it, for each kind of change, and which steps happen by
themselves.

A push deploys almost nothing. Only the documentation sites and the Pyre installer are built by GitHub Actions; every
server, the Viking client, the IIS services and the build appliance reach users when someone runs their deploy step.
So a fix that is pushed is not yet a fix that annotators have: check which route your change takes, and say in your
report which step is still to do.

## Which route each change takes

| You changed | Where it runs | What carries it there | Step-by-step |
|---|---|---|---|
| Viking client (Viking `Net4.8`, `Clients/`) | Every annotator's workstation | `PublishVelopack.ps1` builds, signs and packs; `DeployVelopack.ps1` copies the pack to the update feed. Installed clients pick it up from the feed. The signed channel needs the maintainer's code-signing key; the unsigned Viking Test channel (`-TestChannel`) does not. | Skill `deploy-viking-test` in Viking `Net4.8` (`.cursor/skills/deploy-viking-test/SKILL.md`); users: [Install Viking](https://connectomes.pitt.edu/how-to/install-viking.html) |
| OData or Export (Viking `dev`), WCF annotation server (Viking `Net4.8`) | IIS host, one copy for every volume | A build copied into the IIS host's `Services` folder; a deploy updates every volume at once. | Ask the person who runs your server. |
| Identity, gRPC annotation, corrections, proxy, certificates (Viking `dev`, `Servers/`) | Web host, in Docker | `stack.ps1 <stack> rebuild -Target web -Sync`: fast-forwards the host's checkout to what you pushed, builds the image there and recreates the container. | [Deploy and update stacks](https://github.com/jamesra/connectomes-deploy/blob/main/guides/how-to/deploy-and-update-stacks.md) |
| Segmentation server (Sam2Trainer `SegmentationServer/`) | Compute host, in Docker | `stack.ps1 viking-segmentation rebuild -Target compute -Sync`. New weights are not code: `stack.ps1 viking-segmentation model <prefix> <file.pt>`. | [Deploy and update stacks](https://github.com/jamesra/connectomes-deploy/blob/main/guides/how-to/deploy-and-update-stacks.md), [Operate the segmentation server](https://github.com/jamesra/Sam2SegmentationTrainer/blob/master/guides/how-to/operate-the-segmentation-server.md) |
| Nornir packages (`nornir-*` submodules) | Compute host, inside the `nornir:cupy` or `nornir:prod` image | The packages are baked into the image. `stack.ps1 nornir-build rebuild` only recreates the container from the image already on the host, so build (or pull) a new image first. | [Publish and pin a release image set](https://github.com/jamesra/connectomes-deploy/blob/main/guides/how-to/publish-and-pin-a-release-image-set.md), [Run the build appliance](https://connectomes.pitt.edu/how-to/run-the-build-appliance.html) |
| Pyre (`nornir-pyre`) | Workstations | A `pyre-*` or `v*` tag starts the Pyre Windows Release workflow, which publishes `Pyre-Setup.exe` as a GitHub Release. | [Installing Pyre on Windows](https://nornir.github.io/packages/pyre_install.html) |
| `.proto` files (`gRPC_Protos`) | Every server and client that uses them | Nothing on their own: each parent repository must move its submodule pointer, then deploy as above. | [Make a change that spans repositories](../how-to/make-a-cross-repo-change.md) |
| This site (connectomes-docs `main`) | connectomes.pitt.edu | The `site` workflow builds on every push to `main` and every 3 hours, and publishes to the `site` branch; the viking-docs container fetches that branch every 300 s by default. | [Add or change a page on this site](https://github.com/jamesra/connectomes-docs/blob/main/maintenance/how-to/contribute-to-this-site.md) |
| Viking reference pages (Viking `Documentation/source/`) | This site, under [Viking reference](https://connectomes.pitt.edu/reference/viking/index.html) | Pulled at the site's next build (within about 3 hours): `client/` from `Net4.8`, `server/` from `dev`. | `scripts/pull_reference.py` in connectomes-docs |
| Nornir docs (nornir `docs/`) | nornir.github.io | The Documentation workflow publishes only from `master` (or `main`). A push to `dev` builds nothing there; the page appears when `dev` is merged to `master`. | Nornir's [publishing documentation](https://github.com/jamesra/nornir/blob/dev/docs/development/publishing_documentation.rst) |

The galleries run from the Sam2Trainer checkout on the dev box, not from a stack
([Containers](https://connectomes.pitt.edu/explanation/architecture/containers.html) lists where each one runs).

## What runs by itself on a push

| Repository | Workflow | Runs on | Does |
|---|---|---|---|
| nornir | `unit-tests.yml` | push to `dev`, `master`, `main` | A fixed list of unit tests, with empty test data |
| nornir | `docs.yml` | push to `master` or `main` that touches the docs or a package | Builds nornir.github.io and publishes it |
| nornir | `pyre-windows-release.yml` | tags `pyre-*` and `v*` | Builds and publishes the Pyre installer |
| connectomes-docs | `site.yml` | push to `main`, every 3 hours | Builds this site with `-W`, runs the example checks and the accessibility check, publishes |

Viking (both branches) and Sam2Trainer have no CI. Their tests run only when you run them
([Build and test the tools from source](../how-to/build-and-test-from-source.md)), so run the tests next to your
change before you push.

## Changes a commit never deploys

- **Annotation database schema.** A new `DBVersion` step in `CreateUpdateDatabase.sql` changes nothing live; the
  maintainer applies it to each volume's database. Make the code work with the database before and after the step
  ([Add a structure type or an annotation field](../how-to/add-a-structure-type-or-annotation-field.md)).
- **Identity schema.** EF Core migrations run when the Identity container starts, so they go live with the next
  `viking-identity` deploy ([Add an EF Core migration to Identity](../how-to/add-an-identity-migration.md)).
- **Segmentation model weights.** A trained `.pt` file is served only after `stack.ps1 viking-segmentation model`.
- **Volumes.** A Nornir fix does not change volumes already built; a section changes when its build step runs again
  ([Re-run a build after a change](https://connectomes.pitt.edu/how-to/re-run-a-build-after-a-change.html)).

## Which commit is running

Images built by `stack.ps1` or `docker-build.ps1` carry the commit they were built from. On the host:

% check: skip runs on a server host against a running container
```bash
docker inspect --format '{{ index .Config.Labels "org.opencontainers.image.revision" }}' <container>
```

An empty answer means the image was built some other way, and its commit is unknown. Compare a
commit with what you pushed with `git log --oneline <commit>..origin/<branch>`. For the IIS services, the person who
deployed records the commit.
For the Viking client, the pack takes its version from `ApplicationVersion` in
`Clients/Viking/Viking/Viking.csproj`, and `DeployVelopack.ps1` raises the patch number there after a verified
production copy; so after a release the project file is one patch ahead of the feed.

## Related pages

- [Make a change that spans repositories](../how-to/make-a-cross-repo-change.md): the order of pushes when one change
  touches several repositories.
- [Containers](https://connectomes.pitt.edu/explanation/architecture/containers.html): what runs on each host.
- [Roll back an image](https://github.com/jamesra/connectomes-deploy/blob/main/guides/how-to/roll-back-an-image.md): when a deploy breaks something.
