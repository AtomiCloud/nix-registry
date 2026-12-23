#!/usr/bin/env bash
# Build every registry package and push it to the public Attic cache, then prove it landed.
#
#   cache-build.sh <cache>        e.g. primordial:primordial (setup-nix's login alias:cache)
#
# Trust: this needs a push token. CI hands one to a job only on main (ci.yaml) or on a manual
# run of cache-backfill.yaml from main; a pull request never gets one. The script itself checks
# nothing about that: a caller with no login gets the loud "not logged in" error below.
#
# Every failure here is loud and non-zero. WHETHER a failure blocks anything is the caller's
# decision (ci.yaml lets it fail the run without holding a release back).
set -eou pipefail

cache="${1:-}"

if [ -z "$cache" ]; then
  echo "Usage: $0 <cache>"
  exit 1
fi

here="$(dirname "$0")"
# The list nix-build.sh builds and smoke-tests, plus the packages it only builds; see packages.sh.
# shellcheck disable=SC1091 # read at run time, not followed by the hook
source "$here/packages.sh"
# shellcheck disable=SC1091 # read at run time, not followed by the hook
source "$here/cache-lib.sh"

fail() {
  ci_error "Attic push failed" "$1"
  {
    echo "### ❌ Attic push failed"
    echo
    echo "$1"
    echo
    echo "Consumers of this build will build these packages from source until a later push succeeds."
  } | ci_summary
  exit 1
}

# 1. Are we logged in? setup-nix runs `attic login` only when it was given a token, so a missing
#    or empty ATTIC_TOKEN secret shows up here, as one clear line, rather than as a push error.
if ! command -v attic >/dev/null 2>&1; then
  fail "the attic client is not installed (setup-nix installs it only when it is given attic-token)."
fi
if ! attic cache info "$cache" >/dev/null 2>&1; then
  fail "not logged in to '$cache': the ATTIC_TOKEN secret is missing, empty or expired, or the push endpoint is down."
fi

# 2. Build. Every output a consumer realises, of every package: the same list nix-build.sh
#    builds, plus the six it does not smoke-test. Already built in the same job, so this
#    mostly resolves.
echo "🔨 Resolving ${#REGISTRY_CACHE_PACKAGES[@]} registry packages"
TO_PUSH=$(nix build --no-link --print-out-paths "${REGISTRY_CACHE_PACKAGES[@]/#/.#}")
echo "✅ Resolved all registry packages"

# 3. Push. `attic push` uploads each path's whole runtime closure, so what a package pulls in
#    from this registry (gardenio and mirrord under infrautils, say) is pushed with it; the
#    nixpkgs part of the closure is not (push_ours skips what cache.nixos.org already has). It skips
#    what the cache has, so a retry costs nothing and is safe.
echo "🫸 Pushing registry packages to Attic $cache"
pushed=0
for attempt in 1 2 3; do
  # shellcheck disable=SC2086 # one store path per word
  if push_ours "$cache" $TO_PUSH; then
    pushed=1
    break
  fi
  echo "⚠️ attic push attempt ${attempt} failed"
  [ "$attempt" -lt 3 ] && sleep $((attempt * ${CACHE_PUSH_BACKOFF:-10}))
done
[ "$pushed" = 1 ] || fail "attic push to '$cache' failed 3 times."

# 4. Prove it. A push that exits 0 has still been wrong before (a wrong cache name, a proxy that
#    swallowed the upload). Ask the DIRECT endpoint, not the edge-cached one, whether every path
#    we meant to publish is now served.
echo "🔎 Verifying the pushed paths are served"
rows=""
for p in $TO_PUSH; do
  rows+=$(printf '%s\t%s\t%s' "$(basename "$p" | cut -c33-)" "out" "$p")$'\n'
done
report=$(printf '%s' "$rows" | classify_rows "$CACHE_DIRECT_URL")
bad=$(printf '%s\n' "$report" | awk -F'\t' '$1 != "HIT" && $1 != "UPSTREAM"')
if [ -n "$bad" ]; then
  fail "pushed, but the cache does not serve these paths:"$'\n'"$(printf '%s\n' "$bad" | cut -f1,4)"
fi
echo "✅ Successfully pushed and verified $(printf '%s\n' "$report" | wc -l | tr -d ' ') registry outputs on Attic $cache"
