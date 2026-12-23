#!/usr/bin/env bash
# shellcheck shell=bash
#
# Shared helpers for cache-build.sh, cache-audit.sh and cache-heal.sh. Sourced, never run.
#
# THE PUBLIC CACHE (read by every consumer, no token):
#   pull   https://attic.primordial.atomi.cloud/primordial        Cloudflare-proxied, edge-cached
#   direct https://attic-direct.primordial.atomi.cloud/primordial DNS-only, bypasses the proxy
# A narinfo is the cache's "I have this store path" answer: 200 = present, 404 = absent.
# Anything else (000 timeout, 5xx) means "could not tell", and is never read as "absent":
# an outage must not look like a clean audit or like a mass of missing packages.

CACHE_PULL_URL="${CACHE_PULL_URL:-https://attic.primordial.atomi.cloud/primordial}"
CACHE_DIRECT_URL="${CACHE_DIRECT_URL:-https://attic-direct.primordial.atomi.cloud/primordial}"
# A path cache.nixos.org already serves needs no copy here (consumers read both).
UPSTREAM_URL="${UPSTREAM_URL:-https://cache.nixos.org}"
CACHE_RETRY_SLEEP="${CACHE_RETRY_SLEEP:-2}"
# What the closure check reads: the DIRECT endpoint (the Cloudflare edge can say 200 for a path the
# origin has lost). Push endpoint without the cache name, and the key a consumer verifies.
CACHE_VERIFY_URL="${CACHE_VERIFY_URL:-$CACHE_DIRECT_URL}"
CACHE_PUSH_URL="${CACHE_PUSH_URL:-https://attic-direct.primordial.atomi.cloud}"
CACHE_KEY_NAME="${CACHE_KEY_NAME:-primordial}"

# A GitHub Actions error annotation; plain text anywhere else.
ci_error() { echo "::error title=$1::$2"; }

# Append stdin to the job summary when running in Actions, else print it.
ci_summary() {
  if [ -n "${GITHUB_STEP_SUMMARY:-}" ]; then cat >>"$GITHUB_STEP_SUMMARY"; else cat; fi
}

# The current Nix system, e.g. x86_64-linux.
current_system() { nix eval --raw --impure --expr 'builtins.currentSystem'; }

# Every output a consumer realises, of every package a flake exports for a system, as TSV:
# package<TAB>output<TAB>path. "Realises" means the outputs `nix build .#pkg` builds and a
# dev shell puts on PATH: `meta.outputsToInstall`, or the default output. An output nobody
# asks for (the python tools' `dist` wheels) is neither audited nor pushed.
#   cache_outputs <flake-ref> <system>
cache_outputs() {
  local flake="$1" system="$2"
  # shellcheck disable=SC2016 # `${...}` below is Nix, not shell
  nix eval --raw "${flake}#packages.${system}" --apply '
    ps: builtins.concatStringsSep "\n" (builtins.concatLists (builtins.map
      (n: let p = ps.${n}; in
        builtins.map (o: "${n}\t${o}\t${p.${o}.outPath}") (p.meta.outputsToInstall or [ (p.outputName or "out") ]))
      (builtins.attrNames ps)))
  '
}

# ---- reading the cache: what counts as "served" -------------------------------------------------
#
# A narinfo answer is trusted only when ALL of these hold: curl itself exited 0 (a 200 header
# followed by a dropped connection is not an answer), the status is 200 or 404, and a 200 body is
# really a narinfo for the path asked about (a proxy's HTML page is not).

# Status of <base>/<hash>.narinfo, body saved to <body-file> on a valid 200. Retries only the
# "could not tell" answers. Prints 200, 404 or 000 (could not tell).
#   narinfo_get <base-url> <32-char-hash> <body-file> [<expected-store-path>]
narinfo_get() {
  local base="$1" hash="$2" body="$3" want="${4:-}" code rc i
  for i in 1 2 3; do
    rc=0
    code=$(curl -s -o "$body" -m 30 -w '%{http_code}' "$base/$hash.narinfo" 2>/dev/null) || rc=$?
    if [ "$rc" = 0 ]; then
      case "$code" in
      404)
        echo 404
        return 0
        ;;
      200)
        if [ -n "$want" ]; then
          if grep -qxF "StorePath: $want" "$body"; then
            echo 200
            return 0
          fi
        elif grep -q "^StorePath: /nix/store/$hash-" "$body"; then
          echo 200
          return 0
        fi
        ;;
      esac
    fi
    [ "$i" -lt 3 ] && sleep $((i * CACHE_RETRY_SLEEP))
  done
  echo 000
}

# narinfo_get without keeping the body.
#   narinfo_code <base-url> <32-char-hash>
narinfo_code() {
  local f code
  f=$(mktemp)
  code=$(narinfo_get "$1" "$2" "$f")
  rm -f "$f"
  echo "$code"
}

