{ nixpkgs, go }:

# once: remembers that a check passed and skips it until something it reads changes. No daemon:
# the passes are small files inside the repository's git directory. See README.md.
#
# The source lives in-tree (src/) and has no dependencies, so there is nothing to vendor. git
# comes from PATH: a check runs inside a git repository, and linking one in would add 370 MB.
let
  version = "0.1.0";
  inherit (nixpkgs) lib;
  # What a check reads is found by tracing it. There is no strace for macOS: checks always run there.
  traced = nixpkgs.stdenv.hostPlatform.isLinux;
in
(nixpkgs.buildGoModule.override { inherit go; }) {
  pname = "once";
  inherit version;
  src = ./src;
  vendorHash = null;
  env.CGO_ENABLED = "0";
  ldflags = [ "-w" "-s" "-X main.version=${version}" ]
    ++ lib.optional traced "-X main.strace=${lib.getExe nixpkgs.strace}";
  # go test drives the built binary on real git repositories: a pass is remembered, and a planted
  # fault, a secret in history and every kind of change still make the check run.
  doCheck = true;
  nativeCheckInputs = [ nixpkgs.git ] ++ lib.optional traced nixpkgs.strace;
  meta.mainProgram = "once";
}
