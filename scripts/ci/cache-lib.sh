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
# origin has lost). Push endpoint without the cache name.
CACHE_VERIFY_URL="${CACHE_VERIFY_URL:-$CACHE_DIRECT_URL}"
CACHE_PUSH_URL="${CACHE_PUSH_URL:-https://attic-direct.primordial.atomi.cloud}"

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

# Does the origin really have this NAR? Prints 200 (yes), 404 (no) or 000 (could not tell); rc 0.
# The origin answers a NAR request with a 307 to a presigned storage URL WITHOUT looking at the
# object, so a 307 alone proves nothing: follow it with a ranged GET of one byte (206 or 200 = there,
# 404 = gone). A presigned URL signs the GET method, so HEAD on it would not do. The URL is never printed.
#   nar_status <nar-url>
nar_status() {
  local out code loc rc=0
  out=$(curl -s -I -m 30 -o /dev/null -w '%{http_code} %{redirect_url}' "$1" 2>/dev/null) || rc=$?
  if [ "$rc" != 0 ]; then
    echo 000
    return 0
  fi
  code=${out%% *}
  loc=${out#* }
  case "$code" in
  200 | 404) echo "$code" ;;
  307)
    if [ -z "$loc" ]; then
      echo 000
      return 0
    fi
    rc=0
    code=$(curl -s -r 0-0 -m 30 -o /dev/null -w '%{http_code}' "$loc" 2>/dev/null) || rc=$?
    if [ "$rc" != 0 ]; then
      echo 000
      return 0
    fi
    case "$code" in
    200 | 206) echo 200 ;;
    404) echo 404 ;;
    *) echo 000 ;;
    esac
    ;;
  *) echo 000 ;;
  esac
}

# One path, confirmed. Worker for closure_check: one TSV row on stdout,
#   STATUS<TAB>path<TAB>references (full paths, space separated)
# HIT       our cache serves it (a narinfo for exactly this path, with a NarHash) AND the origin really
#           has its NAR (200, or a 307 whose storage object answers a ranged GET); references follow
# UPSTREAM  not ours, but cache.nixos.org serves it (a consumer gets it; nothing to push)
# MISS      neither has it, or the narinfo is there and the NAR file is not
# UNKNOWN   could not tell
# This proves metadata at the origin, and that the origin answers for the NAR: not that the NAR's
# bytes are intact, and nothing about signatures (Nix verifies those on download).
# The base is CACHE_VERIFY_URL: the DIRECT endpoint, never the Cloudflare edge, which can say 200
# for a path the origin no longer has. Answers are remembered in $CLOSURE_MEMO (never UNKNOWN).
#   closure_row <store-path>
closure_row() {
  local path="$1" hash body code refs row nar ncode rc i
  hash=$(basename "$path" | cut -c1-32)
  if [ -n "${CLOSURE_MEMO:-}" ] && [ -f "$CLOSURE_MEMO/$hash" ]; then
    cat "$CLOSURE_MEMO/$hash"
    return 0
  fi
  body=$(mktemp)
  code=$(narinfo_get "$CACHE_VERIFY_URL" "$hash" "$body" "$path")
  case "$code" in
  200)
    nar=$(awk '/^URL:/ { print $2; exit }' "$body")
    ncode=000
    if [ -n "$nar" ] && grep -q '^NarHash: ' "$body"; then
      for i in 1 2 3; do
        ncode=$(nar_status "$CACHE_VERIFY_URL/$nar")
        case "$ncode" in 200 | 404) break ;; esac
        [ "$i" -lt 3 ] && sleep $((i * CACHE_RETRY_SLEEP))
      done
    fi
    case "$ncode" in
    200)
      # Attic leaves the References line out when a path has none of its own (cache.nixos.org then
      # lists only the self-reference). So a missing line is "none" ONLY in a complete narinfo: one
      # that also has its NarSize and Sig lines. A body cut short is UNKNOWN. Every token must look
      # like a store basename. The awk status is checked: a failed awk is UNKNOWN, never "no refs".
      rc=0
      refs=$(awk '
        /^NarSize: / { size = 1 }
        /^Sig: / { sig = 1 }
        /^References:/ { for (i = 2; i <= NF; i++) { if ($i !~ /^[0-9a-z]{32}-[^\/ ]+$/) bad = 1; else printf "/nix/store/%s ", $i } }
        END { if (!size || !sig || bad) exit 3 }
      ' "$body") || rc=$?
      if [ "$rc" = 0 ]; then
        row=$(printf 'HIT\t%s\t%s' "$path" "$refs")
      else
        row=$(printf 'UNKNOWN\t%s\t' "$path")
      fi
      ;;
    404) row=$(printf 'MISS\t%s\t' "$path") ;;
    *) row=$(printf 'UNKNOWN\t%s\t' "$path") ;;
    esac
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

