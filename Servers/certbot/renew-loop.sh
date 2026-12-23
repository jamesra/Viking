#!/usr/bin/env bash
# viking-certs: the one certificate renewer for every Viking TLS service on this host.
#
# It keeps one certificate lineage (TLS_CERT_NAME) covering TLS_HOSTNAMES and publishes it to
#   /certs/${TLS_CERT_NAME}/{fullchain.pem,privkey.pem,cert.pem,chain.pem,cert.pfx,.renewed-at}
# (/certs is the host's DOCKER_CERTS_DIR). When the published files change it restarts every
# container labelled viking.tls-reload=true through the Docker API (DOCKER_HOST), because most services read
# their PEM files only at start (viking-proxy reads them per handshake and carries no label).
#
# TLS_MODE
#   letsencrypt  HTTP-01 through the webroot /var/www/certbot, which viking-proxy serves on port 80.
#   acme-eab     Any ACME CA with External Account Binding (InCommon/Sectigo): TLS_ACME_SERVER,
#                TLS_EAB_KID, TLS_EAB_HMAC_KEY (or TLS_EAB_HMAC_KEY_FILE). Same webroot authenticator.
#   manual       No ACME. Someone else (stack.ps1 certs manual, or a copy from another host) writes
#                fullchain.pem and privkey.pem into /certs/${TLS_CERT_NAME}/. This loop then only
#                derives cert.pem/chain.pem/cert.pfx and restarts labelled containers when they change.
#   dns-cloudflare  DNS-01 through Cloudflare, for hosts where something else owns ports 80/443 (the
#                workstation's legacy proxy): API token in CF_DNS_API_CREDENTIALS_FILE.
#
# Usage
#   renew-loop.sh                  loop forever (the container's default)
#   renew-loop.sh --once           issue/renew once, publish, exit nonzero on failure (stack.ps1 certs ...)
#   renew-loop.sh --publish-only   publish the current lineage (or re-derive manual files) and exit
#
# TLS_REISSUE=1 with --once (stack.ps1 certs reissue) issues a new certificate with a new private key now, due or
# not, in any ACME mode. The published files are first copied to /certs/<name>/previous-<UTC stamp>/ (the same
# backup folder `stack.ps1 certs manual` makes); the new files are published and the labelled containers restarted
# as usual, then the old certificate is revoked (reason superseded). A revocation the CA refuses is logged and the
# run still succeeds. TLS_REISSUE is ignored outside --once and refused in manual mode.
#
set -uo pipefail

RUN_MODE="loop"
case "${1:-}" in
  --once) RUN_MODE="once" ;;
  --publish-only) RUN_MODE="publish" ;;
  "") ;;
  *) echo "[viking-certs] Unknown argument: $1 (expected --once or --publish-only)"; exit 2 ;;
esac

log() { echo "[viking-certs] $*"; }

# Default TLS_HOSTNAMES: every non-empty VIKING_HOSTNAME_* in the environment (compose passes them all).
if [ -z "${TLS_HOSTNAMES:-}" ]; then
  TLS_HOSTNAMES="$(for v in $(compgen -v VIKING_HOSTNAME_ | sort); do [ -n "${!v}" ] && echo "${!v}"; done | awk '!seen[$0]++' | paste -sd, -)"
fi

# Names other stacks ask for (the segmentation model servers), one per line in *.names files. Read on every
# cycle, so a new model's name is on the next certificate request without restarting this container.
TLS_HOSTNAMES_BASE="${TLS_HOSTNAMES:-}"
TLS_NAMES_DIR="${TLS_NAMES_DIR:-/etc/viking-certs/names.d}"
refresh_hostnames() {
  local extra=""
  if compgen -G "${TLS_NAMES_DIR}/*.names" >/dev/null; then
    extra="$(cat "${TLS_NAMES_DIR}"/*.names | tr -d '\r' | sed 's/#.*//' | tr -s ' \t\n' '\n' | awk 'NF && !seen[$0]++' | paste -sd, -)"
  fi
  # A name under a wildcard in the list (*.segmentation.<domain> covers v3.segmentation.<domain>) is left out.
  TLS_HOSTNAMES="$(printf '%s,%s' "${TLS_HOSTNAMES_BASE}" "${extra}" | tr ',' '\n' | awk '
    NF && !seen[$0]++ { names[++n] = $0 }
    END {
      for (i = 1; i <= n; i++) {
        covered = 0
        if (names[i] !~ /^\*\./) {
          parent = names[i]; sub(/^[^.]*/, "", parent)
          for (j = 1; j <= n; j++) if (names[j] == "*" parent) covered = 1
        }
        if (!covered) print names[i]
      }
    }' | paste -sd, -)"
}
refresh_hostnames

