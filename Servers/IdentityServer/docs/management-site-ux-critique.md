# Identity management site: UX critique

What a new lab administrator meets on the management site, measured against the Help page (the site's own model of
how things relate) and the connectomes-docs how-to pages. Findings only; the plan follows separately.

Sources: the site's views and controllers on `dev` (as deployed 2026-12-19), the Help page, and Docs RC's list of
what the docs say. Paths are under `Servers/IdentityServer/Viking.Identity.Server.WebManagement`.

## 1. The Help page's model, and where the site departs from it

The Help page groups everything into four parts, in this order:

1. **People and access:** User, Group (groups contain groups), Permission and grant, Site Administrator.
2. **Organization:** Organizational Unit, the owner of resources.
3. **Images and annotations:** Volume (the images), Annotation Context (what a user opens: a volume plus its
   annotation server(s), registration and services), Annotation Server (one annotation database; the only place
   Read, Annotate and Review are granted).
4. **Services:** Correction Service, Segmentation Service (contexts assigned on their Edit page).

Its rule for access: Access on the context decides whether a user sees it; Read, Annotate and Review on the
annotation server decide what they can do inside.

The site does not follow this:

- **The navigation is in a different order and splits the parts.** Menus: Dashboard, Organizations, Users & Access,
  My Access, Resources (contexts, servers, services together), Help, Administration. "Images and annotations" and
  "Services" are mixed in one Resources menu; annotation-server work is also under Administration (Volume Catalog
  Sync is an Annotation Servers page).
- **The central term is renamed.** Help says "Annotation Context" and defines "Volume" as the image set, "not a
  grantable resource". The site calls contexts "Volumes" almost everywhere (Index h2, Create Volume, Edit Volume,
  Delete Volume, "Access to this volume"), but the nav and breadcrumbs say "Annotation Contexts", service pages say
  "Annotation Contexts", and the context page also has an "Image Set" card. A reader cannot tell whether a "volume"
  is the images or the thing they grant Access on.
- **"Annotation Server" and "annotation database" are used for one thing.** Nav and index say Annotation Servers; the
  server's own page heads its card "Annotation Database"; the context's permission page says "Annotation database:
  X"; the context's Edit page says "Annotation Server".
- **Help says every resource has an organizational unit as its parent.** The model makes the parent optional
  (`Resource.ParentID` is nullable, "Optional parent/owner"), and the edit pages offer "None" / "No Organization".
- **The Help page is reached only from the nav.** No page that depends on a relation (context permissions, server
  details, service assignment) links to the Help entry that explains it.

## 2. One concept, several names

| Concept | Names on the site |
|---|---|
| Annotation context | Volume, Annotation Context, Context, "this volume" |
| Volume (images) | Image Set, Image Set and Mirrors, Volume (Help only) |
| Annotation server | Annotation Server, Annotation Database, database, Server |
| Organizational unit | Organization, Organizational Unit, Parent, Parent Organization, Owner ("Owned resources"), Lab ("Lab resources created") |
| Empty parent choice | None, No Organization |
| Group membership of a user | "Organizations" tab, "Organizational Memberships", "Edit Group Memberships", "Assign to organizations" (it lists groups) |
| Permission work | Permissions, Manage Permissions, Permission Management, Organization Permissions, Permissions Granted, Edit Permissions, Manage Access to this Volume, Grants, Direct grants |
| Things a service or group points at | Assigned resources (services), Member Resources (groups) |
| Roles | Assign Roles / Roles / User Role Assignments (one page); Application Roles / Roles (another page, same title) |
| Create | Create New, Create Volume, Create Organization, New Correction Service, Create Child, Add |

The user page's "Organizations" tab is the worst case: it lists groups, and the Group Delete page's heading says
"Organization".

## 3. The same topic, reached differently per object type

