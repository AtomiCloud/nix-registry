#!/usr/bin/env bash
# Publish the rows of a roots file to the public Attic cache, then PROVE they are served.
#
#   cache-push.sh <cache> <roots.tsv>      e.g. primordial:primordial out/roots.tsv
#
# roots.tsv comes from cache-build.sh or cache-heal.sh: label<TAB>package<TAB>output<TAB>path.
# This is the only script that sees the push token (ATTIC_TOKEN, from the environment of ONE
# workflow step). It logs in, pushes, verifies, and removes the login again, even on failure.
# The workflow also removes it in an always() step.
#
# Green means: for EVERY row, the output and its whole runtime closure are confirmed at the DIRECT
# endpoint (valid narinfo signed by our key) or on cache.nixos.org. Anything unclear is UNKNOWN
# and red. Nothing else is green: not a push that exited 0, not an edge that said 200.
#
# Trust: callers hand a token to this step on main only. The script checks nothing about that: with
# no ATTIC_TOKEN it fails loudly.
set -eou pipefail

cache="${1:-}"
roots="${2:-}"
if [ -z "$cache" ] || [ -z "$roots" ]; then
  echo "Usage: $0 <cache> <roots.tsv>"
  exit 64
fi

here="$(dirname "$0")"
# shellcheck disable=SC1091 # read at run time, not followed by the hook
source "$here/cache-lib.sh"

fail() {
  ci_error "Attic push failed" "$1"
  {
    echo "### ❌ Attic push failed"
    echo
    echo "$1"
    echo
    echo "Consumers will build the affected packages from source until a later push succeeds."
  } | ci_summary
  exit 1
}

trap attic_logout EXIT

# 1. Something to publish, and exactly what evaluation said there should be: the number of rows
#    must be above 0 and equal to the expected number of outputs (written by the planning script).
dir="$(dirname "$roots")"
[ -s "$roots" ] || fail "nothing to publish: $roots is missing or empty (the build produced no outputs)."
expected=""
[ -f "$dir/expected-count" ] && expected=$(cat "$dir/expected-count")
case "$expected" in
"" | *[!0-9]*) fail "no valid expected-count next to $roots: cannot tell whether the list is complete." ;;
esac
[ "$expected" -gt 0 ] || fail "evaluation expected 0 outputs: nothing is never 'all confirmed'."
actual=$(awk 'NF { n++ } END { print n + 0 }' "$roots")
[ "$actual" = "$expected" ] || fail "$roots has $actual rows but evaluation expected $expected outputs."
awk -F'\t' 'NF != 4 || $2 == "" || $3 == "" || $4 !~ /^\/nix\/store\// { bad = 1 } END { exit bad }' "$roots" || fail "$roots has a malformed row."

# 2. The client, then the login. The token only ever comes from the environment.
attic_file="$dir/attic-bin"
if [ -f "$attic_file" ]; then ATTIC_BIN=$(cat "$attic_file"); fi
ATTIC_BIN="${ATTIC_BIN:-$(command -v attic || true)}"
export ATTIC_BIN
[ -n "$ATTIC_BIN" ] && [ -x "$ATTIC_BIN" ] || fail "the attic client is not available."
[ -n "${ATTIC_TOKEN:-}" ] || fail "ATTIC_TOKEN is not set: the secret is missing or empty."
"$ATTIC_BIN" login "${cache%%:*}" "$CACHE_PUSH_URL" "$ATTIC_TOKEN" >/dev/null 2>&1 || fail "attic login to $CACHE_PUSH_URL failed."
"$ATTIC_BIN" cache info "$cache" >/dev/null 2>&1 || fail "logged in, but '$cache' is not accessible: the token is expired, scoped to another cache, or the endpoint is down."

# 3. What can be pushed from this store: the roots that are here. A root that is not (an old
#    release whose build failed) is not pushed; step 5 reports it as missing.
local_paths=()
while IFS=$'\t' read -r _label _pkg _out path || [ -n "$path" ]; do
  if nix path-info "$path" >/dev/null 2>&1; then local_paths+=("$path"); fi
done <"$roots"

# 4. Push, three tries. Already-present paths cost nothing, so a retry is safe. The caller's step
#    timeout bounds the whole thing; nothing here waits long.
if [ "${#local_paths[@]}" -gt 0 ]; then
  echo "🫸 Pushing ${#local_paths[@]} roots to $cache"
  pushed=0
  for attempt in 1 2 3; do
    if push_ours "$cache" "${local_paths[@]}"; then
      pushed=1
      break
    fi
    echo "⚠️ attic push attempt ${attempt} failed"
    [ "$attempt" -lt 3 ] && sleep $((attempt * ${CACHE_PUSH_BACKOFF:-10}))
  done
  [ "$pushed" = 1 ] || fail "attic push to '$cache' failed 3 times."
fi

# 5. Prove it at the direct endpoint. One walk over all roots together: they share most of their
#    closures. Only when that is not all green, go root by root to name what is wrong.
echo "🔎 Verifying every output and its whole closure at $CACHE_VERIFY_URL"
CLOSURE_MEMO=$(mktemp -d)
export CLOSURE_MEMO
roots_all=()
while IFS=$'\t' read -r _label _pkg _out path || [ -n "$path" ]; do roots_all+=("$path"); done <"$roots"
confirmed=0
if closure_check "${roots_all[@]}" >/dev/null; then confirmed=1; fi
summary=""
bad=0
unknown=0
total=0
while IFS=$'\t' read -r label pkg out path || [ -n "$path" ]; do
  total=$((total + 1))
  [ "$confirmed" = 0 ] || continue
  rc=0
  culprits=$(closure_check "$path") || rc=$?
  if [ "$rc" != 0 ]; then
    if [ "$rc" = 1 ]; then
      bad=$((bad + 1))
      state="MISSING"
    else
      unknown=$((unknown + 1))
      state="UNKNOWN"
    fi
    echo "❌ ${label} ${pkg}.${out}: ${state}"
    printf '%s\n' "$culprits" | sed 's/^/     /'
    summary+="| \`${label}\` | ${pkg}.${out} | **${state}** |"$'\n'
  fi
done <"$roots"
rm -rf "$CLOSURE_MEMO"

# Every row of the list must have been processed: not one fewer, not one more.
if [ "$total" != "$expected" ]; then
  fail "verified $total outputs but evaluation expected $expected: the list changed or a row was skipped."
fi

if [ "$bad" -gt 0 ] || [ "$unknown" -gt 0 ]; then
  {
    echo "### ❌ Registry cache: ${bad} outputs with something missing, ${unknown} unknown (of ${total})"
    echo
    echo "| release | output | state |"
    echo "|---|---|---|"
    printf '%s' "$summary"
  } | ci_summary
  fail "${bad} outputs have a path missing from the cache and ${unknown} could not be confirmed (of ${total}); see the log."
fi
if [ -e "$dir/problems" ]; then
  fail "the plan reported problems: $(cat "$dir/problems")"
fi
echo "✅ All ${total} outputs and their whole closures are served"
{
  echo "### ✅ Registry cache: ${total} outputs, whole closures confirmed at the direct endpoint"
} | ci_summary