TLS_MODE="${TLS_MODE:-manual}"
TLS_CERT_NAME="${TLS_CERT_NAME:-viking}"
# Twice a day: Let's Encrypt's recommended renewal check frequency.
TLS_RENEW_INTERVAL_HOURS="${TLS_RENEW_INTERVAL_HOURS:-12}"
# James's decision, 2026-12-22 (q002315): no standard sets a retry interval.
TLS_RETRY_MINUTES="${TLS_RETRY_MINUTES:-10}"
TLS_MANUAL_POLL_SECONDS="${TLS_MANUAL_POLL_SECONDS:-300}"
TLS_KEY_TYPE="${TLS_KEY_TYPE:-rsa}"
TLS_PFX_PASSWORD="${TLS_PFX_PASSWORD:-}"
TLS_KEY_GID="${TLS_KEY_GID:-}"
TLS_RELOAD_LABEL="${TLS_RELOAD_LABEL:-viking.tls-reload}"
TLS_WEBROOT="${TLS_WEBROOT:-/var/www/certbot}"
CF_DNS_API_CREDENTIALS_FILE="${CF_DNS_API_CREDENTIALS_FILE:-/run/secrets/viking-certs/cloudflare.ini}"
CF_DNS_PROPAGATION_SECONDS="${CF_DNS_PROPAGATION_SECONDS:-60}"
case "${TLS_STAGING:-0}" in 1|true|TRUE|True|yes) TLS_STAGING=1 ;; *) TLS_STAGING=0 ;; esac
case "${TLS_REISSUE:-0}" in 1|true|TRUE|True|yes) TLS_REISSUE=1 ;; *) TLS_REISSUE=0 ;; esac
if [ "${TLS_REISSUE}" = "1" ]; then
  if [ "${RUN_MODE}" != "once" ]; then
    # The loop would otherwise reissue (and revoke) on every cycle.
    log "TLS_REISSUE=1 is only honoured with --once (stack.ps1 certs reissue); ignoring it."
    TLS_REISSUE=0
  elif [ "${TLS_MODE}" = "manual" ]; then
    log "TLS_REISSUE=1 needs an ACME mode (letsencrypt, acme-eab, dns-cloudflare); in manual mode install the new certificate with stack.ps1 certs manual."
    exit 2
  fi
fi

CERTS_ROOT="/certs"
OUT_DIR="${CERTS_ROOT}/${TLS_CERT_NAME}"
LIVE_DIR="/etc/letsencrypt/live/${TLS_CERT_NAME}"

if [ -n "${TLS_KEY_GID}" ] && [[ ! "${TLS_KEY_GID}" =~ ^[0-9]+$ ]]; then
  log "TLS_KEY_GID '${TLS_KEY_GID}' must be a numeric group id."
  exit 2
fi

if [[ ! "${TLS_CERT_NAME}" =~ ^[A-Za-z0-9._-]+$ ]]; then
  log "TLS_CERT_NAME '${TLS_CERT_NAME}' must be a plain directory name (letters, digits, . _ -)."
  exit 2
fi

# Cross-certificates for roots that old clients lack. Grpc.Core (the C-core gRPC in the released WCF Viking client)
# trusts only its bundled roots.pem, which predates some CA roots: a chain that ends at such a root fails there
# (UNAVAILABLE) though browsers accept it. When the last certificate of a published chain was issued by the
# subject of a cross-certificate below, that cross-certificate is appended to fullchain.pem and chain.pem, so the
# client can build the path to an older root it has. Chains to other roots (Let's Encrypt) are left as they are.
# Each file ships in this image and is pinned by the SHA-256 fingerprint of its DER; a mismatch stops the renewer.
#   SSLcom-TLS-Root-2022-RSA_cross.pem: "SSL.com TLS RSA Root CA 2022" signed by "SSL.com EV Root Certification
#     Authority RSA R2" (in Grpc.Core 2.38 roots.pem); valid to 2038-11-03. Source:
#     https://repo-certs.ssl.com/repo/certs/SSLcom-TLS-Root-2022-RSA_cross.pem (SSL.com repository). The
#     InCommon/CertiNext certificates issued through SSL.com (segmentation.connectomes.pitt.edu) chain to that root.
# TLS_CROSS_CERTS=off turns this off (default on).
CROSS_CERT_DIR="${CROSS_CERT_DIR:-/opt/identity-certbot/cross-certs}"
CROSS_CERTS=(
  "SSLcom-TLS-Root-2022-RSA_cross.pem 6BCB147D41E9B577F40002A5C4BA08846737805AAFE8554DD0E72204F6007BA7"
)
case "${TLS_CROSS_CERTS:-on}" in off|0|false|FALSE|no) CROSS_CERTS=() ;; esac