| Topic | Context | Annotation server | Org unit | Group | User | Services |
|---|---|---|---|---|---|---|
| Edit who has rights on it | one page with two tables (Access + the server's Read/Annotate/Review) | generic page | generic page | generic page (rights *on* the group) | none | generic page |
| See what rights it holds | — | — | — | **nowhere** | Permissions page, revoke only, names not links; Details tab shows direct context grants only | — |
| Bulk edit | yes | yes | no | no | — | segmentation yes, correction no |
| Owner field label | Create "Organizational Unit", Edit "Parent" | "Organizational Unit" | Create "Organizational Unit", Edit "Parent" | Create "Organizational Unit", Edit "Parent", Details "Parent Organization" | — | "Organizational Unit" |
| Create | Index per org, org page tab | **none** (only the catalog sync) | nav, index, "Create Child" | index, org page | "Create New" opens self-registration | index; org page for segmentation only |
| Delete | Details, Index, org page | **none** | Index only | Index flat view only | Index only | Details, Index |
| Cancel/Back goes to | Details | Details | Details | Index | Index | **Index** (Edit), Details elsewhere |
| Link volumes ↔ it | Edit page select + "Also offer" | server page lists its contexts (read-only) | org page Volumes tab | Group Edit checklist | — | service Edit checklist |

The generic permission page (used for servers, orgs, groups, services) does not show the resource's name, and
Back/Cancel are the browser's back, so after saving there is no link back to the object. The context's own
permission page does both right.

## 4. Dead ends and broken links

- **Breadcrumbs and links to a "Volumes" controller that does not exist** in the management site: Create, Delete and
  Mirrors breadcrumbs; the Administration → Resources list (context rows link nowhere; segmentation and correction
  rows have no heading).
- **The generic create wizard** (Administration → Resources, and "Create Child" on the Organizations list) throws
  for contexts and annotation servers and redirects volumes to the missing controller.
- **Org unit page** has tabs for Volumes, Segmentation Services, Child Organizations, Groups, Permissions, but none
  for its annotation servers or correction services, and no Delete.
- **Annotation server page** lists its contexts but not the services that serve them.
- **Group pages** never show what the group can do (its grants on other resources); Group Details has no Delete.
- **User Permissions page:** resources are plain text, no links; grants can be revoked but not added.
- **Invitations** exist only on the wizard's Complete page: no list, resend or revoke.
- **Pages with no view or unreachable:** GrantedPermissions Details/Create, UserRoles Details (no view), UserRoles
  create/edit/delete (TODO stubs), Home About/Contact, ApplicationUsers Create, nine unused partials.
- **Scaffold leftovers** visible to admins: page titles "Index"/"Create"/"Edit"/"Delete", headings "ApplicationUser",
  "ApplicationRole", "ResourceType", "Resource"; the user Edit page is the raw scaffold form of the account record.
- After creating an organization the site lands on a read-only permissions page, not the new organization.
- The roles page promises "may be added in the future".
- The Correction Service pages use the Segmentation icon on Create/Details/Edit.

## 5. Docs versus site

- The docs (Docs RC) already juggle the same synonyms: volume = annotation context, annotation server = annotation
  database = database, organization = organizational unit = lab. Every how-to has to explain them before the first
  step.
- Granting rights on a volume is "Manage Permissions" on contexts and servers, "Bulk Edit Permissions" on the server
  list, "switch on User" on segmentation services, and "Edit, add the context" on correction services. The docs
  describe four procedures for one idea.
- Readers expect Read on the volume; the site puts it on the server. Help explains why; the pages that grant it
  don't link there.
- "Domain Experts" is a group used only by the review site; readers look for it among permissions.

## 6. Views of the same resources

The site already offers several views, each built differently:

- **By type:** the Resources menu and Users & Access (lists per type, some with card/table toggles).
- **By organizational unit:** the org page tabs, the per-org cards on the Volumes index, the tree view on Groups.
- **Direct lookup:** none. There is no search, and the dashboard counts link to type lists only.

The walk-through shows a real need for the first two, made consistent (the org page should list every type it
owns), and for a direct lookup of one resource by name. It shows no need for other views.

## 7. What works

- The context Details page and its permission page: names the object, shows both tables (Access and the server's
  rights) on one page, links the server, returns to the context.
- The Help page diagram and glossary.
- The annotation server's "Volumes using this database" card and the Volume Catalog Sync report.
- List order is consistent (ListOrder everywhere).
