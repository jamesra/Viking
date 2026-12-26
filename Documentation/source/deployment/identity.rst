########
Identity
########

``viking-identity`` runs ``Servers/IdentityServer/docker-compose-all.yml``: one container with the
Duende IdentityServer issuer (5001), the permissions WebApi (6001) and the management site (4001)
under supervisor. Publicly all three share ``https://<identity host>/`` on 443 through
``viking-proxy`` (see `Public URLs`_), plus a one-shot ``identity-init`` that creates the state folders and hands them to
the app user (uid 1654).

Files
=====

========================================================  ======================================================
Path                                                      Content
========================================================  ======================================================
``Run/viking-identity/viking-identity.run.env``           SQL, client secrets, ports (``example.viking-identity.run.env``).
                                                          Also the container environment.
``Run/_host/secrets/secrets.env``                         ``VIKING_<CLIENT>_CLIENT_SECRET`` of the clients other
                                                          stacks use; the consumer reads the same name. Empty =
                                                          client not served; generate one with
                                                          ``stack.ps1 secrets new viking-identity <KEY>``.
``Run/viking-identity/secrets/secrets.json``              SMTP (``Email`` section; ``example.secrets.json``). Loaded
                                                          last by the management site, so it overrides everything.
``Run/viking-identity/secrets/Duende_License.key``        Duende license.
``Data/viking-identity/DataProtectionKeys``               ASP.NET data-protection key ring. Back it up; losing it
                                                          signs everyone out.
``Logs/viking-identity/identity-*``                       Per-process logs.
``Certs/<TLS_CERT_NAME>/``                                Shared certificate (``SSL__CertificatePath``,
                                                          ``SSL__KeyPath``).
========================================================  ======================================================

Public URLs
===========

Everything is served on port 443 at one origin. ``viking-proxy`` terminates TLS for the identity
name (``templates/identity.conf.template``) and routes by path:

.. list-table::
   :header-rows: 1

   * - Public URL
     - App (container port)
     - Path base
   * - ``https://<identity host>/`` (``/connect``, ``/.well-known``, ``/Account/Logout``, ...)
     - IdentityServerStandalone, the issuer (5001)
     - none
   * - ``https://<identity host>/manage/``
     - management site (4001)
     - ``/manage``
   * - ``https://<identity host>/webapi/``
     - permissions WebApi (6001)
     - ``/webapi``

One origin keeps the shared login cookie working: the management site issues it and the issuer must
see it. The management site and WebApi strip their prefix with ``UsePathBase``
(``IDENTITY_MANAGEMENT_PATH_BASE`` / ``IDENTITY_WEBAPI_PATH_BASE``), and still answer on their own
ports without it.

The compose file sets the public URLs, overriding the appsettings files,
from ``VIKING_HOSTNAME_IDENTITY``: the issuer (``IssuerUri``) and the JWT/introspection
authorities become ``https://<identity host>/``, ``ManagementPublicUrl`` ``…/manage/`` (so the login
page is ``…/manage/Account/Login``) and ``WebApiOptions__BaseUrl`` ``…/webapi/``. To go back to
direct-port URLs set ``VIKING_IDENTITY_URL``, ``VIKING_IDENTITY_API_URL`` and
``IDENTITY_MANAGEMENT_PUBLIC_URL`` and set both path bases empty.

Consumers that need the new URLs:

