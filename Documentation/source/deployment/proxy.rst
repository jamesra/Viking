#####
Proxy
#####

``viking-proxy`` (``Servers/proxy/``) is nginx on the web host and owns host ports 80 and 443.

Port 443
   TLS passthrough for every name except Identity.
   The Identity name goes to a local listener (``templates/identity.conf.template``) that
   terminates TLS with ``/certs/<TLS_CERT_NAME>/`` and routes by path: ``/manage/`` to
   ``VIKING_UPSTREAM_IDENTITY_MANAGEMENT``, ``/webapi/`` to ``VIKING_UPSTREAM_IDENTITY_WEBAPI``,
   everything else to ``VIKING_UPSTREAM_IDENTITY`` (see :doc:`identity`). The proxy therefore mounts
   ``DOCKER_CERTS_DIR`` read-only. Its ``ssl_certificate`` is a variable path, which nginx reads at each
   handshake, so a renewed certificate is served at once with no restart (it carries no ``viking.tls-reload``).
   For the other names, ``ssl_preread`` reads the SNI name and the ``map`` in
   ``templates/stream.conf.template`` sends ``VIKING_HOSTNAME_<SERVICE>`` to
   ``VIKING_UPSTREAM_<SERVICE>`` (``host:port`` of the service's own TLS port). Unknown names go to
   ``VIKING_UPSTREAM_DEFAULT`` (the IIS host). Upstreams are resolved per connection, so a host that is
   down does not stop the proxy.
   The bare domain (``VIKING_HOSTNAME_LANDING``) goes to ``VIKING_UPSTREAM_LANDING``. Unset, that is
   ``127.0.0.1:8444``, a static landing page the proxy serves itself (``templates/landing.conf.template``,
   TLS-terminated with the shared certificate). Set it to a container's own TLS port, such as the docs
   site (``viking-docs:8450``), to pass the bare domain through like every other name.

Port 80
   ``/.well-known/acme-challenge/`` from the ``viking-certs`` webroot (HTTP-01), ``/healthz``, a
   ``robots.txt`` that blocks indexing on the gallery names, and a 301 to https for everything else.
   ``VIKING_HTTP_UPSTREAM_WEBSVC`` (``host:port``) instead proxies plain HTTP for the websvc name, for
   Viking clients that still use ``http://`` WCF or tile URLs (a redirect would turn their POSTs into GETs).

Configuration
=============

``nginx.conf`` includes ``conf.d/stream.conf`` inside ``stream {}`` and ``conf.d/http.conf``,
``conf.d/identity.conf`` and ``conf.d/landing.conf`` inside ``http {}``. The nginx image renders them from ``templates/*.template`` with envsubst at container
start (only ``VIKING_*``, ``PROXY_*`` and ``TLS_CERT_NAME``), so a change of hostname or upstream needs only
``stack.ps1 restart viking-proxy``.

Defaults (override any of them in ``Run/viking-proxy/viking-proxy.run.env``):

=====================  ==========================================  ===============================
Service                Upstream default                            Host
=====================  ==========================================  ===============================
IDENTITY               ``host.docker.internal:5001``               web (issuer, ``/``)
IDENTITY_MANAGEMENT    ``host.docker.internal:4001``               web (``/manage/``)
IDENTITY_WEBAPI        ``host.docker.internal:6001``               web (``/webapi/``)
ANNOTATION             ``host.docker.internal:5011``               web
CORRECTIONS            ``host.docker.internal:41443``              web
GALLERY, TEM, SEM      ``host.docker.internal:8442``               web (gallery-router)
SEGMENTATION           ``${VIKING_COMPUTE_HOST}:40443``            compute
SEGMENTATIONDEMO       ``${VIKING_COMPUTE_HOST}:40444``            compute
SEGMENTATION models    lines in ``models.d/segmentation.map``      compute (written by ``stack.ps1 viking-segmentation model``)
LANDING                ``127.0.0.1:8444``                          proxy (built-in landing page)
WEBSVC, DEFAULT        ``${VIKING_IIS_HOST}:443``                  iis
=====================  ==========================================  ===============================

``host.docker.internal`` is mapped to the host gateway, so it works on Linux as well as Docker Desktop.

Checks::

   curl http://127.0.0.1/healthz
   docker compose -p viking-proxy exec viking-proxy nginx -T | less
   openssl s_client -connect <host>:443 -servername annotation.<domain> </dev/null | openssl x509 -noout -subject

Documentation site (viking-docs)
================================

The ``viking-docs`` stack (``Servers/docs/``) serves the documentation site on the bare domain. Its nginx
terminates TLS on port 8450 with the shared certificate (``/certs/<TLS_CERT_NAME>/``) and is reached
only by the proxy, by name on the proxy's network; no host port is published. ``viking-docs-sync``
fetches ``DOCS_BRANCH`` of ``DOCS_REPO`` (a built site) every ``DOCS_INTERVAL`` seconds into
``Data/viking-docs/releases/<sha>`` and switches the ``current`` link to it, keeping the served release and the five newest others. A
failed fetch keeps the current site. With ``DOCS_REPO`` empty it serves only the placeholder, a copy of
the proxy's landing page (``Servers/docs/placeholder/``).

#. Start ``viking-proxy`` first (``viking-docs`` joins its network), then ``stack.ps1 up viking-docs``.
#. In ``Run/viking-proxy/viking-proxy.run.env`` set ``VIKING_UPSTREAM_LANDING=viking-docs:8450``, then
   ``stack.ps1 restart viking-proxy``. The Pitt load balancers pass TLS through (since 2026-12-04), but
   their health monitors connect without SNI, so they arrive with no name and take ``VIKING_UPSTREAM_DEFAULT``.
   Set it to ``viking-docs:8450`` as well, so those connections get the documentation site (the web
   host does this; a request without SNI answers 200 with the docs site).
#. Check: ``openssl s_client -connect <host>:443 -servername <domain> </dev/null`` shows the
   certificate, and ``curl -sI https://<domain>/`` returns 200.

To go back, unset the two proxy keys and restart the proxy. Without the ``viking-docs`` stack the proxy
is unchanged. The settings are in ``deploy/examples/example.viking-docs.run.env``.

The routing was ported from the Nginx Proxy Manager ``stream.conf`` and ``custom/http.conf`` of the
old single-host setup. Its ``rogue1`` route and the HTTP-terminated proxy hosts are not carried over.
