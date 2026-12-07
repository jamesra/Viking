############
Segmentation
############

``viking-segmentation`` runs ``SegmentationServer/docker-compose.yml`` from the Sam2Trainer checkout (``SAM2TRAINER_REPO_ROOT_HOST``; moved from Viking 2026-11-20) on the GPU compute
host. Every container is the same image with a different model and listens only with TLS.

=======================  ======================  ===============================================
Service                  Host port (TLS)         Hostname
=======================  ======================  ===============================================
segmentation-server      40443, demo 40444       ``VIKING_HOSTNAME_SEGMENTATION``,
                                                 ``..._SEGMENTATIONDEMO``
<prefix>.segmentation    per row (see below)     ``<prefix>.segmentation.<VIKING_DOMAIN>``
=======================  ======================  ===============================================

``segmentation-server`` is the default model (``SAM2_CHECKPOINT`` in the run env). Every other model
is a row of ``<root>/Run/viking-segmentation/models.json``; ``Initialize-DockerHost.ps1`` copies an
empty table there (Sam2Trainer ``deploy/examples/example.viking-segmentation.models.json``). Nothing about the
other models is in the compose file, the proxy or ``host.env``: a row is the whole definition.

.. code-block:: powershell

   stack.ps1 viking-segmentation model v3 sam2_em_v3_epoch_9.pt   # add or change a server, start it
   stack.ps1 viking-segmentation model v5 v5/serve_epoch4.pt      # weights in a subfolder
   stack.ps1 viking-segmentation model v3                         # recreate it with the stored weights
   stack.ps1 viking-segmentation model                            # every row
   stack.ps1 viking-segmentation model -Remove v3                 # delete the row and its container

``model`` runs ``SegmentationServer/rebuild-and-start.ps1`` (Sam2Trainer) (``-h`` lists everything). It
checks the weights file, updates ``models.json``, writes ``compose.generated.yaml`` next to it
(merged by ``stack.ps1`` after ``docker-compose.yml``; each generated service extends the
``segmentation-model`` template there) and starts the selected servers. Image build or pull is
separate (``build``, ``pull``). A row has:

================================  ===========================================================================
Field                             Meaning
================================  ===========================================================================
``prefix``                        DNS label; the service is ``segmentation-<prefix>``
``model``                         weights file in the models folder, or a path below it
``port``                          host port when published (default: next free from 40445)
``hostname``                      full host name; default ``<prefix>.segmentation.<VIKING_DOMAIN>`` (under the
                                  bare ``VIKING_HOSTNAME_SEGMENTATION``); needs a wildcard, see TLS
``network``                       ``backend``, ``published`` or ``macvlan`` (below)
``mac``, ``ip``,                  macvlan only: the DHCP-reserved MAC and IP, and the name sent with the request
``dhcpHostname``
``identitySegmentationService``   Identity SegmentationService resource name (local tilesets, below)
``cacheMaxMemoryBytes``           cap on the cache's host memory: encoded tiles plus embeddings moved off the
                                  GPU (server default 8 GiB); lower it when several model containers share one
                                  host's RAM
================================  ===========================================================================

How the proxy reaches a model server
------------------------------------

- ``backend`` (the default when ``VIKING_BACKEND_NETWORK`` is set in ``host.env``): ``viking-proxy`` runs
  on this host and shares that Docker network, so it reaches ``segmentation-<prefix>:443`` by name and
  nothing is published. Add ``stacks/viking-proxy/compose.backend.yaml`` (connectomes-deploy) to the
  proxy's ``STACK_COMPOSE_OVERLAYS``; ``stack.ps1`` creates the network when it is missing. Use this
  whenever the proxy and the server are on the same machine.
- ``published``: the server publishes host port ``port`` (and its demo page on ``port`` + 100,
  bound to loopback) and the proxy on another host
  reaches ``SEGMENTATION_UPSTREAM_HOST:<port>`` (default ``VIKING_COMPUTE_HOST``). Open the ports from
  the web host only.