# Prints the uppercase hex SHA-256 fingerprint (no colons) of the PEM certificate on stdin.
cert_sha256() {
  openssl x509 -noout -fingerprint -sha256 2>/dev/null | sed 's/^.*=//; s/://g' | tr 'a-f' 'A-F'
}

for entry in "${CROSS_CERTS[@]}"; do
  read -r cross_file cross_pin <<< "${entry}"
  cross_fp="$(cert_sha256 < "${CROSS_CERT_DIR}/${cross_file}" 2>/dev/null)"
  if [ "${cross_fp}" != "${cross_pin}" ] || [ "$(grep -c 'BEGIN CERTIFICATE' "${CROSS_CERT_DIR}/${cross_file}")" != "1" ]; then
    log "Cross-certificate ${CROSS_CERT_DIR}/${cross_file} is missing or has SHA-256 '${cross_fp}', not the pinned ${cross_pin}. Refusing to start."
    exit 2
  fi
done

# ---------------------------------------------------------------------------------------------------
# Publishing
# ---------------------------------------------------------------------------------------------------

# Sets the modes of the published files in $1. The certificates are public (644). privkey.pem and cert.pfx
# (no password unless TLS_PFX_PASSWORD) both hold the private key: with TLS_KEY_GID they are root:<gid> 640,
# so only root and that group read them. Every non-root reader must be in the group: viking-identity (uid 1654)
# and viking-segmentation (uid/gid 1001) add it with group_add, and a deploy user that fetches the files over
# scp (connectomes-deploy `certs push -From`) needs it too. Without TLS_KEY_GID they stay 644 as before, because
# those readers are not root.
set_cert_modes() {
  local dir="$1" f
  chmod 644 "${dir}/fullchain.pem" "${dir}/cert.pem" "${dir}/chain.pem" 2>/dev/null || true
  for f in privkey.pem cert.pfx; do
    [ -f "${dir}/${f}" ] || continue
    if [ -z "${TLS_KEY_GID}" ]; then
      chmod 644 "${dir}/${f}" 2>/dev/null || true
    elif ! { chown "0:${TLS_KEY_GID}" "${dir}/${f}" && chmod 640 "${dir}/${f}"; }; then
      log "Could not set ${dir}/${f} to root:${TLS_KEY_GID} 640."
    fi
  done
}

# Writes cert.pfx from the PEMs in $1 (IIS imports it). 3DES/SHA1 PBE keeps it importable on older
# Windows Server builds, which cannot read OpenSSL 3's default AES PKCS#12.
write_pfx() {
  local dir="$1" out="$2"
  local chain_args=()
  # A self-signed or single-certificate fullchain has an empty chain.pem; -certfile rejects that.
  if grep -q "BEGIN CERTIFICATE" "${dir}/chain.pem" 2>/dev/null; then
    chain_args=(-certfile "${dir}/chain.pem")
  fi
  openssl pkcs12 -export -out "${out}" -name "${TLS_CERT_NAME}" \
    -inkey "${dir}/privkey.pem" -in "${dir}/cert.pem" "${chain_args[@]}" \
    -certpbe PBE-SHA1-3DES -keypbe PBE-SHA1-3DES -macalg sha1 \
    -passout "pass:${TLS_PFX_PASSWORD}"
}

# Splits a fullchain into its first certificate (cert.pem) and the rest (chain.pem).
split_fullchain() {
  local fullchain="$1" dir="$2"
  awk -v cert="${dir}/cert.pem" -v chain="${dir}/chain.pem" '
    BEGIN { printf "" > chain }
    /-----BEGIN CERTIFICATE-----/ { n++ }
    { if (n <= 1) print > cert; else print > chain }
  ' "${fullchain}"
}

# Prints the last certificate of the PEM bundle on stdin.
last_cert() {
  awk '/-----BEGIN CERTIFICATE-----/ { block = "" } { sub(/\r$/, ""); block = block $0 "\n" }
       /-----END CERTIFICATE-----/ { last = block } END { printf "%s", last }'
}

