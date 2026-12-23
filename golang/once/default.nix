{ nixpkgs, go }:

# once: remembers that a check passed and skips it until something it reads changes. No daemon:
# the passes are small files inside the repository's git directory. See README.md.
#
# The source lives in-tree (src/) and has no dependencies, so there is nothing to vendor. git
# comes from PATH: a check runs inside a git repository, and linking one in would turn a 2 MB closure
# into 376 MB.
let
  version = "0.1.0";
in
(nixpkgs.buildGoModule.override { inherit go; }) {
  pname = "once";
  inherit version;
  src = ./src;
  vendorHash = null;
  env.CGO_ENABLED = "0";
  ldflags = [ "-w" "-s" "-X main.version=${version}" ];
  # go test drives the built binary on real git repositories: a pass is remembered, and a planted
  # fault, a secret in history and every kind of file change still make the check run.
  doCheck = true;
  nativeCheckInputs = [ nixpkgs.git ];
  meta.mainProgram = "once";
}
