(read-viking-certs-renew-log)=

# Read viking-certs' renew log

Read what `viking-certs` printed at each check: whether the certificate was renewed, left alone or failed to renew,
and which services it restarted.

Every Viking client, Identity sign-in and segmentation request uses this one certificate. A renewal that fails
does nothing anyone notices until the certificate expires, and then nobody can connect. A renewal that
works restarts the TLS services, and the Identity restart signs everyone out. The log tells you which of these
happened and when.

## Where the log is

| What | Where | Times |
|---|---|---|
| The renewer's own lines, all starting `[viking-certs]`, and certbot's short report | The container's console: `stack.ps1 viking-certs logs` | None on the lines; add `--timestamps` to `docker logs` (UTC). |
| Certbot's full debug log, one file per certbot run | `<root>/Logs/viking-certs/letsencrypt.log` on the host (`STACK_LOGS_DIR`); the runs before it are `letsencrypt.log.1`, `.2`, ... | UTC, on every line. |
| The console log from before a `restart`, `rebuild` or `down` | `<root>/Logs/viking-certs/viking-certs-before-<action>-<time>.log` ([Stack commands](https://connectomes.pitt.edu/reference/stack-commands.html)) | As saved. |

On the web host `viking-certs` issues the certificate (`TLS_MODE=letsencrypt`, `acme-eab` or `dns-cloudflare`). On a
compute host it runs in `manual` mode and only watches the files `certs push` copies in.

## 1. Read the last few days

On the web host:

% check: skip runs on the web host
```bash
docker logs --timestamps --since 72h viking-certs-viking-certs-1 2>&1 |
  grep -E '\[viking-certs\]|certbot|Certificate|Renewing|Requesting|Domain:|Type:|Detail:|Error|error'
```

From the dev box:

```powershell
stack.ps1 viking-certs logs -Target web -Since 72h -Tail 100000
```

The renewer checks every 12 hours (`TLS_RENEW_INTERVAL_HOURS`), so 72 hours holds about six checks. Each check starts
with one line:

```text
[viking-certs] certbot certonly (letsencrypt) for identity.<domain>,segmentation.<domain>,... as lineage <domain>.
```

It names the mode and every name the certificate must cover, including the names from `names.d`. The line
`[viking-certs] mode=... cert=... names=... out=... staging=...` appears once, when the container starts.

## 2. Tell the outcome of each check

What follows the `certbot certonly` line says what the check did:

| Outcome | Lines after `certbot certonly` | Next check |
|---|---|---|
| Not due: nothing changed | `Certificate not yet due for renewal; no action taken.` then `[viking-certs] Certificate unchanged.` | 12 hours |
| Renewed | `Renewing an existing certificate for <first name> and <n> more domains`, `Successfully received certificate.`, `This certificate expires on <date>.`, then `[viking-certs] Published <lineage> to /certs/<lineage> (notAfter=<date> GMT).` and the restart lines (step 3) | 12 hours |
| Issued for the first time | `Account registered.`, `Requesting a certificate for ...`, then as Renewed | 12 hours |
| Failed | certbot's error (step 4), then `[viking-certs] certbot failed; details in /var/log/letsencrypt/letsencrypt.log (STACK_LOGS_DIR on the host).` and `[viking-certs] Cycle failed; retrying in 10 minutes.` | 10 minutes |

From the rehearsal, a check that renewed and one that was not due:

% check: skip lines from the renewer's log, not a command
```text
[viking-certs] certbot certonly (letsencrypt) for identity.example.org,segmentation.example.org as lineage example.org.
Saving debug log to /var/log/letsencrypt/letsencrypt.log
Renewing an existing certificate for identity.example.org and segmentation.example.org

Successfully received certificate.
Certificate is saved at: /etc/letsencrypt/live/example.org/fullchain.pem
Key is saved at:         /etc/letsencrypt/live/example.org/privkey.pem
This certificate expires on 2027-03-07.
...
[viking-certs] Published example.org to /certs/example.org (notAfter=Mar  7 14:39:30 2027 GMT).
[viking-certs] Restarting servers61-target to load the new certificate.

[viking-certs] certbot certonly (letsencrypt) for identity.example.org,segmentation.example.org as lineage example.org.
Saving debug log to /var/log/letsencrypt/letsencrypt.log
Certificate not yet due for renewal
...
Certificate not yet due for renewal; no action taken.
...
[viking-certs] Certificate unchanged.
```

- Certbot renews a Let's Encrypt certificate when it has under 30 days left, so most checks are "not due". The
  `notAfter` date on the last `Published` line is the expiry the hosts serve once they have the files.
- Adding a name renews at once, due or not: `Renewing an existing certificate for <first name> and <n>
  more domains` with the new count.
- A failed check prints no `Certificate unchanged.`, but the last good certificate stays published. Only a
  `Published` line changes the files.
- `NEXT STEPS: ... Certbot can automatically renew the certificate in the background ...` and the donation lines are
  certbot's standard text. The renewer is that background renewal; ignore them.
- In `manual` mode (compute host) an unchanged check prints nothing. New files print `[viking-certs] manual mode: new
  PEMs in /certs/<lineage> (notAfter=<date> GMT).` and the restart lines; the check runs every 300 seconds.

## 3. Read the restart lines

After every `Published` (or `manual mode: new PEMs`) line, the renewer restarts each running container on that host
labelled `viking.tls-reload=true`, one line each:

```text
[viking-certs] Restarting <container> to load the new certificate.
```

These are the TLS services that run on that host: the proxy, Identity, the gRPC annotation and section-correction
services, the documentation site and the segmentation servers. Most of them read the certificate only at start, so a
service with no restart line may still send the old certificate.

- **Identity's restart signs everyone out.** A sign-in failure reported within a minute or two of the `Restarting`
  line was the restart. Warn people before a renewal is due.
- `[viking-certs] No running container carries viking.tls-reload=true; nothing to restart.`: no TLS service was
  running when the files changed. They read the new files when they start.
- `[viking-certs] No Docker socket at /var/run/docker.sock; restart the TLS services yourself.`: the socket is not
  mounted. Restart each TLS stack (`stack.ps1 <stack> restart`).
- `[viking-certs] Could not restart <container>.`: that restart failed; read that container's log ([Read a
  container's logs and find why it restarted](https://github.com/jamesra/connectomes-deploy/blob/main/guides/how-to/read-a-containers-logs-and-find-why-it-restarted.md)).

A renewal on the web host reaches the compute and IIS hosts only through `certs push`: after a `Published` line,
check the certificate and push it.

## 4. Find why a check failed

The lines between `certbot certonly` and `certbot failed` give the cause. The full trace is in certbot's own log,
newest run first:

% check: skip runs on the web host
```bash
grep -n ':ERROR:' <root>/Logs/viking-certs/letsencrypt.log
```

Copy the error lines into a ticket, not the whole file: it also names the ACME account.

| Lines | Cause | Fix |
|---|---|---|
| `An unexpected error occurred:` `ValueError: Requesting <authority>/dir: Connection refused` | The renewer can't reach the certificate authority: an outbound firewall, DNS inside the container, or a wrong `TLS_ACME_SERVER`. In certbot's log: `Failed to establish a new connection: [Errno 111] Connection refused`. | From the web host, `curl -sI <authority directory URL>`; ask IT about outbound HTTPS. The renewer retries every 10 minutes by itself. |
| `[viking-certs] No certbot lineage at /etc/letsencrypt/live/<lineage>.` after `certbot failed` | The first issuance has never worked, so there is nothing to publish. | Fix the cause above; the next check issues. |
| `[viking-certs] acme-eab needs TLS_ACME_SERVER, TLS_EAB_KID and TLS_EAB_HMAC_KEY (or TLS_EAB_HMAC_KEY_FILE).` | `acme-eab` mode without its account. | The same page. |
| `[viking-certs] TLS_HOSTNAMES is empty and no VIKING_HOSTNAME_* is set; nothing to request.` | No names to put on the certificate. | Set `VIKING_DOMAIN` (or the names) in `host.env`, then `stack.ps1 viking-certs up`. |
| `[viking-certs] Unsupported TLS_MODE '<mode>'. Use letsencrypt, acme-eab, dns-cloudflare or manual.` | A typo in `TLS_MODE`. | Correct it in `host.env`. |
| `[viking-certs] manual mode: waiting for /certs/<lineage>/fullchain.pem and privkey.pem (stack.ps1 certs manual).` | Manual mode with no files yet (compute host before its first push). | `certs push` from the web host. |
| `[viking-certs] openssl could not write cert.pfx; publishing the PEM files without it.` (or `... (does privkey.pem match fullchain.pem?)` in manual mode) | The `.pfx` for IIS could not be made; in manual mode, usually a key and certificate from different runs. | Push both files from the same renewal again. Until then IIS can't import the new certificate. |
| `[viking-certs] Could not set /certs/<lineage>/privkey.pem to root:<gid> 640.` | The key's group could not be set. | Check `TLS_KEY_GID` in `host.env`. |

The container exits at start, and Docker restarts it again and again, after one of these:
`TLS_KEY_GID '<value>' must be a numeric group id.`, `TLS_CERT_NAME '<value>' must be a plain directory name
(letters, digits, . _ -).` or `Cross-certificate <path> is missing or has SHA-256 '<hash>', not the pinned <hash>.
Refusing to start.` The first two are typos in `host.env`; the last means a damaged image: rebuild it
(`stack.ps1 viking-certs rebuild`).

Lines that are not errors:

- `[viking-certs] TLS_EMAIL is empty; registering without an e-mail address (no expiry notices).`: the authority
  can't warn anyone before expiry. Set `TLS_EMAIL` in `host.env`.
- `[viking-certs] The current certificate is from a staging CA; forcing a production issuance.`: once, after
  `TLS_STAGING` went back to `0`.
- `[viking-certs] Chain ends at <issuer>; appended the cross-certificate <file> for clients without that root.`:
  normal for certificates issued through SSL.com (`acme-eab`); it lets the released Viking client trust the chain.

## Practise it

[Practise recovering from an expired certificate](practise-recovering-from-an-expired-certificate.md) runs the
renewer against a test authority. Its `renew` prints every outcome in step 2,
and `renew "$(ip practice-web)"` prints the refused-authority failure.

## Related

  log line.
