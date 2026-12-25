#!/usr/bin/env bash
# Tests for the cache scripts (cache-audit.sh, cache-build.sh, cache-push.sh, cache-heal.sh,
# packages.sh's guard) and for where the push token may appear in the workflows.
#
# They run against stub `nix`, `curl` and `attic` on PATH, so they need no network, no token and
# no store; they take a couple of seconds. Each PLANTED FAULT must be caught: a missing output, a
# missing runtime dependency, a cache outage, a failed login, a failed push, a push the cache does
# not serve, a failing `nix path-info`, a curl that dies after a 200 header, an edge that says 200
# where the origin says 404, a build with no outputs, a package nobody listed, a ref that is not a
# release tag, a token where it must not be. A run that lets one through fails the test.
set -uo pipefail

repo="$(cd "$(dirname "$0")/../../.." && pwd)"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
fix="$tmp/fix"
stubs="$tmp/bin"
mkdir -p "$fix" "$stubs" "$tmp/home" "$fix/attic-pkg/bin"

export REAL_COMM REAL_SORT REAL_GREP REAL_XARGS REAL_AWK
REAL_AWK=$(command -v awk) REAL_COMM=$(command -v comm) REAL_SORT=$(command -v sort) REAL_GREP=$(command -v grep) REAL_XARGS=$(command -v xargs)
export PATH="$stubs:$PATH"
export FIX="$fix"
export HOME="$tmp/home"
# CI sets XDG_CONFIG_HOME; the stub attic and attic_logout must agree on one config dir
export XDG_CONFIG_HOME="$HOME/.config"
export CACHE_RETRY_SLEEP=0 CACHE_PUSH_BACKOFF=0
CACHE_DIRECT_URL=https://attic-direct.primordial.atomi.cloud/primordial

# The store paths the stub flake "exports". Hash = the first 32 characters after /nix/store/.
H_A=aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa
H_B=bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb
H_C=cccccccccccccccccccccccccccccccc
H_D=dddddddddddddddddddddddddddddddd
H_X=xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx
P_A="/nix/store/${H_A}-tool-a-1.0"
P_B="/nix/store/${H_B}-tool-b-1.0"
P_C="/nix/store/${H_C}-tool-c-1.0"
P_D="/nix/store/${H_D}-glibc-2.42"
P_X="/nix/store/${H_X}-private-dep-1.0"

cat >"$stubs/nix" <<'STUB'
#!/usr/bin/env bash
echo "$*" >>"$FIX/nix.log"
case "$*" in
  *currentSystem*) printf 'x86_64-linux'; exit 0 ;;
  *"eval --raw"*outPath*) cat "$FIX/outputs.tsv"; exit 0 ;;
  *"eval --raw"*attrNames*) cat "$FIX/attrs.txt"; exit 0 ;;
  "path-info -r "*) [ -z "${NIX_PATHINFO_RC:-}" ] || exit "$NIX_PATHINFO_RC"; cat "$FIX/closure.txt"; exit 0 ;;
  "path-info "*) for p in "${@:2}"; do grep -qxF "$p" "$FIX/store.txt" || exit 1; done; exit 0 ;;
  *"build --no-link --print-out-paths"*attic*) echo "$FIX/attic-pkg"; exit 0 ;;
  *"build --no-link"*) exit "${NIX_BUILD_RC:-0}" ;;