# Appends the matching cross-certificate (CROSS_CERTS) to $1/fullchain.pem and $1/chain.pem when the chain's
# last certificate was issued by the cross-certificate's subject. A chain already ending in the cross-certificate
# is issued by a root the clients have, so this does nothing on files it has run on before.
append_cross_certs() {
  local dir="$1" entry file pin issuer subject f
  [ ${#CROSS_CERTS[@]} -gt 0 ] && [ -f "${dir}/fullchain.pem" ] || return 0
  issuer="$(last_cert < "${dir}/fullchain.pem" | openssl x509 -noout -issuer -nameopt RFC2253 2>/dev/null | sed 's/^issuer=//')"
  [ -n "${issuer}" ] || return 0
  for entry in "${CROSS_CERTS[@]}"; do
    read -r file pin <<< "${entry}"
    subject="$(openssl x509 -in "${CROSS_CERT_DIR}/${file}" -noout -subject -nameopt RFC2253 2>/dev/null | sed 's/^subject=//')"
    [ "${issuer}" = "${subject}" ] || continue
    for f in fullchain.pem chain.pem; do
      [ -f "${dir}/${f}" ] || continue
      # A file that does not end in a newline would glue the two PEM blocks together.
      if [ -s "${dir}/${f}" ] && [ -n "$(tail -c 1 "${dir}/${f}")" ]; then echo >> "${dir}/${f}"; fi
      tr -d '\r' < "${CROSS_CERT_DIR}/${file}" >> "${dir}/${f}"
    done
    log "Chain ends at ${issuer}; appended the cross-certificate ${file} for clients without that root."
    return 0
  done
}

content_hash() {
  cat "$1/fullchain.pem" "$1/privkey.pem" 2>/dev/null | sha256sum | awk '{print $1}'
}

# Restarts every running container labelled ${TLS_RELOAD_LABEL}=true, through DOCKER_HOST (the compose file points
# it at docker-api-proxy, which allows only list, inspect and restart) or /var/run/docker.sock. Without either it
# only logs.
restart_labelled() {
  local sock="${DOCKER_HOST:-unix:///var/run/docker.sock}"
  if [[ "${sock}" == unix://* ]] && [ ! -S "${sock#unix://}" ]; then
    log "No Docker API socket at ${sock#unix://}; restart the TLS services yourself."
    return 0
  fi
  local self ids id name
  self="$(hostname)"
  if ! ids="$(docker ps -q --filter "label=${TLS_RELOAD_LABEL}=true" 2>&1)"; then
    log "Could not list containers through ${sock} (${ids}); restart the TLS services yourself."
    return 0
  fi
  ids="$(echo "${ids}" | tr ' ' '\n' | awk 'NF && !seen[$0]++')"
  if [ -z "${ids}" ]; then
    log "No running container carries ${TLS_RELOAD_LABEL}=true; nothing to restart."
    return 0
  fi
  for id in ${ids}; do
    case "${id}" in "${self}"*) continue ;; esac
    name="$(docker inspect -f '{{.Name}}' "${id}" 2>/dev/null | sed 's#^/##')"
    log "Restarting ${name:-${id}} to load the new certificate."
    docker restart "${id}" >/dev/null 2>&1 || log "Could not restart ${name:-${id}}."
  done
}

# Prints a certificate file's notBefore as a sortable ISO 8601 string (empty when unreadable).
cert_issued_at() {
  openssl x509 -in "$1" -noout -startdate -dateopt iso_8601 2>/dev/null | cut -d= -f2
}

# Copies the certbot lineage into /certs/<name>/. Returns 0 when files changed, 2 when unchanged
# (or when the published certificate was issued after the lineage's: one installed by hand or pushed
# after a failed renewal is kept), 1 when there is no lineage. With $1 = reissue the lineage replaces the
# published certificate whatever their issue times: it was just issued on request, and a published one that looks
# newer (installed by hand within the CA's notBefore backdating, or a skewed clock) is the one being replaced.
publish_lineage() {
  local force="${1:-}"
  if [ ! -f "${LIVE_DIR}/fullchain.pem" ] || [ ! -f "${LIVE_DIR}/privkey.pem" ]; then
    log "No certbot lineage at ${LIVE_DIR}."
    return 1
  fi
  mkdir -p "${OUT_DIR}"
  local lineage_issued published_issued
  lineage_issued="$(cert_issued_at "${LIVE_DIR}/cert.pem")"
  published_issued="$(cert_issued_at "${OUT_DIR}/fullchain.pem")"
  if [ -n "${published_issued}" ] && [[ "${lineage_issued}" < "${published_issued}" ]]; then
    if [ "${force}" = "reissue" ]; then
      log "Reissue: replacing the published certificate (issued ${published_issued}) though the new one's notBefore is ${lineage_issued}."
    else
      log "Keeping the published certificate (issued ${published_issued}); the lineage's is older (${lineage_issued})."
      return 2
    fi
  fi
  local new_hash old_hash tmp f
  # The files are staged first, so the hash covers what is published, TLS_CHAIN_APPEND included.
  tmp="$(mktemp -d "${CERTS_ROOT}/.${TLS_CERT_NAME}.tmp.XXXXXX")" || return 1
  for f in fullchain.pem privkey.pem cert.pem chain.pem; do
    cp -L "${LIVE_DIR}/${f}" "${tmp}/${f}" || { rm -rf "${tmp}"; return 1; }
  done
  append_cross_certs "${tmp}"
  new_hash="$(content_hash "${tmp}")"
  old_hash="$(cat "${OUT_DIR}/.published-sha256" 2>/dev/null || true)"
  if [ "${new_hash}" = "${old_hash}" ] && [ -f "${OUT_DIR}/cert.pfx" ] && [ "$(content_hash "${OUT_DIR}")" = "${new_hash}" ]; then
    rm -rf "${tmp}"
    set_cert_modes "${OUT_DIR}"
    return 2
  fi
  if ! write_pfx "${tmp}" "${tmp}/cert.pfx"; then
    log "openssl could not write cert.pfx; publishing the PEM files without it."
    rm -f "${tmp}/cert.pfx"
  fi
  set_cert_modes "${tmp}"
  for f in fullchain.pem privkey.pem cert.pem chain.pem cert.pfx; do
    if [ -f "${tmp}/${f}" ]; then mv -f "${tmp}/${f}" "${OUT_DIR}/${f}"; fi
  done
  rm -rf "${tmp}"
  echo "${new_hash}" > "${OUT_DIR}/.published-sha256"
  date -u +%Y-%m-%dT%H:%M:%SZ > "${OUT_DIR}/.renewed-at"
  chmod 755 "${CERTS_ROOT}" "${OUT_DIR}" 2>/dev/null || true
  chmod 644 "${OUT_DIR}/.published-sha256" "${OUT_DIR}/.renewed-at" 2>/dev/null || true
  log "Published ${TLS_CERT_NAME} to ${OUT_DIR} ($(openssl x509 -in "${OUT_DIR}/fullchain.pem" -noout -enddate 2>/dev/null))."
  return 0
}

# manual mode: derive cert.pem/chain.pem/cert.pfx from what was dropped into /certs/<name>/.
# Returns 0 when the PEMs changed since the last run, 2 when unchanged, 1 when they are missing.
publish_manual() {
  mkdir -p "${OUT_DIR}"
  if [ ! -f "${OUT_DIR}/fullchain.pem" ] || [ ! -f "${OUT_DIR}/privkey.pem" ]; then
    log "manual mode: waiting for ${OUT_DIR}/fullchain.pem and privkey.pem (stack.ps1 certs manual)."
    return 1
  fi
  local new_hash old_hash
  append_cross_certs "${OUT_DIR}"
  new_hash="$(content_hash "${OUT_DIR}")"
  old_hash="$(cat "${OUT_DIR}/.published-sha256" 2>/dev/null || true)"
  if [ "${new_hash}" = "${old_hash}" ] && [ -f "${OUT_DIR}/cert.pfx" ]; then
    set_cert_modes "${OUT_DIR}"
    return 2
  fi
  split_fullchain "${OUT_DIR}/fullchain.pem" "${OUT_DIR}"
  if write_pfx "${OUT_DIR}" "${OUT_DIR}/cert.pfx.tmp"; then
    mv -f "${OUT_DIR}/cert.pfx.tmp" "${OUT_DIR}/cert.pfx"
  else
    rm -f "${OUT_DIR}/cert.pfx.tmp"
    log "openssl could not write cert.pfx (does privkey.pem match fullchain.pem?)."
  fi
  set_cert_modes "${OUT_DIR}"
  chmod 755 "${CERTS_ROOT}" "${OUT_DIR}" 2>/dev/null || true
  echo "${new_hash}" > "${OUT_DIR}/.published-sha256"
  date -u +%Y-%m-%dT%H:%M:%SZ > "${OUT_DIR}/.renewed-at"
  log "manual mode: new PEMs in ${OUT_DIR} ($(openssl x509 -in "${OUT_DIR}/fullchain.pem" -noout -enddate 2>/dev/null))."
  return 0
}

# ---------------------------------------------------------------------------------------------------
# ACME
# ---------------------------------------------------------------------------------------------------

AUTH_ARGS=()
COMMON_ARGS=()
SERVER_ARGS=()   # the CA arguments alone (--server or --staging), for certbot revoke
build_acme_args() {
  local hmac="" name
  SERVER_ARGS=()
  refresh_hostnames
  if [ -z "${TLS_HOSTNAMES}" ]; then
    log "TLS_HOSTNAMES is empty and no VIKING_HOSTNAME_* is set; nothing to request."
    return 1
  fi
  COMMON_ARGS=(--non-interactive --agree-tos --key-type "${TLS_KEY_TYPE}" --cert-name "${TLS_CERT_NAME}"
               --keep-until-expiring --expand)
  if [ -n "${TLS_EMAIL:-}" ]; then
    COMMON_ARGS+=(--email "${TLS_EMAIL}")
  else
    log "TLS_EMAIL is empty; registering without an e-mail address (no expiry notices)."
    COMMON_ARGS+=(--register-unsafely-without-email)
  fi
  IFS=',' read -ra NAMES <<< "${TLS_HOSTNAMES}"
  for name in "${NAMES[@]}"; do
    name="$(echo "${name}" | xargs)"
    if [ -n "${name}" ]; then COMMON_ARGS+=(-d "${name}"); fi
  done

  case "${TLS_MODE}" in
    letsencrypt)
      mkdir -p "${TLS_WEBROOT}"
      AUTH_ARGS=(--webroot --webroot-path "${TLS_WEBROOT}")
      if [ -n "${TLS_ACME_SERVER:-}" ]; then
        # Said out loud: a TLS_ACME_SERVER left over from acme-eab would otherwise renew from that CA silently.
        log "letsencrypt mode, but TLS_ACME_SERVER is set: using ${TLS_ACME_SERVER}, not Let's Encrypt."
        SERVER_ARGS=(--server "${TLS_ACME_SERVER}")
      elif [ "${TLS_STAGING}" = "1" ]; then
        SERVER_ARGS=(--staging)
        COMMON_ARGS+=(--break-my-certs)
      fi
      COMMON_ARGS+=("${SERVER_ARGS[@]}")
      ;;
    acme-eab)
      # Same default as docker-compose.yml, so a bare docker run finds the key file too.
      TLS_EAB_HMAC_KEY_FILE="${TLS_EAB_HMAC_KEY_FILE:-/run/secrets/viking-certs/eab_hmac_key}"
      if [ -z "${TLS_EAB_HMAC_KEY:-}" ] && [ -n "${TLS_EAB_HMAC_KEY_FILE:-}" ] && [ -f "${TLS_EAB_HMAC_KEY_FILE}" ]; then
        hmac="$(tr -d '\r\n' < "${TLS_EAB_HMAC_KEY_FILE}")"
      else
        hmac="${TLS_EAB_HMAC_KEY:-}"
      fi
      if [ -z "${TLS_ACME_SERVER:-}" ] || [ -z "${TLS_EAB_KID:-}" ] || [ -z "${hmac}" ]; then
        log "acme-eab needs TLS_ACME_SERVER, TLS_EAB_KID and TLS_EAB_HMAC_KEY (or TLS_EAB_HMAC_KEY_FILE)."
        return 1
      fi
      mkdir -p "${TLS_WEBROOT}"
      AUTH_ARGS=(--webroot --webroot-path "${TLS_WEBROOT}")
      SERVER_ARGS=(--server "${TLS_ACME_SERVER}")
      COMMON_ARGS+=("${SERVER_ARGS[@]}" --eab-kid "${TLS_EAB_KID}" --eab-hmac-key "${hmac}")
      ;;
    dns-cloudflare)
      if [ ! -f "${CF_DNS_API_CREDENTIALS_FILE}" ]; then
        log "Cloudflare credentials file not found at ${CF_DNS_API_CREDENTIALS_FILE}."
        return 1
      fi
      cp "${CF_DNS_API_CREDENTIALS_FILE}" /tmp/cloudflare.ini && chmod 600 /tmp/cloudflare.ini
      AUTH_ARGS=(--dns-cloudflare --dns-cloudflare-credentials /tmp/cloudflare.ini
                 --dns-cloudflare-propagation-seconds "${CF_DNS_PROPAGATION_SECONDS}")
      if [ "${TLS_STAGING}" = "1" ]; then SERVER_ARGS=(--staging); COMMON_ARGS+=(--staging --break-my-certs); fi
      ;;
    *)
      log "Unsupported TLS_MODE '${TLS_MODE}'. Use letsencrypt, acme-eab, dns-cloudflare or manual."
      return 1
      ;;
  esac

  # A staging certificate is not near expiry, so --keep-until-expiring would keep it after
  # TLS_STAGING goes back to 0. Force one real issuance in that case.
  if [ "${TLS_STAGING}" = "0" ] && [ -f "${LIVE_DIR}/cert.pem" ] \
     && openssl x509 -in "${LIVE_DIR}/cert.pem" -noout -issuer 2>/dev/null | grep -qiE 'staging|fake'; then
    log "The current certificate is from a staging CA; forcing a production issuance."
    COMMON_ARGS+=(--force-renewal)
  fi
  if [ "${TLS_REISSUE}" = "1" ]; then
    COMMON_ARGS+=(--force-renewal --new-key)
  fi
  return 0
}

