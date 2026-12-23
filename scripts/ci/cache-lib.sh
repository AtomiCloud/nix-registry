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

# HTTP status of <base>/<hash>.narinfo; retries only the "could not tell" answers.
#   narinfo_code <base-url> <32-char-hash>
narinfo_code() {
  local code="" i
  for i in 1 2 3; do
    code=$(curl -s -o /dev/null -m 30 -w '%{http_code}' "$1/$2.narinfo" 2>/dev/null) || true
    case "$code" in
    200 | 404)
      echo "$code"
      return 0
      ;;
    esac
    [ "$i" -lt 3 ] && sleep $((i * CACHE_RETRY_SLEEP))
  done
  echo "${code:-000}"
}

# HIT (our cache), UPSTREAM (cache.nixos.org has it), MISS, or UNKNOWN (could not tell).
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
  tr '\n' '\0' |
    xargs -0 -P 8 -I '{}' bash -c '
      source "$1"
      [ -n "$2" ] || exit 0
      [ "$(narinfo_code "$UPSTREAM_URL" "$(basename "$2" | cut -c1-32)")" = 200 ] || printf "%s\n" "$2"
    ' _ "$self" '{}'
}

# Push the paths AND their closures, but only the paths cache.nixos.org does not already serve.
#
# `attic push <paths>` uploads each path's whole runtime closure, which for a registry tool is mostly
# nixpkgs: on 23 Dec 275 of the 288 paths a runner took from our cache (3.7 GB of 4.2 GB) were public
# ones, copied once to our storage and then served to every consumer from the slower cache. They
# cost upload time, storage and download time, and buy nothing: a consumer always reads
# cache.nixos.org too. So: take the closure ourselves, drop what is public, push the rest alone.
#   push_ours <cache> <store-path>...
push_ours() {
  local cache="$1"
  shift
  local closure ours total n_ours
  closure=$(nix path-info -r "$@" | sort -u)
  total=$(printf '%s\n' "$closure" | grep -c . || true)
  ours=$(printf '%s\n' "$closure" | filter_not_public)
  n_ours=$(printf '%s\n' "$ours" | grep -c . || true)
  echo "📦 closure ${total} paths: ${n_ours} ours to push, $((total - n_ours)) already on cache.nixos.org (skipped)"
  [ "$n_ours" -gt 0 ] || return 0
  printf '%s\n' "$ours" | attic push --stdin --no-closure "$cache"
}

# How many MISS rows are on stdin. Zero is a normal answer, so this never fails (a bare
# `grep -c` exits 1 on zero matches, and under `set -e` that ends the whole script).
count_miss() {
  awk '/^MISS/ { n++ } END { print n + 0 }'
}