esac
echo "stub nix: unexpected: $*" >&2
exit 99
STUB
cat >"$stubs/curl" <<'STUB'
#!/usr/bin/env bash
out=""; wflag=0; args=("$@")
for ((i = 0; i < ${#args[@]}; i++)); do
  case "${args[i]}" in -o) out="${args[i + 1]}" ;; -w) wflag=1 ;; esac
done
url="${*: -1}"
case "$url" in
  https://r2.stub/*) o=${url##*/}; c=206; [ ! -f "$FIX/obj-$o" ] || c=$(cat "$FIX/obj-$o"); printf '%s' "$c"; exit 0 ;;
esac
hash="${url##*/}"; hash="${hash%.narinfo}"; isnar=0
case "$url" in */nar/*.nar) hash="${hash%.nar}"; isnar=1 ;; esac
case "$url" in
  *attic-direct*) kind=direct ;;
  *attic.primordial*) kind=pull ;;
  *cache.nixos.org*) kind=up ;;
  *) kind=other ;;
esac
code=404
if [ "$isnar" = 1 ]; then
  code=307; [ ! -f "$FIX/nar-$hash" ] || code=$(cat "$FIX/nar-$hash")
  loc=""; [ "$code" != 307 ] || loc="https://r2.stub/$hash"
  [ "$wflag" = 1 ] && printf '%s %s' "$code" "$loc"
  exit 0
fi
if [ -n "${HTTP_ALL:-}" ]; then code="$HTTP_ALL"
elif [ -f "$FIX/http-$kind-$hash" ]; then code=$(cat "$FIX/http-$kind-$hash"); fi
if [ -n "$out" ]; then
  if [ "$code" = 200 ]; then
    p=$(grep -m1 "^/nix/store/$hash-" "$FIX/paths.txt" || echo "/nix/store/$hash-stub")
    [ ! -f "$FIX/wrongpath-$hash" ] || p="/nix/store/$hash-some-other-path"
    {
      echo "StorePath: $p"
      echo "URL: nar/$hash.nar"
      echo "NarHash: sha256:stub"
      if [ -f "$FIX/truncated-$hash" ]; then :
      else
        echo "NarSize: 1"
        [ -f "$FIX/noref-$hash" ] || echo "References: $(cat "$FIX/refs-$hash" 2>/dev/null)"
        echo "Sig: primordial:stub"
      fi
    } >"$out"
  else : >"$out"; fi
fi
[ "$wflag" = 1 ] && printf '%s' "$code"
if [ -f "$FIX/curlrc-$kind-$hash" ]; then exit "$(cat "$FIX/curlrc-$kind-$hash")"; fi
exit 0
STUB
cat >"$stubs/attic" <<'STUB'
#!/usr/bin/env bash
if [ "$1" = login ]; then
  [ "${ATTIC_LOGIN_RC:-0}" = 0 ] || exit "$ATTIC_LOGIN_RC"
  mkdir -p "$HOME/.config/attic" && echo "token = stub" >"$HOME/.config/attic/config.toml"
  exit 0
fi
if [ "$1 $2" = "cache info" ]; then exit "${ATTIC_INFO_RC:-0}"; fi
if [ "$1" = push ]; then
  echo "attic $*" >>"$FIX/attic.log"
  [ -z "${SHRINK_ROOTS:-}" ] || { head -n 2 "$FIX/roots.tsv" >"$FIX/roots.tmp" && mv "$FIX/roots.tmp" "$FIX/roots.tsv"; }
  case " $* " in *" --stdin "*) sed "s/^/stdin: /" >>"$FIX/attic.log" ;; esac
  exit "${ATTIC_PUSH_RC:-0}"
fi
exit 0
STUB
# Wrappers that can be made to fail on demand, to prove the closure check fails closed when one of
# its own steps breaks (callers run it under `||`, where `set -e` is off).
cat >"$stubs/comm" <<'STUB'
#!/usr/bin/env bash
[ -z "${BREAK_COMM:-}" ] || exit 2
exec "$REAL_COMM" "$@"
STUB
cat >"$stubs/awk" <<'STUB'
#!/usr/bin/env bash
[ -z "${BREAK_AWK:-}" ] || exit 2
exec "$REAL_AWK" "$@"
STUB
cat >"$stubs/sort" <<'STUB'
#!/usr/bin/env bash
[ -z "${BREAK_SORT:-}" ] || exit 2
exec "$REAL_SORT" "$@"
STUB
cat >"$stubs/grep" <<'STUB'
#!/usr/bin/env bash
if [ -n "${BREAK_GREP:-}" ] && [ "${1:-}" = "-vxFf" ]; then exit 2; fi
exec "$REAL_GREP" "$@"
STUB
cat >"$stubs/xargs" <<'STUB'
#!/usr/bin/env bash
[ -z "${BREAK_XARGS:-}" ] || exit 123
if [ -n "${BREAK_XARGS_SILENT:-}" ]; then cat >/dev/null; exit 0; fi
exec "$REAL_XARGS" "$@"
STUB

chmod +x "$stubs"/*
ln -sf "$stubs/attic" "$fix/attic-pkg/bin/attic"

passed=0
failed=0
ok() {
  passed=$((passed + 1))
  echo "  ✅ $1"
}
bad() {
  failed=$((failed + 1))
  echo "  ❌ $1"
}
expect_rc() { # name want got
  if [ "$2" = "$3" ]; then ok "$1 (exit $3)"; else bad "$1: wanted exit $2, got $3"; fi
}
expect_has() { # name needle haystack
  if grep -qF -- "$2" <<<"$3"; then ok "$1"; else
    bad "$1: output lacks '$2'"
    # shellcheck disable=SC2001 # a per-line prefix is clearer with sed
    echo "$3" | sed 's/^/      | /'
  fi
}
expect_lacks() {
  if grep -qF -- "$2" <<<"$3"; then bad "$1: output has '$2'"; else ok "$1"; fi
}

reset() {
  rm -f "$fix"/http-* "$fix"/truncated-* "$fix"/noref-* "$fix"/refs-* "$fix"/nar-* "$fix"/obj-* "$fix"/wrongpath-* "$fix"/curlrc-* "$fix/problems" "$fix/attic.log" "$fix/nix.log"
  rm -rf "$tmp/home/.config" "$tmp/out"
  unset HTTP_ALL ATTIC_INFO_RC ATTIC_PUSH_RC ATTIC_LOGIN_RC ATTIC_TOKEN NIX_BUILD_RC NIX_PATHINFO_RC
  printf 'tool-a\tout\t%s\ntool-b\tout\t%s\ntool-c\tout\t%s' "$P_A" "$P_B" "$P_C" >"$fix/outputs.tsv"
  printf '%s\n%s\n%s\n%s\n%s\n' "$P_A" "$P_B" "$P_C" "$P_D" "$P_X" >"$fix/paths.txt"
  printf '%s\n%s\n%s\n' "$P_A" "$P_B" "$P_C" >"$fix/store.txt"
  printf '%s\n%s\n%s\n' "$P_A" "$P_B" "$P_D" >"$fix/closure.txt"
  echo 200 >"$fix/http-up-$H_D" # glibc: cache.nixos.org has it
  echo 200 >"$fix/http-up-$H_C" # tool-c is public
  printf 'main\ttool-a\tout\t%s\nmain\ttool-b\tout\t%s\nmain\ttool-c\tout\t%s\n' "$P_A" "$P_B" "$P_C" >"$fix/roots.tsv"
  echo 3 >"$fix/expected-count"
  unset BREAK_AWK BREAK_COMM BREAK_SORT BREAK_GREP BREAK_XARGS BREAK_XARGS_SILENT
  echo "$fix/attic-pkg/bin/attic" >"$fix/attic-bin"
}
# Both of ours served by the direct endpoint, each pointing at the public glibc.
served() {
  echo 200 >"$fix/http-direct-$H_A"
  echo 200 >"$fix/http-direct-$H_B"
  echo "${H_D}-glibc-2.42" >"$fix/refs-$H_A"
}
push() { ATTIC_TOKEN=canary-token scripts/ci/cache-push.sh primordial:primordial "$fix/roots.tsv" 2>&1; }

cd "$repo" || exit 1

echo "cache-audit.sh"
reset
echo 200 >"$fix/http-pull-$H_A"
out=$(scripts/ci/cache-audit.sh 2>&1)
rc=$?
expect_rc "planted fault: B is in no cache" 1 "$rc"
expect_has "names the missing output" "MISS	tool-b	out	$P_B" "$out"
expect_has "counts hit, upstream, missing" "1 in cache, 1 upstream, 1 missing, 0 unknown" "$out"
expect_has "an upstream hit is not a miss" "UPSTREAM	tool-c" "$out"

reset
echo 200 >"$fix/http-pull-$H_A"
echo 200 >"$fix/http-pull-$H_B"
out=$(scripts/ci/cache-audit.sh --quiet 2>&1)
rc=$?
expect_rc "everything cached" 0 "$rc"
expect_lacks "quiet prints no hit rows" "HIT	" "$out"

reset
out=$(env HTTP_ALL=503 scripts/ci/cache-audit.sh 2>&1)
rc=$?
expect_rc "planted fault: cache outage is not 'clean'" 2 "$rc"
expect_has "an outage reads UNKNOWN, never MISS" "3 unknown" "$out"
expect_lacks "an outage is never reported as missing" "MISS	" "$out"

reset
echo 200 >"$fix/http-pull-$H_A"
echo 200 >"$fix/http-pull-$H_B"
echo 18 >"$fix/curlrc-pull-$H_A"
out=$(scripts/ci/cache-audit.sh 2>&1)
rc=$?
expect_rc "planted fault: curl dies after a 200 header (not a HIT)" 2 "$rc"
expect_has "it reads UNKNOWN" "UNKNOWN	tool-a" "$out"

reset
: >"$fix/outputs.tsv"
out=$(scripts/ci/cache-audit.sh 2>&1)
rc=$?
expect_rc "planted fault: a flake with no outputs is not clean" 1 "$rc"

echo "cache-audit.sh --closure"
reset
served
out=$(scripts/ci/cache-audit.sh --closure --base "$CACHE_DIRECT_URL" 2>&1)
rc=$?
expect_rc "outputs and their closures confirmed" 0 "$rc"

reset
served
echo "${H_D}-glibc-2.42 ${H_X}-private-dep-1.0" >"$fix/refs-$H_A"
out=$(scripts/ci/cache-audit.sh --closure --base "$CACHE_DIRECT_URL" 2>&1)
rc=$?
expect_rc "planted fault: root served, a runtime dependency absent everywhere" 1 "$rc"
expect_has "the root is reported missing" "MISS	tool-a" "$out"
expect_has "the absent dependency is named" "$P_X" "$out"

reset
echo 200 >"$fix/http-pull-$H_A"
echo 200 >"$fix/http-pull-$H_B"
out=$(scripts/ci/cache-audit.sh --closure 2>&1)
rc=$?
expect_rc "planted fault: the edge says 200, the origin has nothing" 1 "$rc"
expect_has "the origin's answer wins" "MISS	tool-a" "$out"

reset
served
echo 18 >"$fix/curlrc-direct-$H_A"
out=$(scripts/ci/cache-audit.sh --closure --base "$CACHE_DIRECT_URL" 2>&1)
rc=$?
expect_rc "planted fault: curl dies after the origin's 200 header" 2 "$rc"
expect_has "it reads UNKNOWN" "UNKNOWN	tool-a" "$out"

reset
served
echo 404 >"$fix/nar-$H_B"
out=$(scripts/ci/cache-audit.sh --closure --base "$CACHE_DIRECT_URL" 2>&1)
rc=$?
expect_rc "planted fault: a narinfo whose NAR file is gone" 1 "$rc"
expect_has "it reads MISS" "MISS	tool-b" "$out"

reset
served
touch "$fix/wrongpath-$H_A"
out=$(scripts/ci/cache-audit.sh --closure --base "$CACHE_DIRECT_URL" 2>&1)
rc=$?
expect_rc "planted fault: a 200 that is not a narinfo for this path" 2 "$rc"
expect_has "it reads UNKNOWN" "UNKNOWN	tool-a" "$out"

echo "cache-build.sh (no token)"
reset
out=$(env -u ATTIC_TOKEN scripts/ci/cache-build.sh "$tmp/out" 2>&1)
rc=$?
expect_rc "plans without any token" 0 "$rc"
expect_has "writes a root per output" "main	tool-b	out	$P_B" "$(cat "$tmp/out/roots.tsv")"
expect_has "pins the attic client from the lockfile" "$fix/attic-pkg/bin/attic" "$(cat "$tmp/out/attic-bin")"
if grep -q "ATTIC_TOKEN\|attic login" scripts/ci/cache-build.sh scripts/ci/cache-heal.sh; then bad "the planning scripts mention the token"; else ok "the planning scripts never touch the token"; fi

reset
grep -vxF "$P_B" "$fix/store.txt" >"$fix/store.new"
mv "$fix/store.new" "$fix/store.txt"
out=$(scripts/ci/cache-build.sh "$tmp/out" 2>&1)
rc=$?
expect_rc "planted fault: the build leaves an expected output out of the store" 1 "$rc"
expect_has "names it" "$P_B" "$out"

reset
: >"$fix/store.txt"
out=$(scripts/ci/cache-build.sh "$tmp/out" 2>&1)
rc=$?
expect_rc "planted fault: a successful build with zero outputs" 1 "$rc"

reset
out=$(env NIX_BUILD_RC=1 scripts/ci/cache-build.sh "$tmp/out" 2>&1)
rc=$?
expect_rc "planted fault: a package does not build" 1 "$rc"

reset
: >"$fix/outputs.tsv"
out=$(scripts/ci/cache-build.sh "$tmp/out" 2>&1)
rc=$?
expect_rc "planted fault: nothing to build" 1 "$rc"

echo "cache-push.sh"
reset
served
out=$(push)
rc=$?
expect_rc "push and verify succeed" 0 "$rc"
expect_has "reports the confirmed count" "All 3 outputs and their whole closures are served" "$out"
log=$(cat "$fix/attic.log")
expect_has "pushes path by path, no closure" "attic push --stdin --no-closure primordial:primordial" "$log"
expect_has "pushes our tool A" "stdin: $P_A" "$log"
expect_has "pushes our tool B" "stdin: $P_B" "$log"
expect_lacks "planted fault: a public nixpkgs path is not uploaded" "$P_D" "$log"
expect_has "says what it skipped" "1 already on cache.nixos.org" "$out"
if [ -e "$tmp/home/.config/attic/config.toml" ]; then bad "the login is still on disk after a good push"; else ok "the login is removed after a good push"; fi

reset
served
out=$(scripts/ci/cache-push.sh primordial:primordial "$fix/roots.tsv" 2>&1)
rc=$?
expect_rc "planted fault: no token" 1 "$rc"
expect_has "says why" "ATTIC_TOKEN is not set" "$out"
expect_has "is a CI error annotation" "::error title=Attic push failed" "$out"

reset
served
out=$(env ATTIC_LOGIN_RC=1 ATTIC_TOKEN=x scripts/ci/cache-push.sh primordial:primordial "$fix/roots.tsv" 2>&1)
rc=$?
expect_rc "planted fault: the login is refused" 1 "$rc"
expect_has "says so" "login" "$out"

reset
served
out=$(env ATTIC_INFO_RC=1 ATTIC_TOKEN=x scripts/ci/cache-push.sh primordial:primordial "$fix/roots.tsv" 2>&1)
rc=$?
expect_rc "planted fault: logged in but the cache is not accessible" 1 "$rc"
expect_has "says why" "not accessible" "$out"
if [ -e "$tmp/home/.config/attic/config.toml" ]; then bad "the login is still on disk after a failed run"; else ok "the login is removed after a failed run"; fi

reset
served
out=$(env ATTIC_PUSH_RC=1 ATTIC_TOKEN=x scripts/ci/cache-push.sh primordial:primordial "$fix/roots.tsv" 2>&1)
rc=$?
expect_rc "planted fault: every push fails" 1 "$rc"
expect_has "gives up after three tries" "failed 3 times" "$out"
expect_has "tried three times" "3" "$(grep -c '^attic push' "$fix/attic.log")"
if [ -e "$tmp/home/.config/attic/config.toml" ]; then bad "the login is still on disk after a failed push"; else ok "the login is removed after a failed push"; fi

reset
out=$(push)
rc=$?
expect_rc "planted fault: push exits 0 but the origin does not serve the paths" 1 "$rc"
expect_has "names the unserved path" "$P_A" "$out"

reset
served
echo "${H_D}-glibc-2.42 ${H_X}-private-dep-1.0" >"$fix/refs-$H_A"
out=$(push)
rc=$?
expect_rc "planted fault: a runtime dependency was not uploaded" 1 "$rc"
expect_has "names the dependency" "$P_X" "$out"
expect_lacks "never says everything is served" "whole closures are served" "$out"

reset
served
out=$(env NIX_PATHINFO_RC=1 ATTIC_TOKEN=x scripts/ci/cache-push.sh primordial:primordial "$fix/roots.tsv" 2>&1)
rc=$?
expect_rc "planted fault: nix path-info -r fails (errexit is off inside if)" 1 "$rc"
expect_has "says what failed" "path-info" "$out"
expect_lacks "nothing was pushed on an empty closure" "attic push" "$(cat "$fix/attic.log" 2>/dev/null)"

reset
served
echo 18 >"$fix/curlrc-direct-$H_B"
out=$(push)
rc=$?
expect_rc "planted fault: curl dies after the origin's 200 header" 1 "$rc"
expect_has "it is UNKNOWN, not served" "UNKNOWN" "$out"

reset
echo 200 >"$fix/http-pull-$H_A"
echo 200 >"$fix/http-pull-$H_B"
out=$(push)
rc=$?
expect_rc "planted fault: the edge says 200 while the origin says 404" 1 "$rc"

reset
served
echo 404 >"$fix/nar-$H_A"
out=$(push)
rc=$?
expect_rc "planted fault: the narinfo is served but its NAR file is gone" 1 "$rc"

reset
served
: >"$fix/roots.tsv"
out=$(push)
rc=$?
expect_rc "planted fault: an empty roots file is not 'nothing missing'" 1 "$rc"

reset
served
echo "a ref was refused" >"$fix/problems"
out=$(push)
rc=$?
expect_rc "planted fault: the plan reported problems" 1 "$rc"
expect_has "says so" "a ref was refused" "$out"

echo "closure_check fails closed"
cc() { # run closure_check the way the scripts do: under if, where set -e is off
  bash -c 'source scripts/ci/cache-lib.sh; if out=$(closure_check "$@"); then echo "green"; else echo "red:$?"; fi' _ "$@" 2>&1
}
reset
served
out=$(cc "$P_A" "$P_B")
expect_has "a confirmed closure is green" "green" "$out"
for broken in BREAK_AWK BREAK_COMM BREAK_SORT BREAK_GREP BREAK_XARGS BREAK_XARGS_SILENT; do
  # shellcheck disable=SC2016 # the script is for the child bash
  out=$(env "$broken=1" bash -c 'source scripts/ci/cache-lib.sh; if o=$(closure_check "$@"); then echo "green"; else echo "red:$?"; fi' _ "$P_A" "$P_B" 2>&1)
  expect_has "planted fault: $broken inside the checker is red, not green" "red:2" "$out"
done
out=$(cc "")
expect_has "planted fault: an empty path is red" "red:2" "$out"
out=$(cc)
expect_has "planted fault: nothing to check is red" "red:1" "$out"
reset
out=$(cc "$P_A" "$P_B")
expect_has "planted fault: roots absent from the origin are red" "red:1" "$out"

echo "cache-push.sh: the roots list"
reset
served
rm -f "$fix/expected-count"
out=$(push)
rc=$?
expect_rc "planted fault: no expected-count" 1 "$rc"
reset
served
echo 0 >"$fix/expected-count"
out=$(push)
rc=$?
expect_rc "planted fault: zero expected outputs" 1 "$rc"
reset
served
echo 4 >"$fix/expected-count"
out=$(push)
rc=$?
expect_rc "planted fault: fewer rows than evaluation expected" 1 "$rc"
expect_has "says the counts" "has 3 rows but evaluation expected 4" "$out"
reset
served
printf 'main\ttool-a\tout\t%s\nmain\ttool-b\tout\t%s' "$P_A" "$P_B" >"$fix/roots.tsv"
echo 2 >"$fix/expected-count"
rm -f "$fix/http-direct-$H_B"
out=$(push)
rc=$?
expect_rc "planted fault: the last row has no newline and is not served (it must still be read)" 1 "$rc"
expect_has "the unread row is named" "$P_B" "$out"
reset
served
printf 'main\ttool-a\tout\t%s\nmain\ttool-b\tout\t%s' "$P_A" "$P_B" >"$fix/roots.tsv"
echo 2 >"$fix/expected-count"
out=$(push)
rc=$?
expect_rc "a last row without a newline is read and confirmed" 0 "$rc"
reset
served
printf 'main\ttool-a\tout\tnot-a-store-path\nmain\ttool-b\tout\t%s\nmain\ttool-c\tout\t%s\n' "$P_B" "$P_C" >"$fix/roots.tsv"
out=$(push)
rc=$?
expect_rc "planted fault: a malformed row" 1 "$rc"

echo "closure_check: the References line"
reset
served
touch "$fix/noref-$H_B"
out=$(cc "$P_B")
expect_has "a complete narinfo with no References line is a leaf (attic leaves the line out): green" "green" "$out"
reset
served
touch "$fix/truncated-$H_B"
out=$(cc "$P_B")
expect_has "planted fault: a narinfo cut short (no References, NarSize or Sig) is not confirmed" "red:2" "$out"
reset
served
echo "not-a-store-basename" >"$fix/refs-$H_B"
out=$(cc "$P_B")
expect_has "planted fault: a References token that is not a store path is not confirmed" "red:2" "$out"

echo "closure_check: a 307 is proven by the object behind it"
reset
served
echo 404 >"$fix/obj-$H_B"
out=$(cc "$P_B")
expect_has "planted fault: 307 to a storage object that is gone is MISS, not a hit" "red:1" "$out"
reset
served
echo 500 >"$fix/obj-$H_B"
out=$(cc "$P_B")
expect_has "planted fault: the storage object cannot be told (500) is UNKNOWN" "red:2" "$out"
reset
served
echo 206 >"$fix/obj-$H_B"
out=$(cc "$P_B")
expect_has "a 307 whose object answers a ranged GET is a hit" "green" "$out"

echo "cache-push.sh: processed equals expected"
reset
served
out=$(SHRINK_ROOTS=1 push)
rc=$?
expect_rc "planted fault: the list shrinks after the count was checked" 1 "$rc"
expect_has "it says verified 2 of 3" "verified 2 outputs but evaluation expected 3" "$out"

echo "cache-heal.sh (no token)"
repo2="$tmp/repo2"
git init -q "$repo2"
git -C "$repo2" -c user.name=t -c user.email=t@t commit -q --allow-empty -m init
git -C "$repo2" tag v1.0.0
heal() { (cd "$repo2" && env -u ATTIC_TOKEN "$repo/scripts/ci/cache-heal.sh" "$tmp/out" "$@" 2>&1); }

reset
for ref in main HEAD "v1;touch $tmp/pwned" "v999.0.0" "../v1.0.0"; do
  out=$(heal "$ref")
  rc=$?
  expect_rc "'$ref' is planned without failing the job" 0 "$rc"
  expect_has "refuses '$ref' (not a release tag)" "not a release tag" "$out"
  expect_has "'$ref' is recorded as a problem" "not a release tag" "$(cat "$tmp/out/problems")"
  if grep -q "$ref" "$tmp/out/roots.tsv"; then bad "'$ref' reached the roots"; else ok "'$ref' never reached the roots"; fi
done
if [ -e "$tmp/pwned" ]; then bad "a ref reached a shell"; else ok "no ref reached a shell"; fi

reset
served
echo 200 >"$fix/http-direct-$H_C"
out=$(heal v1.0.0)
rc=$?
expect_rc "a fully confirmed release is planned" 0 "$rc"
expect_lacks "nothing is built for it" "build --no-link " "$(grep 'v1.0.0#' "$fix/nix.log")"
expect_has "its roots are recorded under the tag" "v1.0.0	tool-a	out	$P_A" "$(cat "$tmp/out/roots.tsv")"
expect_has "it records how many outputs evaluation expected" "3" "$(cat "$tmp/out/expected-count")"
if [ -e "$tmp/out/problems" ]; then bad "problems on a clean plan"; else ok "no problems on a clean plan"; fi

reset
echo 200 >"$fix/http-direct-$H_A"
out=$(heal v1.0.0)
expect_has "planted fault: a missing output (B absent from the origin) is built" 'tool-b"^out' "$(cat "$fix/nix.log")"

reset
echo 200 >"$fix/http-pull-$H_A"
echo 200 >"$fix/http-pull-$H_B"
echo 200 >"$fix/http-pull-$H_C"
out=$(heal v1.0.0)
expect_has "planted fault: stale edge says 200, origin 404: it is built, not 'complete'" 'tool-a"^out' "$(cat "$fix/nix.log")"

reset
out=$(env NIX_BUILD_RC=1 bash -c "cd '$repo2' && '$repo/scripts/ci/cache-heal.sh' '$tmp/out' v1.0.0" 2>&1)
rc=$?
expect_rc "a build failure does not stop the plan" 0 "$rc"
expect_has "it is a recorded problem" "did not build" "$(cat "$tmp/out/problems")"

reset
out=$(env HTTP_ALL=503 bash -c "cd '$repo2' && '$repo/scripts/ci/cache-heal.sh' '$tmp/out' v1.0.0" 2>&1)
expect_has "planted fault: an outage is not 'build blind'" "not building blind" "$out"
expect_lacks "nothing was built during the outage" "tool-" "$(grep '^build' "$fix/nix.log")"

echo "workflows: where the token may be"
# The push token may appear ONLY as the env of a step named "Push to Attic", and never as a
# setup-nix input: builds, smoke tests and old-release code never run with it.
token_only_in_push_step() { # file
  awk '
    /^ *- name:/ { name = $0 }
    /^ *- uses:/ { name = $0 }
    /secrets\.ATTIC_TOKEN|attic-token/ { if (name !~ /Push to Attic/) { print FILENAME ": " $0; bad = 1 } }
    END { exit bad }
  ' "$1"
}
out=$(token_only_in_push_step .github/workflows/ci.yaml)
rc=$?
expect_rc "ci.yaml: the token appears only in the push step" 0 "$rc"
if [ -e .github/workflows/cache-backfill.yaml ]; then bad "the old-release backfill workflow is back"; else ok "there is no old-release backfill (old code never sits next to the token)"; fi
sed 's/^\(          namespacelabs: .false.\)$/\1\n          attic-token: ${{ secrets.ATTIC_TOKEN }}/' .github/workflows/ci.yaml >"$tmp/ci-mut.yaml"
out=$(token_only_in_push_step "$tmp/ci-mut.yaml")
rc=$?
expect_rc "planted fault: a token handed to setup-nix is caught" 1 "$rc"
wf=.github/workflows/ci.yaml
steps=$(grep -c 'name: Push to Attic' "$wf")
timed=$(awk '/- name:/ { f = ($0 ~ /Push to Attic/) } f && /timeout-minutes:/ { n++; f = 0 } END { print n + 0 }' "$wf")
logout=$(grep -c 'name: Remove the Attic login' "$wf")
if [ "$steps" = "$timed" ] && [ "$steps" = "$logout" ] && [ "$steps" -gt 0 ]; then ok "$wf: every push step has a time limit and a login removal"; else bad "$wf: push steps $steps, with a time limit $timed, with a login removal $logout"; fi
if grep -q "needs.release.outputs.cut == 'true'" .github/workflows/ci.yaml; then ok "cache-release runs only when a release was cut"; else bad "cache-release does not check that a release was cut"; fi
if grep -q "head -n 1" .github/workflows/ci.yaml; then bad "a release tag is picked as the highest tag"; else ok "the release tag is the one this run created, not the highest"; fi

echo "workflows: who waits for whom"
job_needs() { # file job -> the jobs it needs, space separated
  awk -v j="$2" '
    /^  [a-z0-9-]+:$/ { in_job = ($1 == j ":"); in_needs = 0 }
    in_job && /^    needs:$/ { in_needs = 1; next }
    in_job && in_needs && /^      - / { printf "%s ", $2; next }
    { in_needs = 0 }
  ' "$1"
}
mac_waits() { [[ " $(job_needs "$1" cache-release-macos)" == *" build-macos "* ]]; }
if mac_waits "$wf"; then ok "the macOS release cache starts after the macOS build"; else bad "the macOS release cache does not wait for build-macos: both compile everything"; fi
grep -v '^      - build-macos$' "$wf" >"$tmp/ci-mut.yaml"
if mac_waits "$tmp/ci-mut.yaml"; then bad "planted fault: a macOS release cache that does not wait is not caught"; else ok "planted fault: a macOS release cache that does not wait is caught"; fi
mac_if() { awk '/^  [a-z0-9-]+:$/ { j = $1 } j == "cache-release-macos:" && /^    if:/' "$1"; }
if [[ "$(mac_if "$wf")" == *"!cancelled()"* && "$(mac_if "$wf")" != *"always()"* ]]; then ok "a cancelled run does not start the macOS release cache"; else bad "the macOS release cache can start in a cancelled run: $(mac_if "$wf")"; fi
if [[ "$(mac_if "$wf")" == *"needs.release.outputs.cut == 'true'"* && "$(mac_if "$wf")" != *build-macos* ]]; then ok "a failed macOS build does not skip the macOS release cache"; else bad "the macOS release cache looks at the result of build-macos: $(mac_if "$wf")"; fi
for job in release cache-release; do
  needs=$(job_needs "$wf" "$job")
  if [ -n "$needs" ] && [[ " $needs" != *" build-macos "* ]]; then ok "$job does not wait for macOS"; else bad "$job needs: '$needs'"; fi
done

echo "count_miss (zero matches must not end a set -e script)"
out=$(bash -c 'set -e; source scripts/ci/cache-lib.sh; n=$(printf "UNKNOWN\tx\n" | count_miss); echo "after:$n"' 2>&1)
rc=$?
expect_rc "zero MISS rows are a count, not a failure" 0 "$rc"
expect_has "the script goes on and reads 0" "after:0" "$out"
out=$(bash -c 'source scripts/ci/cache-lib.sh; printf "MISS\ta\nHIT\tb\nMISS\tc\n" | count_miss' 2>&1)
expect_has "counts the MISS rows" "2" "$out"

echo "packages.sh guard"
# shellcheck disable=SC1091
source scripts/ci/packages.sh
{ printf '%s\n' "${REGISTRY_CACHE_PACKAGES[@]}"; } >"$fix/attrs.txt"
out=$(assert_package_lists_complete x86_64-linux 2>&1)
rc=$?
expect_rc "every listed package is exported" 0 "$rc"

{
  printf '%s\n' "${REGISTRY_CACHE_PACKAGES[@]}"
  echo brand-new-tool
} >"$fix/attrs.txt"
out=$(assert_package_lists_complete x86_64-linux 2>&1)
rc=$?
expect_rc "planted fault: an exported package nobody listed" 1 "$rc"
expect_has "names it" "brand-new-tool" "$out"

printf '%s\n' "${REGISTRY_CACHE_PACKAGES[@]:1}" >"$fix/attrs.txt"
out=$(assert_package_lists_complete x86_64-linux 2>&1)
rc=$?
expect_rc "planted fault: a listed package the flake dropped" 1 "$rc"
expect_has "names it" "${REGISTRY_CACHE_PACKAGES[0]}" "$out"

echo
echo "${passed} passed, ${failed} failed"
[ "$failed" -eq 0 ]
