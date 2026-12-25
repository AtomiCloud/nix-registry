#!/usr/bin/env bash
# Is every output of every registry package in the public cache?
#
#   cache-audit.sh [--flake <ref>] [--system <system>] [--base <narinfo-base-url>] [--closure] [--quiet]
#
# Evaluates the flake's `packages.<system>`, takes every output's store path and asks the
# cache for its narinfo. Nothing is built or pushed. Evaluating another system's packages
# works only while none of them needs a build to evaluate (import-from-derivation); a few
# registry packages do, so CI audits each system on its own runner.
#
# Output: one STATUS<TAB>package<TAB>output<TAB>path line per output, sorted, then a count.
#   HIT       our cache has it
#   UPSTREAM  not in ours, but cache.nixos.org has it (a consumer gets it; nothing to push)
#   MISS      neither has it: a consumer builds it cold
#   UNKNOWN   the cache did not answer 200 or 404 (outage); the audit cannot say
#
# --closure: a HIT only counts when its whole runtime closure is confirmed too (closure_check: every
# reference served by the DIRECT endpoint with a valid, signed narinfo, or by cache.nixos.org). A HIT
# with an unconfirmed closure is reported as MISS (a dependency is absent) or UNKNOWN (could not
# tell); the culprits go to stderr. Use it with --base "$CACHE_DIRECT_URL": the Cloudflare edge can
# say 200 for a path the origin does not have.
#
# Exit: 0 nothing missing; 1 at least one MISS; 2 no MISS but some UNKNOWN.
set -euo pipefail

here="$(dirname "$0")"
# shellcheck disable=SC1091 # read at run time
source "$here/cache-lib.sh"

flake="."
system=""
base="$CACHE_PULL_URL"
quiet=0
closure=0
while [ $# -gt 0 ]; do
  case "$1" in
  --flake)
    flake="$2"
    shift 2
    ;;
  --system)
    system="$2"
    shift 2
    ;;
  --base)
    base="$2"
    shift 2
    ;;
  --quiet)
    quiet=1
    shift
    ;;
  --closure)
    closure=1
    shift
    ;;
  *)
    echo "Usage: $0 [--flake <ref>] [--system <system>] [--base <url>] [--closure] [--quiet]" >&2
    exit 64
    ;;
  esac
done
[ -n "$system" ] || system=$(current_system)

rows=$(cache_outputs "$flake" "$system")
if [ -z "$rows" ]; then
  ci_error "Nothing to audit" "${flake}#packages.${system} has no outputs"
  exit 1
fi
report=$(printf '%s\n' "$rows" | classify_rows "$base")
if [ "$closure" = 1 ]; then
  CLOSURE_MEMO=$(mktemp -d)
  export CLOSURE_MEMO
  # One walk over all hits together; only when that is not all green, one by one to name the culprits.
  hits=()
  while IFS=$'\t' read -r status _pkg _out path; do
    if [ "$status" = HIT ]; then hits+=("$path"); fi
  done <<<"$report"
  confirmed=0
  if [ "${#hits[@]}" -gt 0 ] && closure_check "${hits[@]}" >/dev/null; then confirmed=1; fi
  checked=""
  while IFS=$'\t' read -r status pkg out path; do
    if [ "$status" = HIT ] && [ "$confirmed" = 0 ]; then
      rc=0
      culprits=$(closure_check "$path") || rc=$?
      if [ "$rc" != 0 ]; then
        echo "closure of $pkg ($out) is not confirmed:" >&2
        printf '%s\n' "$culprits" | sed 's/^/  /' >&2
        if [ "$rc" = 1 ]; then status=MISS; else status=UNKNOWN; fi
      fi
    fi
    checked+=$(printf '%s\t%s\t%s\t%s' "$status" "$pkg" "$out" "$path")$'\n'
  done <<<"$report"
  rm -rf "$CLOSURE_MEMO"
  report=$(printf '%s' "$checked")
fi

count() { printf '%s\n' "$report" | awk -F'\t' -v s="$1" '$1 == s' | wc -l | tr -d ' '; }
hit=$(count HIT) up=$(count UPSTREAM) miss=$(count MISS) unk=$(count UNKNOWN)

if [ "$quiet" = 1 ]; then
  printf '%s\n' "$report" | awk -F'\t' '$1 == "MISS" || $1 == "UNKNOWN"'
else
  printf '%s\n' "$report"
fi
echo "# ${flake} ${system}: ${hit} in cache, ${up} upstream, ${miss} missing, ${unk} unknown"

if [ "$miss" -gt 0 ]; then exit 1; fi
if [ "$unk" -gt 0 ]; then exit 2; fi
