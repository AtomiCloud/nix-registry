#!/usr/bin/env bash
# Tests for the cache scripts (cache-audit.sh, cache-build.sh, cache-heal.sh, packages.sh's guard).
#
# They run against stub `nix`, `curl` and `attic` on PATH, so they need no network, no token and
# no store; they take a couple of seconds. Each PLANTED FAULT must be caught: a missing output, a
# cache outage, a failed login, a failed push, a push the cache does not serve, a package nobody
# listed, a ref that is not a release tag. A run that lets one through fails the test.
set -uo pipefail

repo="$(cd "$(dirname "$0")/../../.." && pwd)"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
fix="$tmp/fix"
stubs="$tmp/bin"
mkdir -p "$fix" "$stubs"

export PATH="$stubs:$PATH"
export FIX="$fix"
export CACHE_RETRY_SLEEP=0 CACHE_PUSH_BACKOFF=0

# The store paths the stub flake "exports". Hash = the first 32 characters after /nix/store/.
H_A=aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa
H_B=bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb
H_C=cccccccccccccccccccccccccccccccc
P_A="/nix/store/${H_A}-tool-a-1.0"
P_B="/nix/store/${H_B}-tool-b-1.0"
P_C="/nix/store/${H_C}-tool-c-1.0"
H_D=dddddddddddddddddddddddddddddddd
P_D="/nix/store/${H_D}-glibc-2.42"

cat >"$stubs/nix" <<'STUB'
#!/usr/bin/env bash
case "$*" in
  *currentSystem*) printf 'x86_64-linux'; exit 0 ;;
  *"eval --raw"*outPath*) cat "$FIX/outputs.tsv"; exit 0 ;;
  *"eval --raw"*attrNames*) cat "$FIX/attrs.txt"; exit 0 ;;
  *"path-info -r"*) cat "$FIX/closure.txt"; exit 0 ;;
  *"build --no-link --print-out-paths"*) cat "$FIX/built.txt"; exit "${NIX_BUILD_RC:-0}" ;;
esac
echo "stub nix: unexpected: $*" >&2
exit 99
STUB
cat >"$stubs/curl" <<'STUB'
#!/usr/bin/env bash
url="${*: -1}"
hash="${url##*/}"; hash="${hash%.narinfo}"
case "$url" in
  *attic-direct*) kind=direct ;;
  *attic.primordial*) kind=pull ;;
  *cache.nixos.org*) kind=up ;;
  *) kind=other ;;
esac
if [ -n "${HTTP_ALL:-}" ]; then echo "$HTTP_ALL"; exit 0; fi
if [ -f "$FIX/http-$kind-$hash" ]; then cat "$FIX/http-$kind-$hash"; else echo 404; fi
STUB
cat >"$stubs/attic" <<'STUB'
#!/usr/bin/env bash
if [ "$1 $2" = "cache info" ]; then exit "${ATTIC_INFO_RC:-0}"; fi
if [ "$1" = push ]; then
  echo "attic $*" >>"$FIX/attic.log"
  case " $* " in *" --stdin "*) sed "s/^/stdin: /" >>"$FIX/attic.log" ;; esac
  exit "${ATTIC_PUSH_RC:-0}"
fi
exit 0
STUB
chmod +x "$stubs"/*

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
  rm -f "$fix"/http-* "$fix/attic.log"
  unset HTTP_ALL ATTIC_INFO_RC ATTIC_PUSH_RC NIX_BUILD_RC
  printf 'tool-a\tout\t%s\ntool-b\tout\t%s\ntool-c\tout\t%s' "$P_A" "$P_B" "$P_C" >"$fix/outputs.tsv"
  printf '%s\n%s\n' "$P_A" "$P_B" >"$fix/built.txt"
  printf '%s\n%s\n%s\n' "$P_A" "$P_B" "$P_D" >"$fix/closure.txt"
  echo 200 >"$fix/http-up-$H_D" # glibc: cache.nixos.org has it
}

cd "$repo" || exit 1

echo "cache-audit.sh"
reset
echo 200 >"$fix/http-pull-$H_A"
echo 200 >"$fix/http-up-$H_C" # only cache.nixos.org has C
out=$(scripts/ci/cache-audit.sh 2>&1)
rc=$?
expect_rc "planted fault: B is in no cache" 1 "$rc"
expect_has "names the missing output" "MISS	tool-b	out	$P_B" "$out"
expect_has "counts hit, upstream, missing" "1 in cache, 1 upstream, 1 missing, 0 unknown" "$out"
expect_has "an upstream hit is not a miss" "UPSTREAM	tool-c" "$out"

reset
echo 200 >"$fix/http-pull-$H_A"
echo 200 >"$fix/http-pull-$H_B"
echo 200 >"$fix/http-pull-$H_C"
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

echo "cache-build.sh"
reset
for h in $H_A $H_B; do echo 200 >"$fix/http-direct-$h"; done
out=$(scripts/ci/cache-build.sh primordial:primordial 2>&1)
rc=$?
expect_rc "push and verify succeed" 0 "$rc"
expect_has "reports the verified count" "pushed and verified" "$out"
log=$(cat "$fix/attic.log")
expect_has "pushes path by path, no closure" "attic push --stdin --no-closure primordial:primordial" "$log"
expect_has "pushes our tool A" "stdin: $P_A" "$log"
expect_has "pushes our tool B" "stdin: $P_B" "$log"
expect_lacks "planted fault: a public nixpkgs path is not uploaded" "$P_D" "$log"
expect_has "says what it skipped" "1 already on cache.nixos.org" "$out"

reset
out=$(env ATTIC_INFO_RC=1 scripts/ci/cache-build.sh primordial:primordial 2>&1)
rc=$?
expect_rc "planted fault: not logged in (missing token)" 1 "$rc"
expect_has "says why" "not logged in" "$out"
expect_has "is a CI error annotation" "::error title=Attic push failed" "$out"

reset
out=$(env ATTIC_PUSH_RC=1 scripts/ci/cache-build.sh primordial:primordial 2>&1)
rc=$?
expect_rc "planted fault: every push fails" 1 "$rc"
expect_has "gives up after three tries" "failed 3 times" "$out"
expect_has "tried three times" "3" "$(grep -c '^attic push' "$fix/attic.log")"

reset
out=$(scripts/ci/cache-build.sh primordial:primordial 2>&1)
rc=$?
expect_rc "planted fault: push exits 0 but the cache does not serve the paths" 1 "$rc"
expect_has "names the unserved path" "$P_A" "$out"

reset
echo 200 >"$fix/http-direct-$H_A"
echo 200 >"$fix/http-direct-$H_B"
out=$(env NIX_BUILD_RC=1 scripts/ci/cache-build.sh primordial:primordial 2>&1)
rc=$?
expect_rc "planted fault: a package does not build" 1 "$rc"

echo "cache-heal.sh"
reset
for ref in main HEAD "v1;touch $tmp/pwned" "v999.0.0" "../v1.0.0"; do
  out=$(scripts/ci/cache-heal.sh primordial:primordial "$ref" 2>&1)
  rc=$?
  expect_rc "refuses '$ref' (not a release tag)" 1 "$rc"
  expect_has "refuses '$ref' before building anything" "not a release tag" "$out"
  if [ -e "$fix/attic.log" ]; then bad "'$ref' reached a push"; else ok "'$ref' never reached a push"; fi
done
expect_has "says only release tags are built with a token" "only release tags" "$out"
if [ -e "$tmp/pwned" ]; then bad "a ref reached a shell"; else ok "no ref reached a shell"; fi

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