- ``macvlan``: the server has its own MAC and IP on the LAN, like the default server in
  ``docs/segmentation-host.md`` (connectomes-deploy). The row needs ``mac`` and ``ip``, and the run env
  needs ``SEGMENTATION_LAN_PARENT``, ``SEGMENTATION_LAN_SUBNET`` and ``SEGMENTATION_LAN_GATEWAY``. A
  ``segmentation-net-<prefix>`` container holds the network and the DHCP lease. The proxy reaches
  ``<ip>:443``.

The script writes the proxy's lines (``<host name> <upstream>;``) to
``<root>/Data/viking-segmentation/proxy-models.map`` and the host names to ``cert-names.names``. On
the proxy host, ``segmentation.map`` goes in ``Data/viking-proxy/models.d/`` (``viking-proxy``
includes it in its SNI map) and ``segmentation.names`` in ``Data/viking-certs/names.d/``
(``viking-certs`` adds the names to the certificate on its next cycle, every 12 hours). When those stacks run on the
same host, set ``SEGMENTATION_PROXY_MAP_DIR`` and ``SEGMENTATION_CERT_NAMES_DIR`` in the run env and the
script writes them there; when the names changed and ``TLS_MODE`` is not ``manual``, ``stack.ps1`` then restarts
``viking-certs`` so the new name is requested at once, and the renewer restarts the model servers when the
certificate arrives. Restart ``viking-proxy`` after the map changes. Creating the DNS record for a
new name is up to you.

Prebuilt image
==============

By default the target builds the image (``viking-segmentation-server:latest``), which takes a long
time for CUDA and torch. To build once and pull everywhere else, push it to GHCR from the machine
that built it (nornir checkout; ``docker login ghcr.io`` with a PAT that has ``write:packages``):

.. code-block:: powershell

   stack.ps1 viking-segmentation build
   nornir-docker\docker-push.ps1 -Images segmentation

This pushes ``ghcr.io/jamesra/viking-segmentation-server:latest`` and ``:<Viking short SHA>``. The
image holds no weights other than Meta's public checkpoint, and no certificates or secrets. A new
GHCR package is private, so each pulling host needs ``docker login ghcr.io`` with ``read:packages``.

On the new host, use either of these:

- ``nornir-docker/docker-pull.ps1 -Images segmentation`` pulls ``:latest`` and tags it
  ``viking-segmentation-server:latest``. Then ``stack.ps1 viking-segmentation up`` starts it without
  building.
- Set ``VIKING_SEGMENTATION_IMAGE=ghcr.io/jamesra/viking-segmentation-server:latest`` (or a SHA tag) in
  the run env. Then ``stack.ps1 viking-segmentation up -Target compute -Images ghcr``, run from the dev box,
  pulls it first.

Use ``up`` or ``restart`` to pick up a new image, not ``rebuild``, because ``rebuild`` builds on the host.

Models
======

Weights and their ``<stem>.model.json`` manifests go in ``<root>/Data/viking-segmentation/models``
(``SEGMENTATION_MODEL_HOST``), mounted read-only at ``/models``. The default model's file is
``SAM2_CHECKPOINT``; every other model's file is the ``model`` of its row. Weights load only at
process start: after replacing a file, ``stack.ps1 restart viking-segmentation`` (or ``model
<prefix>`` for one server). Manifest format and model naming: Sam2Trainer ``SegmentationServer/README.md``.

Caches
======

Each container has its own torch inductor and tile-embedding cache under
``<root>/Data/viking-segmentation/cache/segmentation-<name>-{inductor,embeddings}``
(``SEGMENTATION_CACHE_DIR``), because a server deletes other checkpoints' folders in its cache. The
one-shot ``segmentation-init`` creates the folders and gives them to the image's non-root user. On
the Windows dev box, set ``SEGMENTATION_CACHE_DIR=D:/Docker/cache`` to keep the old model caches.

The inductor and embedding folders can be deleted while the container is stopped; they refill. The
embedding disk cache is off unless ``SEGMENTATION_EMBEDDING_CACHE_MAX_BYTES`` is a positive cap; while it
is off, a server deletes the embedding folders earlier releases left at startup.

