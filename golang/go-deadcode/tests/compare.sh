#!/usr/bin/env bash
# Runs in a Go module with planted dead code: `go-deadcode -both` against two runs of `deadcode`.
set -euo pipefail

deadcode -json -test ./... | jq -S '. // []' >"${TMPDIR}/whole.want"
deadcode -json ./... | jq -S '. // []' >"${TMPDIR}/production.want"

code=0
go-deadcode -both ./... >"${TMPDIR}/both.json" || code=$?
[[ ${code} -eq 1 ]] || { echo "❌ planted dead code must exit 1, got ${code}" >&2 && exit 1; }

for part in whole production; do
  jq -S ".${part} // []" "${TMPDIR}/both.json" >"${TMPDIR}/${part}.got"
  diff -u "${TMPDIR}/${part}.want" "${TMPDIR}/${part}.got"
done

names() { jq -r ".$1[].Funcs[].Name" "${TMPDIR}/both.json" | sort | paste -sd' '; }
[[ "$(names whole)" == "Generic T.Dead dead deadInTest" ]] || { echo "❌ whole: $(names whole)" >&2 && exit 1; }
[[ "$(names production)" == "Generic T.Dead dead onlyTest" ]] || { echo "❌ production: $(names production)" >&2 && exit 1; }

# Without the planted files nothing is left, and the exit code says so.
rm lib/dead.go lib/dead_test.go
go-deadcode -both ./... >"${TMPDIR}/clean.json"
[[ "$(jq '[(.whole // [])[], (.production // [])[]] | length' "${TMPDIR}/clean.json")" == 0 ]]
echo "✅ one load finds what two runs find"
