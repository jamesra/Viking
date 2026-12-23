# Practise recovering from an expired certificate in throwaway containers

Rehearse recovering one host from an expired certificate on a
machine with Docker, `openssl`, `python3` and a Viking checkout, not on a live host.

This builds the renewer, starts one Pebble test authority that issues 4-minute certificates, plays the web host and
the compute host with two nginx containers, lets the compute copy expire and recovers it. Everything is named
`practice-*`; each renewer restarts only the containers with its own `practice-*` label. Pebble accepts every name
without a challenge, so this practises the order, not your DNS or port 80.

1. Set up (replace `<Viking checkout>`):

   % check: skip needs Docker
   ```bash
   export MSYS_NO_PATHCONV=1
   R=$(mktemp -d); cd "$R" && mkdir -p web/certs web/webroot compute/certs/example.org
   git clone -q --depth 1 https://github.com/letsencrypt/pebble.git
   python3 - <<'EOF'
   import json
   c = json.load(open('pebble/test/config/pebble-config.json'))
   c['pebble']['profiles'] = {
       'default': {'description': '4 minutes', 'validityPeriod': 240}}
   json.dump(c, open('pebble.json', 'w'))
   EOF
   cat > site.conf <<'EOF'
   server {
     listen 443 ssl;
     ssl_certificate /c/fullchain.pem;
     ssl_certificate_key /c/privkey.pem;
     return 200;
   }
   EOF
   docker build -q -t practice-viking-certs <Viking checkout>/Servers/certbot
   # the subnet must be a /24 no other network uses (docker network inspect)
   docker network create --subnet 10.213.250.0/24 practice-net
   docker run -d --name practice-pebble --network practice-net -e PEBBLE_VA_ALWAYS_VALID=1 \
     -v "$PWD/pebble.json:/test/config/c.json:ro" \
     ghcr.io/letsencrypt/pebble:latest -config /test/config/c.json
   ```

2. Define the web host's renewer, the push and the outside check:

   % check: skip needs Docker
   ```bash
   ip() {
     docker inspect -f '{{(index .NetworkSettings.Networks "practice-net").IPAddress}}' "$1"
   }
   renew() {  # renew [address to use for the authority]
     docker run --rm --network practice-net --add-host "pebble:${1:-$(ip practice-pebble)}" \
       -e TLS_MODE=letsencrypt -e TLS_CERT_NAME=example.org \
       -e TLS_HOSTNAMES=identity.example.org,segmentation.example.org \
       -e TLS_ACME_SERVER=https://pebble:14000/dir -e TLS_EMAIL=ops@example.org \
       -e REQUESTS_CA_BUNDLE=/pebble/test/certs/pebble.minica.pem \
       -e TLS_RELOAD_LABEL=practice-web \
       -v "$PWD/pebble:/pebble:ro" -v "$PWD/web/certs:/certs" \
       -v "$PWD/web/webroot:/var/www/certbot" \
       -v practice-le:/etc/letsencrypt -v /var/run/docker.sock:/var/run/docker.sock \
       practice-viking-certs --once
   }
   push() {
     cp -p --remove-destination web/certs/example.org/* web/certs/example.org/.renewed-at \
       compute/certs/example.org/
   }
   served() {
     for h in web compute; do
       printf '%-8s ' $h
       docker run --rm --network practice-net --entrypoint sh alpine/openssl -c \
         "openssl s_client -connect practice-$h:443 </dev/null 2>/dev/null \
          | openssl x509 -noout -enddate -fingerprint -sha256" | tr '\n' ' '
       echo
     done
   }
   ```

   `push` copies the files as `certs push` does, but deletes each old file first: the compute host's renewer
   rewrites `cert.pfx` as root, and a plain copy can't overwrite it.

3. Issue, push and start both hosts. The compute host's renewer runs in manual mode, as on a real compute host:

   % check: skip needs Docker
   ```bash
   renew; push
   for h in web compute; do
     docker run -d --name practice-$h --network practice-net --label practice-$h=true \
       -v "$PWD/$h/certs/example.org:/c:ro" \
       -v "$PWD/site.conf:/etc/nginx/conf.d/default.conf:ro" nginx:stable-alpine
   done
   docker run -d --name practice-compute-certs -e TLS_MODE=manual -e TLS_CERT_NAME=example.org \
     -e TLS_MANUAL_POLL_SECONDS=20 -e TLS_RELOAD_LABEL=practice-compute \
     -v "$PWD/compute/certs:/certs" -v /var/run/docker.sock:/var/run/docker.sock \
     practice-viking-certs
   served
   ```

   Both lines show the same fingerprint.

4. Renew on the web host without pushing, then wait 4 minutes:

   % check: skip needs Docker
   ```bash
   renew; served
   ```

   The web line has a new fingerprint and `practice-web` was restarted; the compute line keeps the old one. Run
   `served` again after its date has passed: nothing warns you, the compute host simply sends an expired
   certificate.

5. Recover (steps 2 and 4 of the recovery page). The web certificate may have expired as well by now, so renew first:

   % check: skip needs Docker
   ```bash
   renew; push; served
   ```

   The compute line still shows the old certificate: the files are new, but nginx hasn't restarted. Within 20 seconds
   `docker logs practice-compute-certs` prints `manual mode: new PEMs in /certs/example.org` and
   `Restarting practice-compute to load the new certificate.`; then `served` shows one fingerprint again.

6. To see a failed renewal (step 3 of the recovery page), point the authority's name somewhere else:
   `renew "$(ip practice-web)"` ends in `certbot failed; details in ...` and leaves the published certificate as it
   was. `renew` alone then issues again.

7. Clean up (only what this made; the renewers wrote some files as root, so a throwaway container deletes those):

   % check: skip needs Docker
   ```bash
   docker container rm -f practice-compute-certs practice-compute practice-web practice-pebble
   docker volume rm practice-le; docker network rm practice-net
   docker run --rm -v "$PWD:/w" alpine:3.20 rm -rf /w/web /w/compute
   docker image rm practice-viking-certs
   cd ~ && rm -r -- "${R:?}"
   ```
