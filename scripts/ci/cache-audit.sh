#!/usr/bin/env bash
# Is every output of every registry package in the public cache?
#
#   cache-audit.sh [--flake <ref>] [--system <system>] [--base <narinfo-base-url>] [--quiet]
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
# Exit: 0 nothing missing; 1 at least one MISS; 2 no MISS but some UNKNOWN.
set -euo pipefail

here="$(dirname "$0")"
# shellcheck disable=SC1091 # read at run time
source "$here/cache-lib.sh"

flake="."
system=""
base="$CACHE_PULL_URL"
quiet=0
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
  *)
    echo "Usage: $0 [--flake <ref>] [--system <system>] [--base <url>] [--quiet]" >&2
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