# Paths on stdin -> closure_row rows, CACHE_PARALLEL at a time. Non-zero if xargs or any worker
# failed. Each worker writes a file of its own: rows are long (all references of a path), and many
# workers on one pipe could mix them.
closure_rows() {
  local self="${BASH_SOURCE[0]}" dir rc=0
  dir=$(mktemp -d) || return 1
  export CACHE_VERIFY_URL CACHE_DIRECT_URL UPSTREAM_URL CACHE_RETRY_SLEEP CLOSURE_MEMO
  # shellcheck disable=SC2016 # the worker script is expanded by the child bash, not here
  (
    set -o pipefail
    tr '\n' '\0' | xargs -0 -P "${CACHE_PARALLEL:-24}" -I '{}' bash -c 'source "$1"; closure_row "$2" >>"$3/$$"' _ "$self" '{}' "$dir"
  ) || rc=$?
  [ "$rc" != 0 ] || find "$dir" -type f -exec cat {} + || rc=$?
  rm -rf "$dir"
  return "$rc"
}

# Is every one of these store paths, AND everything they reference, confirmed (HIT at the direct
# endpoint, or UPSTREAM)? Walks the References of each narinfo until every path of the closure has
# been seen. Prints the unconfirmed ones as STATUS<TAB>path. Exit: 0 all confirmed; 1 at least one
# MISS; 2 no MISS but something unknown.
#
# FAIL CLOSED. Callers run this under `||` or `if`, where `set -e` is off, so nothing here may rely
# on it: every step below checks its own status, and any failure of the checker itself (a temp
# file, sort, comm, awk, a dead worker, a row that is not a row) is an UNKNOWN and exit 2. A root
# that was never visited, an empty argument list, an empty path and an empty frontier at the start
# are all red; `grep` exiting 1 (no lines) is told apart from `grep` failing (2 or more).
#   closure_check <store-path>...
closure_check() {
  local work seen rows_all bad rows rc worst p
  if [ $# -eq 0 ]; then
    printf 'MISS\t(no paths given)\n'
    return 1
  fi
  for p in "$@"; do
    case "$p" in
    /nix/store/?*) ;;
    *)
      printf 'UNKNOWN\t(not a store path: %s)\n' "$p"
      return 2
      ;;
    esac
  done
  work=$(mktemp -d) || {
    printf 'UNKNOWN\t(closure check: mktemp failed)\n'
    return 2
  }
  seen="$work/seen" rows_all="$work/rows" bad="$work/bad"
  if ! { : >"$seen" && : >"$rows_all" && : >"$bad" && printf '%s\n' "$@" | sort -u >"$work/roots"; }; then
    printf 'UNKNOWN\t(closure check: could not write its work files)\n'
    rm -rf "$work"
    return 2
  fi
  cp "$work/roots" "$work/frontier" || {
    printf 'UNKNOWN\t(closure check: cp failed)\n'
    rm -rf "$work"
    return 2
  }
  if [ ! -s "$work/frontier" ]; then
    printf 'UNKNOWN\t(closure check: empty frontier at the start)\n'
    rm -rf "$work"
    return 2
  fi

  while [ -s "$work/frontier" ]; do
    cat "$work/frontier" >>"$seen" || {
      printf 'UNKNOWN\t(closure check: seen file)\n'
      rm -rf "$work"
      return 2
    }
    rc=0
    rows=$(closure_rows <"$work/frontier") || rc=$?
    if [ "$rc" != 0 ]; then
      printf 'UNKNOWN\t(closure check: a worker failed, status %s)\n' "$rc"
      rm -rf "$work"
      return 2
    fi
    # Every row must be a row: STATUS, a store path, a references column.
    if [ -n "$rows" ] && printf '%s\n' "$rows" | awk -F'\t' 'NF != 3 || $1 !~ /^(HIT|UPSTREAM|MISS|UNKNOWN)$/ || $2 !~ /^\/nix\/store\// { exit 1 }'; then :; else
      printf 'UNKNOWN\t(closure check: a worker printed something that is not a row)\n'
      rm -rf "$work"
      return 2
    fi
    printf '%s\n' "$rows" >>"$rows_all" || {
      printf 'UNKNOWN\t(closure check: rows file)\n'
      rm -rf "$work"
      return 2
    }
    # Each path asked about must have exactly one row; a missing one is unconfirmed.
    printf '%s\n' "$rows" | cut -f2 | sort -u >"$work/answered" || {
      printf 'UNKNOWN\t(closure check: sort failed)\n'
      rm -rf "$work"
      return 2
    }
    rc=0
    comm -23 "$work/frontier" "$work/answered" >"$work/unanswered" || rc=$?
    if [ "$rc" != 0 ]; then
      printf 'UNKNOWN\t(closure check: comm failed)\n'
      rm -rf "$work"
      return 2
    fi
    awk '{ print "UNKNOWN\t" $0 }' "$work/unanswered" >>"$bad" || {
      printf 'UNKNOWN\t(closure check: awk failed)\n'
      rm -rf "$work"
      return 2
    }
    printf '%s\n' "$rows" | awk -F'\t' '$1 == "MISS" || $1 == "UNKNOWN" { print $1 "\t" $2 }' >>"$bad" || {
      printf 'UNKNOWN\t(closure check: awk failed)\n'
      rm -rf "$work"
      return 2
    }
    printf '%s\n' "$rows" | awk -F'\t' '$1 == "HIT" { n = split($3, a, " "); for (i = 1; i <= n; i++) print a[i] }' | sort -u >"$work/refs" || {
      printf 'UNKNOWN\t(closure check: references)\n'
      rm -rf "$work"
      return 2
    }
    rc=0
    grep -vxFf "$seen" "$work/refs" >"$work/frontier" || rc=$?
    if [ "$rc" != 0 ] && [ "$rc" != 1 ]; then
      printf 'UNKNOWN\t(closure check: grep failed, status %s)\n' "$rc"
      rm -rf "$work"
      return 2
    fi
  done

  # Every root must have been visited.
  sort -u "$rows_all" | cut -f2 | sort -u >"$work/visited" || {
    printf 'UNKNOWN\t(closure check: visited)\n'
    rm -rf "$work"
    return 2
  }
  rc=0
  comm -23 "$work/roots" "$work/visited" >"$work/unvisited" || rc=$?
  if [ "$rc" != 0 ]; then
    printf 'UNKNOWN\t(closure check: comm failed)\n'
    rm -rf "$work"
    return 2
  fi
  awk '{ print "UNKNOWN\t" $0 }' "$work/unvisited" >>"$bad" || {
    printf 'UNKNOWN\t(closure check: awk failed)\n'
    rm -rf "$work"
    return 2
  }
  sort -u "$bad" || {
    printf 'UNKNOWN\t(closure check: sort failed)\n'
    rm -rf "$work"
    return 2
  }
  worst=$(awk -F'\t' '$1 == "MISS" { m = 1 } $1 == "UNKNOWN" { u = 1 } END { print m ? 1 : (u ? 2 : 0) }' "$bad") || worst=2
  rm -rf "$work"
  case "$worst" in 0 | 1 | 2) return "$worst" ;; *) return 2 ;; esac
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