# One ACME cycle: certonly (issues, renews when due, or changes the name list), then publish.
acme_cycle() {
  local rc
  build_acme_args || return 1
  log "certbot certonly (${TLS_MODE}) for ${TLS_HOSTNAMES} as lineage ${TLS_CERT_NAME}."
  if ! certbot certonly "${AUTH_ARGS[@]}" "${COMMON_ARGS[@]}"; then
    log "certbot failed; details in /var/log/letsencrypt/letsencrypt.log (STACK_LOGS_DIR on the host)."
    # Still publish an existing lineage so an empty /certs gets the last good certificate; publish_lineage
    # keeps a newer certificate already in /certs (installed by hand or pushed).
    publish_lineage
    rc=$?
    if [ ${rc} -eq 0 ]; then restart_labelled; fi
    return 1
  fi
  publish_lineage
  rc=$?
  case ${rc} in
    0) restart_labelled ;;
    2) log "Certificate unchanged." ;;
    *) return 1 ;;
  esac
  return 0
}

# TLS_REISSUE=1 (--once only): back up the published files, issue with a new key now, publish, restart the
# labelled containers, then revoke the old certificate. Nothing is revoked unless the new one was published.
reissue_cycle() {
  local stamp bak src f old_fp new_fp old_key new_key rc n=0
  build_acme_args || return 1
  stamp="$(date -u +%Y%m%d-%H%M%S)"
  bak="${OUT_DIR}/previous-${stamp}"
  while [ -e "${bak}" ]; do n=$((n + 1)); bak="${OUT_DIR}/previous-${stamp}-${n}"; done
  # The certificate being replaced: the published one, or the lineage's when nothing is published yet.
  if [ -f "${OUT_DIR}/fullchain.pem" ] && [ -f "${OUT_DIR}/privkey.pem" ]; then
    src="${OUT_DIR}"
  elif [ -f "${LIVE_DIR}/fullchain.pem" ] && [ -f "${LIVE_DIR}/privkey.pem" ]; then
    src="${LIVE_DIR}"
  else
    src=""
  fi
  if [ -n "${src}" ]; then
    # Same layout as stack.ps1 certs manual: the old files, modes kept, in <name>/previous-<stamp>/.
    mkdir -p "${bak}" || { log "Could not create ${bak}; not reissuing."; return 1; }
    for f in cert.pem chain.pem cert.pfx .renewed-at privkey.pem fullchain.pem; do
      if [ -f "${src}/${f}" ]; then cp -pL "${src}/${f}" "${bak}/${f}" || { log "Could not back up ${src}/${f}; not reissuing."; rm -rf -- "${bak:?}"; return 1; }; fi
    done
    [ -f "${bak}/cert.pem" ] || split_fullchain "${bak}/fullchain.pem" "${bak}"
    set_cert_modes "${bak}"
    chmod 755 "${bak}" 2>/dev/null || true
    old_fp="$(cert_sha256 < "${bak}/cert.pem")"
    old_key="$(openssl pkey -in "${bak}/privkey.pem" -pubout 2>/dev/null | sha256sum | awk '{print $1}')"
    log "Reissue: saved the current files (${src}) to ${bak}."
  else
    log "Reissue: no published certificate or lineage yet; issuing the first one (nothing to revoke)."
  fi

  log "certbot certonly (${TLS_MODE}, reissue with a new key) for ${TLS_HOSTNAMES} as lineage ${TLS_CERT_NAME}."
  if ! certbot certonly "${AUTH_ARGS[@]}" "${COMMON_ARGS[@]}"; then
    log "certbot failed; details in /var/log/letsencrypt/letsencrypt.log (STACK_LOGS_DIR on the host). The published certificate is unchanged and nothing was revoked."
    [ -n "${src}" ] && rm -rf -- "${bak:?}"
    return 1
  fi
  new_fp="$(cert_sha256 < "${LIVE_DIR}/cert.pem")"
  if [ -n "${src}" ] && [ "${new_fp}" = "${old_fp}" ]; then
    log "certbot succeeded but the lineage still holds the old certificate (${old_fp}); not publishing or revoking."
    rm -rf -- "${bak:?}"
    return 1
  fi
  new_key="$(openssl pkey -in "${LIVE_DIR}/privkey.pem" -pubout 2>/dev/null | sha256sum | awk '{print $1}')"
  if [ -n "${src}" ] && [ "${new_key}" = "${old_key}" ]; then
    log "WARNING: the new certificate reuses the old private key (is reuse_key set in renewal/${TLS_CERT_NAME}.conf?)."
  fi
  publish_lineage reissue
  rc=$?
  if [ ${rc} -ne 0 ]; then
    log "Reissue: publishing the new certificate failed (rc ${rc}); the old one was not revoked. Old files: ${bak}."
    return 1
  fi
  restart_labelled
  [ -n "${src}" ] || return 0
  revoke_old "${bak}" "${old_fp}"
  return 0
}

