<!-- GENERATED from agent-config/improve-loop-core/architecture.md by sync_improve_loop_core.py. Edit the canonical file there, then re-sync. -->

# Architecture track: dependency graph, rules, architecture page

Shared by every improvement loop. The loop's categories are local: one file, one function. This track looks at the
whole repo. The loop's own `architecture` section (in its `scope.md` or `categories.md`) names the graph extractor, the
rule tool, where the rules live, the architecture page and the layers it starts from.

## The graph

Rebuilt with `hotspots` (at launch and with each daily report), by the extractor the loop names:

- **.NET:** project and assembly references (`ProjectReference`, `PackageReference` between the repo's own packages)
  and namespace dependencies between the repo's assemblies.
- **Python:** package and module imports between the repo's own packages (grimp, which import-linter uses).

Write the full graph to `.loop/architecture-graph.json` (nodes, edges with the referencing file, cycles) and a summary
to the ledger:

```json
"architecture": { "graphAt": "", "nodes": 0, "edges": 0, "cycles": [], "rules": 0,
                  "violations": [], "pageMismatches": [], "proposedRules": [] }
```

## The rules

Dependency rules are code, checked by a tool on every wake that changes references or imports, and in the baselines:

- **.NET:** a test project using NetArchTest (or ArchUnitNET), one test per rule, run with the other tests.
- **Python:** import-linter contracts (`layers`, `forbidden`, `independence`, `acyclic_siblings`) in the repo's
  config, run with `lint-imports`.

Rule kinds to look for: **layers** (a lower layer never references a higher one), **forbidden** (clients never
reference servers, libraries never reference applications or tests), **independence** (sibling modules never
reference each other), and **acyclic** (no cycles between projects or packages).

**New rules come from the current graph.** Codify what holds now: a rule that the graph already satisfies is added to
the rule check as a candidate (category A3) with a one-line reason in its test or contract. A rule that would fail
today is never added with a silent exemption. It becomes a decision: the violations, then the options (fix the
violations, accept named exemptions, drop the rule). An exemption exists only with the decision record that
accepted it, cited next to the exemption ([decision-records.md](decision-records.md)).

## The architecture page

C4 levels (Brown, *The C4 model*, https://c4model.com) live in two places ([docs-standard.md](docs-standard.md) Where
pages go):

- **Context and container** (the system, its users and neighbouring systems; its applications, services, databases
  and the dependencies between them) are on the umbrella site, connectomes-docs, shared by every repo.
- **Component** (the repo's own projects or packages and their dependencies) is one page in the repo, which the loop
  names.

Figures are generated from source kept next to the page (Mermaid, PlantUML or Graphviz), so a wake can regenerate
them. Both are Explanation pages and link to the decision records that shaped them.

The check (on the repo's component page, and on the umbrella's container page for the containers this repo builds):
every container or component on the page maps to nodes of the graph and every top-level node maps to a container; each
arrow on the page is backed by at least one edge, and no edge between containers is missing an arrow. Record each
difference in `architecture.pageMismatches`.

## Candidates

| Id | Candidate | Usual fix | Risk |
|----|-----------|-----------|------|
| A1 | A rule violation (new since the baseline, or recorded) | move the code or invert the dependency; a fix that changes behavior or a public API is a decision | high |
| A2 | Page and graph disagree | fix the page when the code is right; when the code drifted, it is an A1 or a decision | low |
| A3 | A rule that holds now and is not yet checked | add the test or contract | low (high when it creates the rule project) |
| A4 | A cycle between projects or packages | break it at the weakest edge; a decision if no edge is clearly wrong | high |

The first Architecture wake of a loop that has no rule check creates it (the project or config, wired into the test
run) with the rules that hold now; that commit is high risk and is reviewed. A wake never deletes or loosens a rule;
that needs a decision.

Priority: after bugs likely in real use and parity gaps, A1 and A4 rank with other correctness work; A2 ranks with docs
mismatches; A3 ranks with the rest.
