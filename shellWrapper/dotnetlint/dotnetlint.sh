#!/usr/bin/env bash
set -euo pipefail

# One `dotnet format` call costs a full tooling start plus a project load, so the
# solution goes through in a single call. A project the solution does not list
# still gets its own call: no project may lose its lint.
lint() {
  echo "Processing: $1"
  dotnet format style --no-restore --severity info --verify-no-changes -v d "$1"
}

solution="$(find . -maxdepth 1 -type f -name '*.slnx' | sort | head -n 1)"
[ -z "$solution" ] && solution="$(find . -maxdepth 1 -type f -name '*.sln' | sort | head -n 1)"

listed=""
if [ -n "$solution" ]; then
  listed="$(dotnet sln "$solution" list | tr '\134' '/')"
fi

failed=0
covered=0
rest=()
while IFS= read -r project; do
  if grep -qxF -- "${project#./}" <<<"$listed"; then
    covered=$((covered + 1))
  else
    rest+=("$project")
  fi
done < <(find . -type f \( -name "*.csproj" -o -name "*.fsproj" \) | sort)

if [ "$covered" -gt 0 ]; then
  lint "$solution" || failed=1
fi
# The guard keeps the empty list legal on the bash 3.2 of macOS.
for project in ${rest[@]+"${rest[@]}"}; do
  lint "$project" || failed=1
done

exit "$failed"
