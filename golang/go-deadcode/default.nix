{ nixpkgs, go }:

# go-deadcode: the Go team's `deadcode` (golang.org/x/tools) plus one flag, `-both`.
#
# A strict dead-code gate asks two questions: what is unreachable at all (`-test`), and what do only
# tests reach (without `-test`). Upstream answers one per run, and nearly all of a run goes into
# loading and type-checking the program. `-both` loads once and asks twice, with the same code.
# The patch adds that flag and changes nothing else.
let
  inherit (nixpkgs) gotools;

  go-deadcode = (nixpkgs.buildGoModule.override { inherit go; }) {
    pname = "go-deadcode";
    inherit (gotools) version src vendorHash;
    patches = [ ./both.patch ];
    subPackages = [ "cmd/deadcode" ];
    env.CGO_ENABLED = "0";
    ldflags = [ "-w" "-s" ];
    # Upstream's own tests of the command, so the patch cannot change what it finds.
    doCheck = true;
    postInstall = ''
      mv "$out/bin/deadcode" "$out/bin/go-deadcode"
      install -Dm444 LICENSE PATENTS -t "$out/share/licenses/go-deadcode"
    '';
    meta.mainProgram = "go-deadcode";
  };

  # One load must answer exactly what two separate runs of the unpatched tool answer.
  tests = nixpkgs.runCommand "go-deadcode-tests"
    { nativeBuildInputs = [ go gotools go-deadcode nixpkgs.jq ]; }
    ''
      export HOME="$TMPDIR" CGO_ENABLED=0
      cp -r ${./tests/planted} planted && chmod -R u+w planted && cd planted
      bash ${./tests/compare.sh}
      mkdir -p "$out"
    '';
in
go-deadcode // { passthru = (go-deadcode.passthru or { }) // { inherit tests; }; }
