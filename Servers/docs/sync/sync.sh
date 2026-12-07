#!/bin/sh
# viking-docs-sync: publishes a built documentation site into /data (STACK_DATA_DIR) for viking-docs.
#
#   /data/current               symlink -> releases/<sha> or releases/placeholder (what nginx serves)
#   /data/releases/<sha>/       one checked-out commit of DOCS_BRANCH; KEEP (6) are kept: the served one
#                               and the five newest others, for a rollback
#   /data/releases/placeholder/ seeded from /placeholder on first start (the proxy's old landing page)
#   /data/repo.git              bare clone used for fetching
#
# Environment (from viking-docs.run.env): DOCS_REPO (empty = only the placeholder), DOCS_BRANCH (site),
# DOCS_INTERVAL (300 s), VIKING_HOSTNAME_LANDING (placeholder heading). A failed fetch or checkout keeps
# serving what current points at.

D=/data
KEEP=6

log() { echo "$(date -u +%FT%TZ) $*"; }

# A setup step that failed (e.g. Permission denied on /data): say which, and exit; the container restarts and retries.
fail() { log "FAILED: $*"; exit 1; }

# Seed the placeholder once, so a fresh host serves the landing page before any site is published.
seed_placeholder() {
  [ -d "$D/releases/placeholder" ] && return 0
  tmp="$D/releases/.placeholder.tmp"
  rm -rf "$tmp"; mkdir -p "$tmp" || fail "mkdir $tmp"
  sed "s/\${VIKING_HOSTNAME_LANDING}/${VIKING_HOSTNAME_LANDING}/g" /placeholder/index.html.template > "$tmp/index.html" \
    || fail "writing $tmp/index.html"
  cp /placeholder/robots.txt "$tmp/robots.txt" || fail "copying robots.txt"
  mv "$tmp" "$D/releases/placeholder" || fail "mv $tmp $D/releases/placeholder"
  log "seeded releases/placeholder"
}

# Keep KEEP releases besides the placeholder: the one current points at, and the newest KEEP-1 others.
prune_releases() {
  cur=$(basename "$(readlink "$D/current")")
  ls -1dt "$D"/releases/*/ 2>/dev/null \
    | grep -v -e '/placeholder/$' -e "/$cur/\$" \
    | tail -n +"$KEEP" \
    | while read -r old; do rm -rf "$old"; done
}

mkdir -p "$D/releases" || fail "mkdir $D/releases"
seed_placeholder
[ -L "$D/current" ] || { ln -sfn releases/placeholder "$D/current" || fail "ln $D/current"; log "current -> releases/placeholder"; }

while :; do
  DOCS_BRANCH=${DOCS_BRANCH:-site}
  if [ -n "$DOCS_REPO" ]; then
    [ -d "$D/repo.git" ] || git init -q --bare "$D/repo.git"
    if git --git-dir="$D/repo.git" fetch -q --depth 1 "$DOCS_REPO" "+refs/heads/$DOCS_BRANCH:refs/remotes/origin/site"; then
      sha=$(git --git-dir="$D/repo.git" rev-parse refs/remotes/origin/site)
      cur=$(basename "$(readlink "$D/current")")
      if [ "$sha" != "$cur" ]; then
        tmp="$D/releases/.$sha.tmp"
        rm -rf "$tmp"; mkdir -p "$tmp"
        if git --git-dir="$D/repo.git" --work-tree="$tmp" checkout -q -f "$sha" -- . ; then
          rm -rf "$D/releases/$sha"
          if mv "$tmp" "$D/releases/$sha" && ln -sfn "releases/$sha" "$D/current"; then
            log "published $sha from $DOCS_REPO $DOCS_BRANCH"
            prune_releases
          else
            log "installing $sha failed; current is $(readlink "$D/current")"; rm -rf "$tmp"
          fi
        else
          log "checkout of $sha failed; still serving $cur"; rm -rf "$tmp"
        fi
      fi
    else
      log "fetch of $DOCS_REPO $DOCS_BRANCH failed; still serving $(readlink "$D/current")"
    fi
  fi
  sleep "${DOCS_INTERVAL:-300}"
done
