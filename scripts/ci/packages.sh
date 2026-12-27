#!/usr/bin/env bash
# shellcheck disable=SC2034

# The registry packages CI builds, smoke-tests and (on main) pushes to Attic.
#
# Sourced by nix-build.sh and cache-build.sh so both act on ONE list. They used
# to keep separate copies, and the cache list had fallen to 21 of the 43
# packages the build covered: everything it missed was built cold by every
# consumer.
#
# `tool-bundle-contract` is the bundle contract check: building it builds all
# nine tool aggregates and fails if any one's bin/ list drifted from what
# binWrapper/bundleContract.nix declares. It is listed here (rather than only in
# `nix flake check`) so the assertion runs on every platform this matrix covers
# — pkgs.docker is client-only off Linux, so the expected lists differ by system.
#
# The contract checks the axis bundles and `workspace-validator-runtime`; none
# of them is a binary, so none has a `--version` for nix-build.sh to run, and
# what needs asserting is their contents, which the contract asserts. They are
# still listed below on lines of their own because the contract's OUTPUT is a
# manifest that references none of them: `attic push` uploads an output's
# runtime closure, so without their own entries consumers could not substitute
# them from the cache. Listing them adds no build — the contract already built
# them.

REGISTRY_PACKAGES=(
  sg
  upstash
  action_docs
  typescript_json_schema
  knip
  knip-tests
  swagger_typescript_api
  dotnetsay
  dotnet-ef
  mirrord
  pls
  toml-cli
  nix-share
  aws-export-credentials
  codemagic-cli-tools
  mmoney-cli
  cyanprint
  worktrunk
  atomiutils
  gardenio
  infrautils
  infralint
  infrautils-core
  infrautils-docker
  infrautils-k8s
  infralint-core
  infralint-docker
  infralint-helm
  workspace-validator-runtime
  tool-bundle-contract
  codecov
  dotnetPackage
  dotnet-pin-contract
  bun-pin-contract
  dotnetlint
  dn-inspect
  dncheck
  dncheck-tests
  helmlint
  helm-schema
  attic
  cliproxyapi
  deadcode
  dlint
  chart-checks
  chart-checks-tests
  problemgen
  problemgen-tests
  ul
  ul-tests
  obs
  obs-tests
  obs-source
  coderabbit
  ccc
  md-mermaid-lint
  clickup_cli
  inspect
  pagerduty_cli
  dashboard-linter
  kubectl-validate
  nsc
  obsidian_headless
  releaser
  resolver-smoke
  bun-cli-fixture
)

# Packages the registry exports that nix-build.sh does NOT put on the smoke-test
# PATH, but that are built and pushed all the same.
#
# The other six were never listed anywhere, so no push ever uploaded them and every
# consumer built them cold. `go` is the costly one: it is the registry's own Go
# toolchain built from source, a plain dev-shell entry in every Go template (R14),
# and a BUILD-time input of gorelease, kubectl-validate, problemgen, ul and obs, so
# it never appears in a runtime closure and no other entry pushed it for us.
# `bun` is the seventh and is new: it is listed from the start, kept off the smoke PATH for the
# same reason as `go`, and built and pushed like the six.
#
# They stay off the smoke PATH on purpose: putting `go` on the PATH the smoke
# commands run under would change what those commands resolve. nix-build.sh builds
# them, so a package that stops building is still a red PR; cache-build.sh pushes
# them.
#
# The two dncheck entries are its offline tests on the SDKs of the .NET 8 and 9
# products; `dncheck-tests` above covers SDK 10.
REGISTRY_UNSMOKED_PACKAGES=(
  dncheck-tests-8
  dncheck-tests-9
  go
  bun
  go-validator
  gorelease
  openapi_to_postmanv2
  please
  skills-sync
)

# Everything the cache job builds and pushes: the smoke list plus the unsmoked one.
REGISTRY_CACHE_PACKAGES=("${REGISTRY_PACKAGES[@]}" "${REGISTRY_UNSMOKED_PACKAGES[@]}")

# Fail when the flake exports a package that neither list names.
#
# This is the guard that stops "outputs never listed" from coming back: before it,
# a package added to default.nix but not to the list above was built by nobody's CI
# and pushed by nobody's job, and the first sign was a consumer building it cold.
# `nix flake check` and the build list both stay as they were; this only adds the
# comparison between the flake's own attribute names and the two lists.
#
#   assert_package_lists_complete [system]    (default: the current system)
assert_package_lists_complete() {
  local system="${1:-}"
  if [ -z "$system" ]; then
    system=$(nix eval --raw --impure --expr 'builtins.currentSystem')
  fi
  local exported listed missing
  exported=$(nix eval --raw ".#packages.${system}" --apply 'ps: builtins.concatStringsSep "\n" (builtins.attrNames ps)' | sort -u)
  listed=$(printf '%s\n' "${REGISTRY_CACHE_PACKAGES[@]}" | sort -u)
  missing=$(comm -23 <(printf '%s\n' "$exported") <(printf '%s\n' "$listed"))
  if [ -n "$missing" ]; then
    echo "::error title=Package not listed::packages.${system} exports packages that scripts/ci/packages.sh does not list, so CI would neither build nor push them:"
    # shellcheck disable=SC2086 # one name per word on purpose
    printf '  %s\n' $missing
    echo "Add each to REGISTRY_PACKAGES (smoke-tested in nix-build.sh) or REGISTRY_UNSMOKED_PACKAGES (built and pushed only)."
    return 1
  fi
  # The reverse: a listed name the flake no longer exports would fail the build with a
  # confusing "does not provide attribute"; say what it is instead.
  local stale
  stale=$(comm -13 <(printf '%s\n' "$exported") <(printf '%s\n' "$listed"))
  if [ -n "$stale" ]; then
    echo "::error title=Stale package entry::scripts/ci/packages.sh lists packages that packages.${system} no longer exports:"
    # shellcheck disable=SC2086 # one name per word on purpose
    printf '  %s\n' $stale
    return 1
  fi
  echo "✅ packages.sh lists all $(printf '%s\n' "$exported" | wc -l | tr -d ' ') packages of ${system}"
}