# One path, confirmed. Worker for closure_check: one TSV row on stdout,
#   STATUS<TAB>path<TAB>references (full paths, space separated)
# HIT       our cache serves it, signed by our key, and lists its references
# UPSTREAM  not ours, but cache.nixos.org serves it (a consumer gets it; nothing to push)
# MISS      neither has it
# UNKNOWN   could not tell, or an answer that is not a valid, signed narinfo
# The base is CACHE_VERIFY_URL: the DIRECT endpoint, never the Cloudflare edge, which can say 200
# for a path the origin no longer has. Answers are remembered in $CLOSURE_MEMO (never UNKNOWN).
#   closure_row <store-path>
closure_row() {
  local path="$1" hash body code refs row
  hash=$(basename "$path" | cut -c1-32)
  if [ -n "${CLOSURE_MEMO:-}" ] && [ -f "$CLOSURE_MEMO/$hash" ]; then
    cat "$CLOSURE_MEMO/$hash"
    return 0
  fi
  body=$(mktemp)
  code=$(narinfo_get "$CACHE_VERIFY_URL" "$hash" "$body" "$path")
  case "$code" in
  200)
    if grep -q '^NarHash: ' "$body" && grep -q "^Sig: ${CACHE_KEY_NAME}:" "$body"; then
      refs=$(awk '/^References:/ { for (i = 2; i <= NF; i++) printf "/nix/store/%s ", $i }' "$body")
      row=$(printf 'HIT\t%s\t%s' "$path" "$refs")
    else
      row=$(printf 'UNKNOWN\t%s\t' "$path")
    fi
    ;;
  404)
    case "$(narinfo_get "$UPSTREAM_URL" "$hash" "$body" "$path")" in
    200) row=$(printf 'UPSTREAM\t%s\t' "$path") ;;
    404) row=$(printf 'MISS\t%s\t' "$path") ;;
    *) row=$(printf 'UNKNOWN\t%s\t' "$path") ;;
    esac
    ;;
  *) row=$(printf 'UNKNOWN\t%s\t' "$path") ;;
  esac
  rm -f "$body"
  case "$row" in
  UNKNOWN*) ;;
  *) [ -z "${CLOSURE_MEMO:-}" ] || printf '%s\n' "$row" >"$CLOSURE_MEMO/$hash" ;;
  esac
  printf '%s\n' "$row"
}

# Paths on stdin -> closure_row rows, eight at a time.
closure_rows() {
  local self="${BASH_SOURCE[0]}"
  export CACHE_VERIFY_URL CACHE_DIRECT_URL UPSTREAM_URL CACHE_RETRY_SLEEP CACHE_KEY_NAME CLOSURE_MEMO
  # shellcheck disable=SC2016 # the worker script is expanded by the child bash, not here
  tr '\n' '\0' | xargs -0 -P 8 -I '{}' bash -c 'source "$1"; closure_row "$2"' _ "$self" '{}'
}

# Is every one of these store paths, AND everything they reference, confirmed (HIT at the direct
# endpoint, or UPSTREAM)? Walks the References of each narinfo until every path of the closure has
# been seen. Prints the unconfirmed ones as STATUS<TAB>path. Exit: 0 all confirmed; 1 at least one
# MISS; 2 no MISS but something unknown. An empty argument list is an error (1): nothing is never
# "all confirmed".
#   closure_check <store-path>...
closure_check() {
  if [ $# -eq 0 ]; then
    echo "MISS	(no paths given)"
    return 1
  fi
  local seen bad frontier rows next missing worst=0
  seen=$(mktemp)
  bad=$(mktemp)
  : >"$seen"
  frontier=$(printf '%s\n' "$@" | sort -u)
  while [ -n "$frontier" ]; do
    printf '%s\n' "$frontier" >>"$seen"
    rows=$(printf '%s\n' "$frontier" | closure_rows) || true
    # A worker that died leaves no row: that path is unconfirmed, never "fine".
    missing=$(comm -23 <(printf '%s\n' "$frontier") <(printf '%s\n' "$rows" | cut -f2 | sort -u)) || true
    [ -z "$missing" ] || printf '%s\n' "$missing" | sed 's/^/UNKNOWN\t/' >>"$bad"
    printf '%s\n' "$rows" | awk -F'\t' '$1 == "MISS" || $1 == "UNKNOWN" { print $1 "\t" $2 }' >>"$bad"
    next=$(printf '%s\n' "$rows" | awk -F'\t' '$1 == "HIT" { n = split($3, a, " "); for (i = 1; i <= n; i++) print a[i] }' | sort -u | grep -vxFf "$seen") || next=""
    frontier="$next"
  done
  sort -u "$bad"
  if grep -q '^MISS' "$bad"; then worst=1; elif [ -s "$bad" ]; then worst=2; fi
  rm -f "$seen" "$bad"
  return "$worst"
}

# HIT (our cache), UPSTREAM (cache.nixos.org has it), MISS, or UNKNOWN (could not tell).
# Only the path itself; closure_check does the closure.
#   classify_path <store-path> [base-url]
classify_path() {
  local path="$1" base="${2:-$CACHE_PULL_URL}" hash code
  hash=$(basename "$path" | cut -c1-32)
  code=$(narinfo_code "$base" "$hash")
  case "$code" in
  200)
    echo HIT
    return 0
    ;;
  404) ;;
  *)
    echo UNKNOWN
    return 0
    ;;
  esac
  code=$(narinfo_code "$UPSTREAM_URL" "$hash")
  case "$code" in
  200) echo UPSTREAM ;;
  404) echo MISS ;;
  *) echo UNKNOWN ;;
  esac
}