The **segmentation-results store** is different: ``<SEGMENTATION_CACHE_DIR>/segmentation-results``
(``SEGMENTATION_RESULTS_HOST``), one SQLite file per volume, shared by every model container of the
host. Besides cached answers it holds the gallery's **manual traces**: outlines reviewers retraced, which
exist nowhere else because the gallery cannot write to the annotation database. **Never delete this
folder or its files.** Its size is capped per volume file (``SEGMENTATION_RESULTS_MAX_BYTES``, default
16 GiB; ``SEGMENTATION_RESULTS_MAX_AGE_DAYS``, default none); eviction never removes manual traces or rows
linked to a job. Keep it on local disk: SQLite locking over a network share is not safe. Details:
Sam2Trainer ``SegmentationServer/README.md``.

Local tilesets
==============

A container can read the tiles of some annotation contexts itself instead of asking the Viking
client to render and upload every cell. In the Identity management site, give the container's
SegmentationService resource **Assigned resources**: annotation contexts, or the groups and
organizational units that hold them (a group can hold resources, so group contexts by where their
storage is). Correction services are assigned the same way. Then set, in the run env:

- nothing for the ``segmentation`` client's secret: ``VIKING_SEGMENTATION_CLIENT_SECRET`` is generated once by
  ``stack.ps1 secrets new viking-identity`` into the host secrets.env (``Run/_host/secrets/secrets.env``),
  which Identity and the server read under that name. The issuer and Permissions API are the host-wide
  ``VIKING_IDENTITY_URL`` / ``VIKING_IDENTITY_API_URL``;
- ``SEGMENTATION_IDENTITY_SERVICE`` for the default server, and ``identitySegmentationService`` in a row of
  ``models.json`` for the others: the resource name of each container's SegmentationService.

The server reads plain greyscale cells in mosaic space from the context's VikingXML tilesets over
HTTP and keeps them in its tile store; anything else (pyramid-only sections, blended or coloured
channels, volume-space views) is still uploaded by the client. Without these settings every cell
comes from the client, as before.

TLS
===

Every container reads ``fullchain.pem`` and ``privkey.pem`` from one folder, mounted at ``/tls``, and waits
``SEGMENTATION_TLS_WAIT_SECONDS`` (120) for the files, then exits; ``restart: unless-stopped`` retries. Two
choices for the folder:

- **The certificate manager (default):** ``Certs/<TLS_CERT_NAME>/``, filled by ``viking-certs`` in any of its
  modes. The compute host gets the certificate with ``stack.ps1 certs push -From web`` (run on the dev
  box), which copies ``Certs/<TLS_CERT_NAME>/``. With ``viking-certs`` running on compute in
  ``TLS_MODE=manual``, that renewer restarts these containers (label ``viking.tls-reload``) within
  ``TLS_MANUAL_POLL_SECONDS`` of the new copy and the push leaves the restart to it; without it, the push
  runs ``certs reload`` there. See :doc:`tls`. For a certificate that lists its names
  (``letsencrypt``, ``acme-eab``), the model servers' names reach ``viking-certs`` through its
  ``names.d`` folder (above), so they are on the next request.
- **Your own files:** ``SEGMENTATION_CERT_DIR=<host folder>`` in the run env. Name the folder's two
  files ``fullchain.pem`` and ``privkey.pem``. Nothing restarts the servers when you renew: run
  ``stack.ps1 viking-segmentation restart``.

The certificate must cover every host name. A model's default name ``<prefix>.segmentation.<VIKING_DOMAIN>``
has two labels, so ``*.<VIKING_DOMAIN>`` does not cover it. Ask for **``*.segmentation.<VIKING_DOMAIN>``** as an
extra name on the certificate (with ``<VIKING_DOMAIN>`` and ``*.<VIKING_DOMAIN>``), then install the issued files
with ``stack.ps1 certs manual``, or set ``TLS_HOSTNAMES`` to the full list for ``acme-eab`` if the CA issues the
wildcard that way. A wildcard cannot be validated through the HTTP-01 webroot, so with ``letsencrypt`` mode the
only route is each name listed (``names.d`` does that); ``viking-certs`` leaves out a name that a wildcard in the
list already covers. ``model`` reports a name the certificate lacks (it needs ``openssl`` on the host); the server
just waits for valid files.