* ``viking-annotation``, ``viking-corrections``, ``viking-segmentation``: nothing to set. Their issuer
  and WebApi URLs default to the host-wide ``VIKING_IDENTITY_URL`` (``https://<identity host>/``) and
  ``VIKING_IDENTITY_API_URL`` (``.../webapi/``), which derive from ``VIKING_HOSTNAME_IDENTITY``. Set
  those in ``host.env`` to change every service at once, or in one stack's run env for that stack only.
  There are no per-service names for them.
* SAM2 gallery: OIDC authority ``https://<identity host>/``; its callback URIs are
  ``VikingIdentityServerOptions__GalleryTemRedirectUris__0`` / ``…Sem…`` in the identity run env.
* Review site (review-kit): OIDC authority ``https://<identity host>/``. Three clients, each served
  only when its secret (host ``secrets.env``) is set:

  * ``review-kit``, browser login: authorization code with PKCE, client secret
    ``VIKING_REVIEW_CLIENT_SECRET``, scopes ``openid profile roles Viking.Annotation``. With the same
    secret the site gets its own token (client credentials, scope ``review.scope``) for the WebApi's
    ``GET /api/review-scope?sub=<subject id>``, which answers
    ``{"site_wide": bool, "volumes": [names]}``: the volumes that person is a Domain Expert for. No
    other client can call it. The browser login's callback has no default and the
    client is not served until it is set:
    ``VikingIdentityServerOptions__ReviewKitRedirectUris__0=https://<review host>/auth/callback``
    and ``VikingIdentityServerOptions__ReviewKitPostLogoutRedirectUris__0=https://<review host>/``.
  * ``review-kit-agent-workstation`` / ``review-kit-agent-build2``, agents: client credentials only,
    secrets ``VIKING_REVIEW_AGENT_WORKSTATION_CLIENT_SECRET`` / ``VIKING_REVIEW_AGENT_BUILD2_CLIENT_SECRET``, scope
    ``review.api`` only. Their access tokens are JWTs with audience ``review-kit-api`` (the
    ApiResource carrying ``review.api``); validate them against the issuer's signing keys.
  * ``pyre-review``, Pyre's review site agent: the same as the agents above, with the secret in
    ``VikingIdentityServerOptions__PyreReviewClientSecret``.

  None of them may mint desktop launch codes.
* VikingXML ``IdentityApi`` / ``Authentication``: ``https://<identity host>/``. Viking desktop clients
  derive the WebApi as ``/webapi/`` on the same host when the issuer is on port 443
  (``Viking.Common.IdentityEndpoints``); **clients built before this change** look for ``:6001``
  instead and must be updated.
* The sbfsem-tools bounce URL is now ``https://<identity host>/manage/SbfsemOpen/Redirect``.

Moving an existing instance
===========================

#. Copy the old ``Servers/IdentityServer/DataProtectionKeys/*.xml`` (or the old host's folder) into
   ``Data/viking-identity/DataProtectionKeys`` before the first start. Started with the wrong key ring,
   Identity can read none of the stored signing keys; it then deletes nothing and logs an error. If the
   old key ring really is lost, delete the keys by hand (``DELETE FROM Keys`` in the persisted-grant
   database) and restart; everyone must sign in again.
#. Copy the old instance's environment values into the run env, and its ``secrets.json``.
#. Clients registered with redirect URIs on the old hostname need their URIs updated in the management site.

Changes from the old layout
===========================

* No ``identity-certbot-renewer`` and no ``identity-letsencrypt`` volume: the shared ``viking-certs``
  renewer restarts this container (label ``viking.tls-reload``).
* The ACME HTTP-01 webroot mount (``/app/identity-server/wwwroot/.well-known/acme-challenge``) and
  the ``Acme:ChallengePath`` setting it never matched are removed; the proxy answers HTTP-01.
* The ``.env.All`` files are no longer mounted as ``/app/.env``; the run env reaches every process
  through ``env_file``.
* The tracked private keys in ``Servers/IdentityServer/certs`` and the ``./certs:/seed-certs`` mount
  are gone, as are ``scripts/acquire-certificate.sh``, ``scripts/start-services.sh`` (the image
  builds its own), ``setup-secrets.ps1`` and ``setup-ssl.ps1``.
* The remote-debug port 4024 is published on loopback unless ``REMOTE_DEBUG_HOST_BIND`` says otherwise.

Checks::

   curl -s https://identity.<domain>/.well-known/openid-configuration | head
   docker compose -p viking-identity logs -f identity-all-services