# One TSV row (package<TAB>output<TAB>path) in, STATUS<TAB>package<TAB>output<TAB>path out.
#   classify_row <row> [base-url]
classify_row() {
  local row="$1" base="${2:-$CACHE_PULL_URL}" pkg out path
  IFS=$'\t' read -r pkg out path <<<"$row"
  printf '%s\t%s\t%s\t%s\n' "$(classify_path "$path" "$base")" "$pkg" "$out" "$path"
}

# Classify TSV rows from stdin, eight at a time, sorted by status then package.
#   classify_rows [base-url]
classify_rows() {
  local base="${1:-$CACHE_PULL_URL}" self="${BASH_SOURCE[0]}"
  export CACHE_PULL_URL CACHE_DIRECT_URL UPSTREAM_URL CACHE_RETRY_SLEEP
  # shellcheck disable=SC2016 # the worker script is expanded by the child bash, not here
  tr '\n' '\0' |
    xargs -0 -P 8 -I '{}' bash -c 'source "$1"; classify_row "$2" "$3"' _ "$self" '{}' "$base" |
    sort -t "$(printf '\t')" -k1,1 -k2,2 -k3,3
}

# Store paths from stdin that cache.nixos.org does NOT serve (a path we cannot tell about is kept:
# an outage must never make us skip a push).
#   filter_not_public
filter_not_public() {
  local self="${BASH_SOURCE[0]}"
  export CACHE_PULL_URL CACHE_DIRECT_URL UPSTREAM_URL CACHE_RETRY_SLEEP
  # shellcheck disable=SC2016 # the worker script is expanded by the child bash, not here
  (
    set -o pipefail
    tr '\n' '\0' |
      xargs -0 -P 8 -I '{}' bash -c '
        source "$1"
        [ -n "$2" ] || exit 0
        [ "$(narinfo_code "$UPSTREAM_URL" "$(basename "$2" | cut -c1-32)")" = 200 ] || printf "%s\n" "$2"
      ' _ "$self" '{}'
  )
}

# Push the paths AND their closures, but only the paths cache.nixos.org does not already serve.
#
# `attic push <paths>` uploads each path's whole runtime closure, which for a registry tool is mostly
# nixpkgs: on 23 Dec 275 of the 288 paths a runner took from our cache (3.7 GB of 4.2 GB) were public
# ones, copied once to our storage and then served to every consumer from the slower cache. They
# cost upload time, storage and download time, and buy nothing: a consumer always reads
# cache.nixos.org too. So: take the closure ourselves, drop what is public, push the rest alone.
#
# Every step is checked by hand: this runs inside `if` and `||` in callers, where `set -e` is off,
# so a failed `nix path-info` would otherwise look like an empty closure and "nothing to push".
# The caller still proves the result with closure_check; this only has to not lie about failing.
#   push_ours <cache> <store-path>...
push_ours() {
  local cache="$1" attic="${ATTIC_BIN:-attic}" closure ours total n_ours
  shift
  if [ $# -eq 0 ]; then
    echo "push_ours: no store paths given" >&2
    return 1
  fi
  if ! closure=$(nix path-info -r "$@"); then
    echo "push_ours: nix path-info -r failed" >&2
    return 1
  fi
  closure=$(printf '%s\n' "$closure" | sort -u)
  if [ -z "$closure" ]; then
    echo "push_ours: empty closure for $*" >&2
    return 1
  fi
  total=$(printf '%s\n' "$closure" | awk 'NF { n++ } END { print n + 0 }')
  if ! ours=$(printf '%s\n' "$closure" | filter_not_public); then
    echo "push_ours: filtering public paths failed" >&2
    return 1
  fi
  n_ours=$(printf '%s\n' "$ours" | awk 'NF { n++ } END { print n + 0 }')
  echo "📦 closure ${total} paths: ${n_ours} ours to push, $((total - n_ours)) already on cache.nixos.org (skipped)"
  [ "$n_ours" -gt 0 ] || return 0
  "$attic" push --stdin --no-closure "$cache" <<<"$ours"
}

# How many MISS rows are on stdin. Zero is a normal answer, so this never fails (a bare
# `grep -c` exits 1 on zero matches, and under `set -e` that ends the whole script).
count_miss() {
  awk '/^MISS/ { n++ } END { print n + 0 }'
}

# The attic client's saved login lives in its config file. Remove it: a token must not stay on a
# runner after the step that needed it.
attic_logout() {
  rm -rf "${XDG_CONFIG_HOME:-$HOME/.config}/attic" "$HOME/Library/Application Support/attic"
}
