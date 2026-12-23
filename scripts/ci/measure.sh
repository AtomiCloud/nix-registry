#!/usr/bin/env bash
# Measurement only, never merged: old and new closure check on this runner, alternating.
# shellcheck disable=SC1090,SC1091,SC2030,SC2031
set -uo pipefail
cd "$(dirname "$0")/../.." || exit 1
source scripts/ci/cache-lib.sh
cache_outputs . "$(current_system)" | classify_rows "$CACHE_DIRECT_URL" >/tmp/rows.tsv
cut -f1 /tmp/rows.tsv | sort | uniq -c
git show origin/main:scripts/ci/cache-lib.sh >/tmp/cache-lib-old.sh
roots=()
while IFS=$'\t' read -r s _p _o path; do [ "$s" != HIT ] || roots+=("$path"); done </tmp/rows.tsv
for i in 1 2; do
  for which in old new; do
    (
      if [ "$which" = old ]; then source /tmp/cache-lib-old.sh; else source scripts/ci/cache-lib.sh; fi
      CLOSURE_MEMO=$(mktemp -d)
      export CLOSURE_MEMO
      t=$(date +%s)
      bad=0
      if [ "$which" = new ]; then
        closure_check "${roots[@]}" >/dev/null || bad=1
      else for p in "${roots[@]}"; do closure_check "$p" >/dev/null || bad=$((bad + 1)); done; fi
      echo "MEASURE $i $which: $(($(date +%s) - t)) s, ${#roots[@]} outputs, $(find "$CLOSURE_MEMO" -type f | wc -l) paths, not confirmed: $bad"
    )
  done
done
