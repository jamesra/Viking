#!/bin/sh
# Run by the nginx image's /docker-entrypoint.sh (as root) before nginx starts.
# viking-certs publishes privkey.pem as root:<TLS_KEY_GID> mode 640 when TLS_KEY_GID is set. The proxy's
# ssl_certificate_key is a variable path, so the worker processes (user nginx) read the key at each handshake.
# Workers take their groups from /etc/group (initgroups), so docker's group_add does not reach them: add the nginx
# user to the key's group here instead. Without TLS_KEY_GID this does nothing.
set -eu

gid="${TLS_KEY_GID:-}"
[ -n "${gid}" ] || exit 0

name="$(awk -F: -v g="${gid}" '$3 == g { print $1; exit }' /etc/group)"
if [ -z "${name}" ]; then
  name=tlskey
  if command -v groupadd >/dev/null 2>&1; then groupadd -g "${gid}" "${name}"; else addgroup -g "${gid}" "${name}"; fi
fi
if command -v usermod >/dev/null 2>&1; then usermod -aG "${name}" nginx; else addgroup nginx "${name}"; fi
echo "$0: user nginx joined group ${name} (${gid}) to read the TLS key"
