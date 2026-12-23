#!/usr/bin/env bash
# Build every registry package and write down what is to be published. NO TOKEN here.
#
#   cache-build.sh <out-dir>
#
# Writes <out-dir>/roots.tsv (label<TAB>package<TAB>output<TAB>store-path, one row per output a
# consumer realises) and <out-dir>/attic-bin (the attic client this repo's own lockfile pins).
# cache-push.sh publishes and verifies exactly those rows, in a later step that alone gets the
# token. Building, smoke-testing and evaluating code never runs with a push credential.
#
# The expected outputs come from EVALUATION, not from what `nix build` happened to print: a build
# that yields no outputs is an error here, not an empty list that later reads as green.
set -eou pipefail

out="${1:-}"
if [ -z "$out" ]; then
  echo "Usage: $0 <out-dir>"
  exit 64
fi

here="$(dirname "$0")"
# The list nix-build.sh builds and smoke-tests, plus the packages it only builds; see packages.sh.
# shellcheck disable=SC1091 # read at run time, not followed by the hook
source "$here/packages.sh"
# shellcheck disable=SC1091 # read at run time, not followed by the hook
source "$here/cache-lib.sh"

fail() {
  ci_error "Cache build failed" "$1"
  {
    echo "### ❌ Nothing to publish: $1"
  } | ci_summary
  exit 1
}

mkdir -p "$out"
: >"$out/roots.tsv"
rm -f "$out/expected-count"

system=$(current_system)
rows=$(cache_outputs . "$system") || fail "could not evaluate .#packages.${system}"
[ -n "$rows" ] || fail ".#packages.${system} has no outputs"

echo "🔨 Resolving every output of ${#REGISTRY_CACHE_PACKAGES[@]} registry packages"
installables=()
while IFS=$'\t' read -r pkg o _path; do
  installables+=(".#packages.${system}.\"${pkg}\"^${o}")
done <<<"$rows"
nix build --no-link "${installables[@]}" || fail "nix build failed"

# Every expected output must now be in the store; one that is not means the build produced less
# than the evaluation promised.
paths=$(printf '%s\n' "$rows" | cut -f3)
missing=""
while IFS= read -r p; do
  nix path-info "$p" >/dev/null 2>&1 || missing+="$p"$'\n'
done <<<"$paths"
[ -z "$missing" ] || fail "built, but these expected outputs are not in the store:"$'\n'"$missing"

printf '%s\n' "$rows" | awk -F'\t' '{ print "main\t" $1 "\t" $2 "\t" $3 }' >"$out/roots.tsv"
printf '%s\n' "$rows" | awk 'NF { n++ } END { print n + 0 }' >"$out/expected-count"

# The client that will publish: the one this repository's lockfile pins, not a mutable nixpkgs.
if attic_path=$(nix build --no-link --print-out-paths ".#packages.${system}.attic^out") && [ -x "$attic_path/bin/attic" ]; then
  printf '%s\n' "$attic_path/bin/attic" >"$out/attic-bin"
fi
echo "✅ ${#installables[@]} outputs built and ready to publish (see $out/roots.tsv)"
