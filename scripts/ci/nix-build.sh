#!/usr/bin/env bash
set -eou pipefail

# Build every registry package and smoke-test the resulting binaries.
#
# This lives in a script rather than inline in ci.yaml because the release gate
# and the informational macOS leg are two SEPARATE jobs (see the comments in
# .github/workflows/ci.yaml). Inlining would mean two copies of the package
# list, and a registry whose whole job is gaining packages would drift them
# apart within days — the macOS leg would quietly stop covering new packages.
#
# The per-arch caches start cold on first run, so the heavy rust workspaces
# (worktrunk, attic) are compiled from source. --max-jobs 1 serialises
# derivations so only one of those links at a time, keeping peak memory within
# the 16GB runner. Once the public Attic cache is warm this run is ~1 min
# regardless.

echo "🔨 Building and smoke-testing all registry packages..."

# The package list lives in packages.sh, shared with cache-build.sh.
# shellcheck disable=SC1091 # packages.sh is read at run time, not followed by the hook
source "$(dirname "$0")/packages.sh"

# Every package the flake exports must be on one of the two lists, or CI would neither build nor
# push it (that is how six packages went unpushed). This only adds a check; none was removed.
assert_package_lists_complete

# The packages that are built and pushed but not smoke-tested (see packages.sh): build them here
# so a package that stops building is a red PR, not a surprise on main.
echo "🔨 Building ${#REGISTRY_UNSMOKED_PACKAGES[@]} packages that have no smoke test..."
nix build --max-jobs 1 --cores 2 --no-link "${REGISTRY_UNSMOKED_PACKAGES[@]/#/.#}"

nix shell --max-jobs 1 --cores 2 nixpkgs#bash \
  "${REGISTRY_PACKAGES[@]/#/.#}" \
  -c bash -c '
  sg --version &&
  upstash --version &&
  action-docs --version &&
  typescript-json-schema --version &&
  swagger-typescript-api --version &&
  dotnetsay &&
  dotnet-ef --version &&
  mirrord --version &&
  pls --version &&
  toml --version &&
  nix-share &&
  cyanprint --version &&
  wt --version &&
  garden version &&
  codecov --version &&
  dotnet --version &&
  dotnetlint --version &&
  dn-inspect --version &&
  dncheck --version &&
  knip --version &&
  knip-bun --version &&
  deadcode --version &&
  dlint --version &&
  chart-checks --version &&
  problemgen --version &&
  ul --version | grep -q "^ul [0-9]" &&
  obs version &&
  coderabbit --version &&
  ccc --version &&
  md-mermaid-lint --version &&
  cup --version &&
  pd --version &&
  helmlint --version &&
  helm-schema --version &&
  inspect --help &&
  attic --version &&
  cli-proxy-api --help &&
  dashboard-linter --help &&
  kubectl-validate --help >/dev/null &&
  nsc version &&
  app-store-connect --version &&
  mmoney --version &&
  ob --version &&
  releaser --version &&
  resolver-smoke --version &&
  bun-cli-fixture --version &&
  RESOLVER_SMOKE=resolver-smoke ./bunWrapper/resolver-smoke/tests/run.sh &&
  echo "🎉 Done"'
