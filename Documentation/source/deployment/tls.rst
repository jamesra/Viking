###
TLS
###

One certificate serves every Viking service. The ``viking-certs`` stack
(``Servers/certbot/docker-compose.yml``, script ``Servers/certbot/renew-loop.sh``) keeps one
certificate lineage named ``TLS_CERT_NAME`` and publishes it to the host's ``DOCKER_CERTS_DIR``::

   <root>/Certs/<TLS_CERT_NAME>/fullchain.pem   leaf + intermediates (what services load)
                                privkey.pem
                                cert.pem         leaf only
                                chain.pem        intermediates only
                                cert.pfx         for IIS (empty password unless TLS_PFX_PASSWORD)
                                .renewed-at      UTC time of the last change

Every TLS service mounts ``${DOCKER_CERTS_DIR}:/certs:ro`` and reads
``/certs/${TLS_CERT_NAME}/fullchain.pem`` and ``privkey.pem`` at start. Services that must restart
after a renewal carry the label ``viking.tls-reload: "true"``; the renewer restarts every running
container with that label whenever the published files change.

The renewer has no Docker socket of its own. The stack's ``docker-api-proxy`` (wollomatic/socket-proxy
1.14.0, no network, read-only, no capabilities) holds the host socket and offers the renewer a filtered
one in a shared volume (``DOCKER_HOST=unix:///run/docker-api/docker.sock``). It passes only
``GET /v1.NN/containers/json``, ``GET /v1.NN/containers/<id>/json``, ``POST /v1.NN/containers/<id>/restart``
and ``/_ping`` (API-version negotiation); everything else gets 403 (405 for methods it never allows).
``DOCKER_SOCKET_PATH`` now sets the socket the proxy opens.

``privkey.pem`` and ``cert.pfx`` both hold the private key. With ``TLS_KEY_GID`` (a numeric group id in
``host.env``) the renewer publishes them as ``root:<gid>`` mode 640 on every cycle; the other files stay
644. Every non-root reader must then be in that group: ``viking-identity`` (uid 1654) and
``viking-segmentation`` (uid/gid 1001) join it through ``group_add``, the annotation and correction
services and the renewer run as root, the proxy adds its ``nginx`` user to the group at start
(``Servers/proxy/entrypoint.d/15-tls-key-group.sh``: its workers read the key at each handshake, and
``group_add`` does not reach them), and a deploy user that copies the key off
the host over scp (connectomes-deploy ``certs push -From``) needs the group itself. Without
``TLS_KEY_GID`` both files stay 644, as before.

The proxy terminates TLS only for the Identity name (``templates/identity.conf.template``) and for its
built-in landing page (``templates/landing.conf.template``), so it mounts ``DOCKER_CERTS_DIR``. It needs no
``viking.tls-reload``: its ``ssl_certificate`` is a variable path that nginx reads at each handshake, so a
renewal is served at once and no restart cuts the other names. Every other name is SNI passthrough: the
service's own certificate is used.

Cross-certificates for old gRPC clients
=======================================

The released WCF Viking client calls segmentation and annotation servers through Grpc.Core, which trusts only
its own bundled ``roots.pem`` (Grpc.Core 2.38), not the Windows store. Some CA roots are newer than that
file: InCommon/CertiNext certificates issued through SSL.com chain to "SSL.com TLS RSA Root CA 2022", which it
lacks, so Viking showed ``segmentation.connectomes.pitt.edu`` as offline although browsers accepted it.

When the last certificate of a chain was issued by such a root, the renewer appends SSL.com's
cross-certificate for it (the same root, signed by "SSL.com EV Root Certification Authority RSA R2", which
``roots.pem`` has) to ``fullchain.pem`` and ``chain.pem`` on every issue, renewal and manual publish. The
cross-certificates ship in the image (``Servers/certbot/cross-certs/``) and are pinned by SHA-256 in
``renew-loop.sh`` (``CROSS_CERTS``); a file that does not match its pin stops the renewer. Let's Encrypt
chains and any other chain are left as they are. ``TLS_CROSS_CERTS=off`` in ``host.env`` turns it off.
To add a root, put its cross-certificate in ``cross-certs/`` and its fingerprint in ``CROSS_CERTS``.

A certificate served from anywhere other than ``/certs`` (written by this renewer) does not get the
cross-certificate and needs it added where it is served.

The Kestrel servers (Identity, the gRPC annotation and section-correction services) send ``fullchain.pem``
as written, through the one loader they share (``Servers/Shared/KestrelTlsCertificate.cs``). Left to itself,
.NET rebuilds the chain against the container's trusted roots and drops the root it ends at; the aspnet
image trusts "SSL.com TLS RSA Root CA 2022", so the cross-certificate was dropped and Identity on HypV1 sent
only leaf and R1 (2026-12-04).

Modes
=====

``TLS_MODE`` in ``<root>/Run/_host/host.env`` (the other certificate settings live there too, because
``stack.ps1 certs`` reads them; a value in ``viking-certs.run.env`` still wins):

``letsencrypt``
   Let's Encrypt with HTTP-01. certbot writes challenge files to the webroot
   ``<root>/Data/viking-certs/webroot``; ``viking-proxy`` serves it on port 80 for every hostname.
   Needs ``TLS_EMAIL``, DNS for every name pointing at the web host, and port 80 open.
   ``TLS_STAGING=1`` uses the staging CA (untrusted, no rate limits) while testing.

``acme-eab``
   Any ACME CA that needs External Account Binding, such as InCommon/Sectigo through Pitt IT.
   Set ``TLS_ACME_SERVER``, ``TLS_EAB_KID`` and ``TLS_EAB_HMAC_KEY`` (or put the key in
   ``Run/viking-certs/secrets/eab_hmac_key``); see ``deploy/examples/example.tls-eab.env``. The same
   webroot answers any HTTP-01 challenge the CA still asks for.

``manual``
   No ACME. ``stack.ps1 certs manual`` (or a copy from another host) writes ``fullchain.pem`` and
   ``privkey.pem`` into ``<root>/Certs/<TLS_CERT_NAME>/``. The renewer checks every
   ``TLS_MANUAL_POLL_SECONDS`` (300), derives ``cert.pem``/``chain.pem``/``cert.pfx``, writes
   ``.renewed-at`` and restarts the labelled containers when the files change. This is the mode for
   the compute host, which receives the web host's certificate.

``dns-cloudflare``
   Let's Encrypt with DNS-01 through Cloudflare, for a host where something else owns ports 80 and
   443 (the workstation, whose legacy proxy does) or for names that don't point at this host. Put a
   Cloudflare API token with DNS edit rights in ``Run/viking-certs/secrets/cloudflare.ini``
   (``dns_cloudflare_api_token = ...``; the container reads ``CF_DNS_API_CREDENTIALS_FILE``, default
   ``/run/secrets/viking-certs/cloudflare.ini``). ``CF_DNS_PROPAGATION_SECONDS`` (60) is the wait before
   Let's Encrypt checks the record. ``TLS_EMAIL`` and ``TLS_STAGING`` work as for ``letsencrypt``.

Names on the certificate: ``TLS_HOSTNAMES`` (comma list), or every ``VIKING_HOSTNAME_*`` when empty.
With HTTP-01 each name must resolve to the web host, or the whole order fails; trim the list until
DNS exists for every name. Every standard ``VIKING_HOSTNAME_*`` has a default, so retiring a service does not
drop its name from the certificate: write out ``TLS_HOSTNAMES`` without it before deleting its DNS record, or the
next HTTP-01 renewal fails for every name.

Commands
========

``stack.ps1 up viking-certs``
   Starts the loop: renewal check every ``TLS_RENEW_INTERVAL_HOURS`` (12), retry after 10 minutes on
   failure.

``stack.ps1 certs letsencrypt`` / ``stack.ps1 certs acme-eab``
   One issuance or renewal (``renew-loop.sh --once``); exits nonzero on failure.

``stack.ps1 certs reissue``
   A new certificate with a new private key now, due or not (``--once`` with ``TLS_REISSUE=1``), in any
   ACME mode; refused in ``manual`` mode. The published files are first copied to
   ``Certs/<name>/previous-<UTC stamp>/``; the new ones are published and the TLS services restarted as on
   a renewal; then the old certificate is revoked (reason superseded). If the authority refuses the
   revocation the run still succeeds and logs a warning: revoke it at the authority by hand. Use it after
   a key may have leaked. ``TLS_REISSUE`` is ignored by the loop.

By hand::

   docker compose -p viking-certs ... run --rm viking-certs --once
   docker compose -p viking-certs logs -f viking-certs
   openssl x509 -in <root>/Certs/<name>/fullchain.pem -noout -subject -ext subjectAltName -enddate

Switching modes
===============

#. Change ``TLS_MODE`` (and the mode's keys) in ``host.env``.
#. ``stack.ps1 certs <mode>``, or ``stack.ps1 restart viking-certs``. Either runs one renewal check
   (``--once``): it registers the account at the new authority at once, so a wrong EAB key fails
   here, but it reissues only when the certificate is due ("Certificate not yet due for renewal").
   Until then the existing certificate stays in use.
#. The lineage keeps its name, so services need no change. Going from staging to production is
   detected (issuer contains "staging") and forces one real issuance.
#. Going back to ``letsencrypt``, unset ``TLS_ACME_SERVER``: when it is set, letsencrypt mode renews
   from that authority instead of Let's Encrypt (the renewer logs a line saying so).

Moving to ``manual`` keeps the files already in ``Certs/``; the renewer only watches them from then on.

Renewal
=======

certbot renews when fewer than 30 days remain; ``--keep-until-expiring`` makes every check
otherwise a no-op. Adding a name to ``TLS_HOSTNAMES`` (or a new ``VIKING_HOSTNAME_*``) reissues the
certificate at the next check. After a change:

* web host: the renewer restarts identity, annotation and corrections itself;
* compute host: copy ``Certs/<name>/`` across; the manual-mode renewer restarts segmentation;
* IIS host: copy ``cert.pfx`` and run ``deploy/Install-IisCertificate.ps1`` (next section).

PFX for IIS
===========

``cert.pfx`` uses 3DES/SHA1 PKCS#12 so older Windows Server builds can import it. On the IIS host::

   .\deploy\Install-IisCertificate.ps1 -PfxPath C:\certs\viking\cert.pfx -HostHeader websvc.connectomes.pitt.edu

It imports into ``LocalMachine\My``, points the https binding for that host name (or the catch-all
``*:443:`` binding; ``-CreateBinding`` adds an SNI binding) at the new certificate and prints its
serial number. The WCF AnnotationService ``web.config`` names its service certificate by serial
number (``serviceCertificate findValue``); update it when that service uses the certificate.
``deploy/Deploy-VikingIis.ps1 -Action Certificate`` does the same from the viking-iis run env.

Deprecated settings
===================

The stacks no longer have the old per-service renewers (``identity-certbot-renewer``, ``segmentation-certbot-renewer``,
``section-correction-certbot-renewer``, ``annotation-gallery-certbot-renewer``) or their ``*-letsencrypt`` volumes.
The workstation's legacy ``D:\Docker\Builds`` deploys still run all four, with Cloudflare credentials from
``D:\Docker\Builds\cloudflare.ini``, until those services move to ``stack.ps1``. The stacks also dropped the old
variable names (``LETSENCRYPT_*``, ``CERTBOT_*``, ``ACME_*``, ``SSL_CERT_PATH``/``SSL_KEY_PATH``): set the
``TLS_*`` names, and label each TLS service ``viking.tls-reload`` instead of naming it.

This page replaces ``Documentation/IdentityServer-cert-renewal.md``.
