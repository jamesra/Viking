# Identity management site: UX plan

Built from the accepted critique (`Servers/IdentityServer/docs/management-site-ux-critique.md`). The goals: one
name per concept, one way to do each thing on every object type, a direct route to every resource, and resources
still organizable by organization. Fewer screens where two did the same job. No new features except where the
critique found a gap (direct lookup, rights a group holds).

## 1. The framing: Volume and Annotated Volume

A historic `.VikingXML` mixes three things: images, transforms, and sometimes annotations. The site separates them:

- **Volume**: images + transforms. One build of the sections and their registration, described by a VikingXML, with
  its mirrors. Code name `Volume`. Not a grantable resource.
- **Annotation server**: one annotation database (annotations, and the Read, Annotate and Review rights on them).
- **Annotated Volume**: one volume together with the annotation database(s) shown on it. It is what a user opens in
  Viking, and the unit of a project. Code name `AnnotationContext`; the code name stays, only the site's words change.

The model already has this shape: an AnnotationContext links one Volume to a default annotation server and,
through `AnnotationContextServers`, to alternates. So several annotated volumes can share one volume (RC2, RC2-Pitt
and RC2-Cleaned today), and one annotated volume can show more than one annotation database.

Rights stay where they are: **Access** on the annotated volume decides whether a user sees it; **Read, Annotate and
Review** on the annotation server decide what they can do with its annotations. With more than one database in an
annotated volume, each database keeps its own rights. Moving rights onto the annotated volume would be a model
change and is not in this plan.

## 2. Glossary (one name each, used on every page, in Help and in the docs)

| Concept (code name) | Name on the site | Not used any more |
|---|---|---|
| AnnotationContext | **Annotated Volume** (short form in tables: "Annotated volume") | Annotation Context, Context, Volume (for the context), "this volume" |
| Volume | **Volume** (its page: "Volume and mirrors") | Image Set, Image Set and Mirrors |
| AnnotationServer | **Annotation server** (Help: "one annotation database") | Annotation Database, Database, Server |
| OrganizationalUnit | **Organization** | Organizational Unit, Parent, Parent Organization, Owner, Lab |
| Group | **Group** | "Organizations" on the user page |
| Permission granted on a resource | **Permission**; the page is **Permissions** | Grants, Rights, Access Manager page names, Permission Management, Permissions Granted |
| Correction / Segmentation service | **Correction service**, **Segmentation service** | |
| Contexts a service serves, members of a group | **Assigned annotated volumes** (services), **Members** (groups) | Member Resources, Assigned resources |
| Empty choice for Organization | **None** | No Organization |

Verbs: **Create <type>**, **Edit**, **Delete**, **Permissions**, **Back to <list>**. Cancel on an Edit page goes to
the object's page.

Help already defines "Volume" as images and transforms, so Help keeps that and renames "Annotation Context" to
"Annotated Volume". The site's pages, which today call the context "Volume", change to "Annotated Volume".

## 3. One pattern per topic

- **Every object page** (annotated volume, annotation server, organization, group, user, service) has the same
  header: the object's type and name, its Organization link (if any), and the buttons **Permissions**, **Edit**,
  **Delete**, **Back to <list>**. The annotation server has no Delete: the Volume Catalog Sync creates and removes
  servers, and the page says so with a link to Help.
- **Annotated volume page:** two cards, matching the framing.
  - **Volume:** its name, VikingXML URL, registration (StosGroup), mirrors, and the other annotated volumes that use
    the same volume. Links to "Volume and mirrors".
  - **Annotation servers:** the default first, then the alternates from `AnnotationContextServers`, each linking to
    its server page. Read-only here; editing alternates is not in this plan.
- **Annotation server page:** lists the annotated volumes that show it.
- **Permissions page:** one page for every type, laid out like today's annotated-volume permission page. It names
  the object, shows the permissions that type has, and returns to the object's page after Save or Cancel (no
  browser-back).
- **Organization page:** one **Resources** list of everything the organization holds, grouped by type (annotated
  volumes, annotation servers, groups, services, child organizations), each group with its own **Create <type>**
  link. This replaces the per-type tabs, which miss annotation servers and correction services.
- **Rights held:** the user page and the group page both show "Permissions held": every permission, direct and
  through groups, with the resource names as links. The user's separate "All Permissions" page and its tab merge
  into this one list.
- **Views:** by type (the menus), by organization (the organization page), and a direct lookup: a search box in the
  menu bar that finds any annotated volume, volume, server, service, group, organization or user by name and opens
  its page. No other views.
- **Help links:** each page that depends on a relation links to the matching Help entry (a small "?" next to
  Permissions, Volume, Annotation server, Organization, Assigned annotated volumes).

## 4. Changes, smallest first

Each step is one commit with its docs changes, deployed when it is done (James: restarts are fast, as many as
needed).

**Fix what is broken, and rename**
1. Fix the links to the missing "Volumes" controller: breadcrumbs on Create, Delete and Mirrors, and the
   Administration → Resources list.
2. "Create Child" on the Organizations list opens Create Organization with the parent filled in. Remove the generic
   create wizard, which fails for annotated volumes and annotation servers. Every type keeps its own Create page.
3. Apply the glossary to page titles, headings, menu items, buttons, breadcrumbs and field labels. Rename the
   user's "Organizations" tab to "Groups" and merge it with the read-only Groups tab. Fix the "Organization" heading
   on Group Delete, and the Correction service icon.
4. Delete dead pages: the UserRoles stubs, Home About/Contact, the unreachable user Create view, the
   GrantedPermissions Details/Create actions with no view, and the nine unused partials. Give the scaffold page
   titles real names.

**One pattern**
5. The annotated volume page's Volume and Annotation servers cards; the server page's list of annotated volumes.
6. One Permissions page for every type (name, type, return link), replacing the generic page and its browser-back.
7. The same header on every object page; add Delete to the organization, group and user pages; Cancel on Edit
   returns to the object.
8. The organization page's single Resources list with Create links per type.
9. "Permissions held" on the user and group pages.
10. Replace the scaffold user Edit page with a form for name, email and phone.
11. After Create Organization, open the new organization's page.

**Lookup and Help**
12. The search box.
13. The Help page wording (the framing in section 1, the glossary, and "a resource may belong to an organization",
    which matches the optional parent in the model), plus the "?" links.
14. The menu order follows Help: Users & Access, Organizations, Annotated Volumes, Volumes & Annotation servers,
    Services, Help, Administration. Volume Catalog Sync stays on the Annotation servers page only. Administration →
    Resources goes away, since the search box replaces it.

## 5. Docs pages that change with it (Docs RC)

`add-a-volume-to-the-services`, `manage-users-and-permissions`, `retire-a-volume`, `bring-back-…`,
`tell-users-about-a-change`, `operate-the-segmentation-server`, `retire-or-rename-a-segmentation-model-row-safely`,
`switch-a-volumes-default-transform`, and the glossary. Each page uses "Annotated Volume" for what users open and
"Volume" for images and transforms. Docs RC changes each page in the same deploy as the site step it describes.

## 6. Not in this plan

- Moving Read/Annotate/Review onto the annotated volume (a model change).
- Editing an annotated volume's alternate annotation servers on the site, and showing several databases at once in
  Viking (client work).
- Renaming `AnnotationContext` in code, the database or the protos.
- An invitations list, resend or revoke. The critique found the gap, but nothing is asked for yet.
- Bulk edit for more types.

## Decided

James accepted this plan on the review site (q002257, 2026-12-21), with the recommended **Organization**.
