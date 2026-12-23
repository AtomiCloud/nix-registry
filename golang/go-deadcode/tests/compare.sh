#!/usr/bin/env bash
# Runs in a Go module with planted dead code: `go-deadcode -both` against two runs of `deadcode`.
set -euo pipefail

both="${TMPDIR}/both.json"
names() { jq -r ".$1[].Funcs[].Name" "${both}" | sort | paste -sd' '; }

# $1: what production must report. $2: what whole must report, the same four unless given.
compare() {
  deadcode -json -test ./... | jq -S '. // []' >"${TMPDIR}/whole.want"
  deadcode -json ./... | jq -S '. // []' >"${TMPDIR}/production.want"

  code=0
  go-deadcode -both ./... >"${both}" || code=$?
  [[ ${code} -eq 1 ]] || { echo "❌ planted dead code must exit 1, got ${code}" >&2 && exit 1; }

  for part in whole production; do
    jq -S ".${part} // []" "${both}" >"${TMPDIR}/${part}.got"
    diff -u "${TMPDIR}/${part}.want" "${TMPDIR}/${part}.got"
  done
  [[ "$(names whole)" == "${2:-Generic T.Dead dead deadInTest}" ]] || { echo "❌ whole: $(names whole)" >&2 && exit 1; }
  [[ "$(names production)" == "$1" ]] || { echo "❌ production: $(names production)" >&2 && exit 1; }
}

# Only the tests bring the package reflect in, so production gets a program of its own.
compare "Generic T.Dead dead neverCalled onlyTest"

# Production has reflect too, so both answers come from one program. A stored function then counts as called.
sed -i 's/^import .*/&\nimport _ "reflect"/' cmd/app/main.go
compare "Generic T.Dead dead onlyTest"

# Profiles are complete although findings end the run with exit 1.
code=0
go-deadcode -both -cpuprofile "${TMPDIR}/cpu" -memprofile "${TMPDIR}/mem" ./... >/dev/null || code=$?
[[ ${code} -eq 1 ]] || { echo "❌ findings with profiles must exit 1, got ${code}" >&2 && exit 1; }
for profile in cpu mem; do
  go tool pprof -raw "${TMPDIR}/${profile}" >/dev/null || { echo "❌ ${profile} profile is not complete" >&2 && exit 1; }
done

# A command whose path ends in .test counts as production, also when it is the only command.
mv cmd/app/main.go "${TMPDIR}/main.go"
compare "Generic Live T.Dead dead neverCalled onlyTest" "Generic T.Dead dead deadInTest"
mv "${TMPDIR}/main.go" cmd/app/main.go

# Without the planted files nothing is left, and the exit code says so.
rm -r lib/dead.go lib/dead_test.go cmd/second.test
go-deadcode -both ./... >"${both}"
[[ "$(jq '[(.whole // [])[], (.production // [])[]] | length' "${both}")" == 0 ]]
echo "✅ one load finds what two runs find"