# Revokes the certificate in $1/cert.pem (reason superseded), first as the ACME account, then signed with the
# certificate's own key (works for a certificate another account or host issued). A refusal is logged only: the
# new certificate is already in place.
revoke_old() {
  local dir="$1" fp="$2" args
  args=(--non-interactive --no-delete-after-revoke --reason superseded "${SERVER_ARGS[@]}" --cert-path "${dir}/cert.pem")
  if [ "$(openssl x509 -in "${dir}/cert.pem" -noout -checkend 0 >/dev/null 2>&1; echo $?)" != "0" ]; then
    log "Reissue: the old certificate (${fp}) has expired; not revoking it."
    return 0
  fi
  log "Reissue: revoking the old certificate (${fp})."
  if certbot revoke "${args[@]}"; then
    log "Reissue: old certificate revoked."
    return 0
  fi
  if certbot revoke "${args[@]}" --key-path "${dir}/privkey.pem"; then
    log "Reissue: old certificate revoked (signed with its own key)."
    return 0
  fi
  log "WARNING: the CA did not revoke the old certificate (${fp}); the new one is published. Revoke it at the CA by hand if it must not stay valid. Old files: ${dir}."
  return 0
}

manual_cycle() {
  local rc
  publish_manual
  rc=$?
  case ${rc} in
    0) restart_labelled; return 0 ;;
    2) return 0 ;;
    *) return 1 ;;
  esac
}