Demo pages
==========

The default model's HTTPS demo page (container 8443, host 40444) is off unless
``SEGMENTATION_DEMO_SITE=1`` and needs a ``SEGMENTATION_DEMO_TOKEN``; the host port is bound to loopback.
The model servers of ``models.json`` serve a plain-HTTP demo page on port 80 of the container; published
rows map it to host port ``port`` + 100, bound to loopback.

Own MAC address and IP
======================

The default server (``segmentation-server``) can run on its own MAC address and IP on the LAN instead of
the host's ports, for example to take its address from a DHCP reservation. It uses a Docker ``macvlan``
network through the overlay ``stacks/viking-segmentation/compose.macvlan.yaml`` in connectomes-deploy,
so the host runs that repo's ``stack.ps1``.

Requirements:

- A Linux host with a wired NIC on that LAN and Docker Engine 25 or newer. Docker Desktop cannot do this
  (its VM hides the container from the LAN), and Wi-Fi interfaces do not support macvlan.
- The switch port must accept a second MAC address (port security).
- A MAC address for the container and a DHCP reservation for it. Pick a locally administered MAC (first
  byte ``02``, but not ``02:42``, which Docker uses), e.g. on the host:
  ``printf 02; od -An -N5 -tx1 /dev/urandom | tr ' ' ':'``.

Then set, in ``Run/viking-segmentation/viking-segmentation.run.env`` (template block "Own MAC address
and IP"):

.. code-block:: none

   STACK_COMPOSE_OVERLAYS=stacks/viking-segmentation/compose.macvlan.yaml
   SEGMENTATION_LAN_PARENT=eno1
   SEGMENTATION_LAN_SUBNET=<subnet>/<prefix>
   SEGMENTATION_LAN_GATEWAY=<gateway>
   SEGMENTATION_LAN_MAC=02:5e:10:00:00:01
   SEGMENTATION_LAN_IP=<reserved address>

Docker gives the container that MAC and the reserved IP. For a VLAN, set
``SEGMENTATION_LAN_PARENT`` to the tagged sub-interface (``eno1.1811`` for VLAN 1811): Docker creates it, the
switch port must carry that VLAN tagged, and the subnet, gateway and reservation are the VLAN's; keep the plain NIC
when the port is an access port in that VLAN. A small ``segmentation-net`` container holds the network (``segmentation-server`` shares
it) and runs a DHCP client, so the DHCP server and any DHCP snooping on the switch see a real lease for
the MAC. Its log shows each lease; if DHCP offers a different address it logs an error and turns
unhealthy, and the container keeps the reserved IP. While no DHCP server answers, it keeps serving.
``SEGMENTATION_DHCP=0`` skips DHCP.

What differs from the default setup:

- The server listens on ``<IP>:443`` itself; nothing is published on the host, and the demo page stays
  on the container's loopback.
- macvlan traffic bypasses the host firewall (ufw and the ``DOCKER-USER`` chain); filter on the network.
- The host cannot reach the container's IP. Test from another machine, e.g.
  ``openssl s_client -connect <IP>:443 -servername segmentation.<domain>``.
- ``segmentation-server`` uses ``segmentation-net``'s network. If ``segmentation-net`` is restarted on its
  own, restart the server too; ``stack.ps1 viking-segmentation restart`` does both.

Model servers from ``models.json`` can have their own MAC and IP the same way: ``"network": "macvlan"``
with ``mac`` and ``ip`` in the row (the three ``SEGMENTATION_MACVLAN_*`` / ``SEGMENTATION_LAN_*`` network
settings above are shared). Each gets its own ``segmentation-net-<prefix>`` container and DHCP reservation.

To move ``segmentation.<domain>`` to this server, set ``VIKING_UPSTREAM_SEGMENTATION=<IP>:443`` in the web
host's ``viking-proxy`` run env and restart the proxy (or point DNS at the IP to bypass the proxy), then
stop the old host's default server.
