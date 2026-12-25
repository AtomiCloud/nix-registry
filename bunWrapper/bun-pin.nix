{ nixpkgs, nixpkgs-bun }:

# Bun, exported under its own name, at the exact version of one pinned nixpkgs commit.
#
# Templates take their dev-shell Bun from this registry instead of from their own
# nixos-26.05 pin, which stays on Bun 1.3.13 (a crash in 1.3.13 is the reason for
# this export). `nixpkgs-bun` is a narrow input: only this file reads it, so the
# registry's other packages stay on their own pins. It is the same shape as
# `nixpkgs-dotnet` and `nixpkgs-go127`.
#
# Asserted twice, as for the .NET SDK: at evaluation time (changing the input
# without changing `version` cannot evaluate) and at build time (`bun-pin-contract`
# runs `bun --version`). No recipe of our own: this is nixpkgs' Bun, unchanged, and
# it comes from the public binary cache.
#
# To move: change the `nixpkgs-bun` input in flake.nix and `version` here together.
let
  # nixos-unstable of 9 Nov 2026 (390a2572), `bun` 1.4.4.
  version = "1.4.4";

  bun = nixpkgs-bun.bun;
in
assert bun.version == version;
{
  inherit bun;

  # Build-time proof that the binary reports the pinned version; the attribute-level
  # `version` is metadata and can be right while the bytes are not.
  bun-pin-contract = nixpkgs.runCommand "bun-pin-contract" { } ''
    export HOME="$TMPDIR"

    got=$(${bun}/bin/bun --version)
    echo "==> bun --version reports '$got', registry pin is '${version}'"
    if [ "$got" != "${version}" ]; then
      echo "the registry's bun does not report the pinned version." >&2
      echo "Move the nixpkgs-bun input and version in bunWrapper/bun-pin.nix together." >&2
      exit 1
    fi
    mkdir -p "$out/share/bun-pin-contract"
    echo "$got" > "$out/share/bun-pin-contract/version"
  '';
}