cycle() {
  if [ "${TLS_MODE}" = "manual" ]; then manual_cycle
  elif [ "${TLS_REISSUE}" = "1" ]; then reissue_cycle
  else acme_cycle; fi
}

log "mode=${TLS_MODE} cert=${TLS_CERT_NAME} names=${TLS_HOSTNAMES:-<none>} out=${OUT_DIR} staging=${TLS_STAGING} reissue=${TLS_REISSUE}"

case "${RUN_MODE}" in
  once)
    cycle
    exit $?
    ;;
  publish)
    if [ "${TLS_MODE}" = "manual" ]; then manual_cycle; exit $?; fi
    publish_lineage
    rc=$?
    if [ ${rc} -eq 0 ]; then restart_labelled; fi
    if [ ${rc} -eq 2 ]; then rc=0; fi
    exit ${rc}
    ;;
esac

while true; do
  if cycle; then
    if [ "${TLS_MODE}" = "manual" ]; then
      sleep "${TLS_MANUAL_POLL_SECONDS}"
    else
      sleep $((TLS_RENEW_INTERVAL_HOURS * 3600))
    fi
  else
    log "Cycle failed; retrying in ${TLS_RETRY_MINUTES} minutes."
    sleep $((TLS_RETRY_MINUTES * 60))
  fi
done
