#!/usr/bin/env bash
# Plan the repair of the cache for the registry RELEASE this CI run just cut: check every output and
# its whole runtime closure at the direct endpoint, and build what is missing. NO TOKEN here.
#
#   cache-heal.sh <out-dir> <ref>...        ref = a release tag, e.g. v6.9.0
#
# It writes <out-dir>/roots.tsv (every output of every release: label<TAB>package<TAB>output<TAB>
# path) and <out-dir>/attic-bin, like cache-build.sh. cache-push.sh then publishes and verifies
# them in a step that alone gets the token. The release code is evaluated and BUILT HERE, so it
# never runs with a push credential in its environment.
#
# A release commit is `[skip ci]`, so it is never built on its own; this proves the new release is
# cached. Old releases are NOT backfilled: running old code next to a push credential is a risk
# not worth taking, and templates are moving to current pins. Run per system on a native runner:
# building another system's packages needs that system.
#
# Safe to rerun: a release whose outputs and closures are all confirmed costs one evaluation and a
# few hundred small HTTP requests, and builds nothing.
#
# Trust: refs must be release tags of this repository (vN, vN.M or vN.M.K). A branch name or a
# SHA is refused. The workflow passes the tag the release job itself created. The token is kept out
# of this step anyway; the push step then publishes only what is in the store.
#
# Exit: 0 always (64 on bad usage). A refused ref, an evaluation or a build that failed is an error
# annotation and a line in <out-dir>/problems; cache-push.sh then publishes what there is and stays
# red. Failing here instead would skip the push step and lose the healthy releases with it.
set -euo pipefail

out="${1:-}"
shift || true
if [ -z "$out" ] || [ $# -eq 0 ]; then
  echo "Usage: $0 <out-dir> <tag>..."
  exit 64
fi

here="$(dirname "$0")"
# shellcheck disable=SC1091 # read at run time
source "$here/cache-lib.sh"

mkdir -p "$out"
: >"$out/roots.tsv"
: >"$out/problems"
echo 0 >"$out/expected-count"
system=$(current_system)
problem() {
  ci_error "$1" "$2"
  echo "$2" >>"$out/problems"
}

for ref in "$@"; do
  if ! [[ $ref =~ ^v[0-9]+(\.[0-9]+){0,2}$ ]] || ! git rev-parse -q --verify "refs/tags/$ref" >/dev/null; then
    problem "Refused ref" "'$ref' is not a release tag of this repository; only release tags are built for the cache."
    continue
  fi
  flake="git+file://$PWD?ref=refs/tags/$ref"
  echo "━━ $ref ($system)"

  if ! rows=$(cache_outputs "$flake" "$system") || [ -z "$rows" ]; then
    problem "Evaluation failed" "$ref: could not list the outputs of packages.${system}."
    continue
  fi
  printf '%s\n' "$rows" | awk -F'\t' -v l="$ref" '{ print l "\t" $1 "\t" $2 "\t" $3 }' >>"$out/roots.tsv"
  echo $(($(cat "$out/expected-count") + $(printf '%s\n' "$rows" | awk 'NF { n++ } END { print n + 0 }'))) >"$out/expected-count"

  # What is missing, judged at the DIRECT endpoint and including the closure: the edge can say 200
  # for a path the origin lacks, and a root can be there with a dependency gone.
  rc=0
  report=$("$here/cache-audit.sh" --flake "$flake" --system "$system" --base "$CACHE_DIRECT_URL" --closure --quiet) || rc=$?
  printf '%s\n' "$report"
  case "$rc" in
  0) continue ;;
  2)
    problem "Cache did not answer" "$ref: could not tell what the cache holds; not building blind."
    continue
    ;;
  esac

  # Build each package that has something missing. One that no longer builds (an upstream tarball
  # gone from an old release) is reported and does not stop the others.
  while IFS=$'\t' read -r _status pkg o _path; do
    echo "🔨 $ref: building $pkg"
    if ! nix build --no-link "${flake}#packages.${system}.\"${pkg}\"^${o}"; then
      problem "Build failed" "$ref: ${pkg}.${o} did not build on ${system}"
    fi
  done < <(printf '%s\n' "$report" | awk -F'\t' '$1 == "MISS"')
done

if attic_path=$(nix build --no-link --print-out-paths ".#packages.${system}.attic^out") && [ -x "$attic_path/bin/attic" ]; then
  printf '%s\n' "$attic_path/bin/attic" >"$out/attic-bin"
fi
[ -s "$out/problems" ] || rm -f "$out/problems"
exit 0
