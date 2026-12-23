#!/usr/bin/env bash
# Make sure every output of every package of one or more registry RELEASES is in the cache:
# audit each release, build what is missing, push it, audit again.
#
#   cache-heal.sh <cache> <ref>...        ref = a release tag, e.g. v3.3.0
#
# This is the "every released version" half of the cache. A release commit is `[skip ci]`, and
# versions before 5.9.1 were released by a CI that had no push step at all, so a template still
# pinned to one of them builds that version's tools from source. Run per system on a native
# runner: building another system's packages needs that system.
#
# Safe to rerun: it only builds and pushes what the audit finds missing, so a release that is
# already fully cached costs one evaluation and a few hundred HTTP HEAD-sized requests.
#
# Trust: refs must be release tags of this repository (vN, vN.M or vN.M.K). A branch name or a
# SHA is refused, so code that has not been through main and a release is never built with a
# push token in the job.
#
# Exit: 0 every release fully cached afterwards; 1 some release still has a missing output.
set -euo pipefail

cache="${1:-}"
shift || true
if [ -z "$cache" ] || [ $# -eq 0 ]; then
  echo "Usage: $0 <cache> <tag>..."
  exit 64
fi

here="$(dirname "$0")"
# shellcheck disable=SC1091 # read at run time
source "$here/cache-lib.sh"

system=$(current_system)
failed=0
summary=""

for ref in "$@"; do
  if ! [[ $ref =~ ^v[0-9]+(\.[0-9]+){0,2}$ ]] || ! git rev-parse -q --verify "refs/tags/$ref" >/dev/null; then
    ci_error "Refused ref" "'$ref' is not a release tag of this repository; only release tags are built with a push token."
    failed=1
    summary+="| \`$ref\` | refused | not a release tag |"$'\n'
    continue
  fi
  flake="git+file://$PWD?ref=refs/tags/$ref"
  echo "━━ $ref ($system)"

  rc=0
  report=$("$here/cache-audit.sh" --flake "$flake" --system "$system" --quiet) || rc=$?
  printf '%s\n' "$report"
  if [ "$rc" = 0 ]; then
    summary+="| \`$ref\` | complete | nothing to push |"$'\n'
    continue
  fi
  if [ "$rc" = 2 ]; then
    ci_error "Cache did not answer" "$ref: could not tell what the cache holds; not building blind."
    failed=1
    summary+="| \`$ref\` | unknown | cache unreachable |"$'\n'
    continue
  fi

  # Build and push each missing package. One that no longer builds (an upstream tarball gone
  # from an old release) is reported and does not stop the others.
  built=""
  while IFS=$'\t' read -r _status pkg _out _path; do
    echo "🔨 $ref: building $pkg"
    if outs=$(nix build --no-link --print-out-paths "${flake}#packages.${system}.\"${pkg}\""); then
      built+="$outs"$'\n'
    else
      ci_error "Build failed" "$ref: ${pkg} did not build on ${system}"
    fi
  done < <(printf '%s\n' "$report" | awk -F'\t' '$1 == "MISS"')

  if [ -n "$built" ]; then
    # shellcheck disable=SC2086 # one store path per word
    attic push "$cache" $built || ci_error "Attic push failed" "$ref: pushing the missing outputs to $cache failed"
  fi

  rc=0
  after=$("$here/cache-audit.sh" --flake "$flake" --system "$system" --base "$CACHE_DIRECT_URL" --quiet) || rc=$?
  printf '%s\n' "$after"
  if [ "$rc" = 0 ]; then
    summary+="| \`$ref\` | healed | built and pushed $(printf '%s\n' "$report" | grep -c '^MISS') |"$'\n'
  else
    failed=1
    summary+="| \`$ref\` | **still missing** | $(printf '%s\n' "$after" | grep -c '^MISS') output(s) |"$'\n'
  fi
done

{
  echo "### Registry cache, ${system}"
  echo
  echo "| release | result | detail |"
  echo "|---|---|---|"
  printf '%s' "$summary"
} | ci_summary

exit "$failed"
