{ nixpkgs, dotnetPackage }:

# dncheck: lint and dead code for .NET, read from one build. See README.md.
#
# It compiles against, and runs on, the compiler inside an SDK, so there is no package to
# restore and the build needs no network. A repository on another SDK takes one made with
# its own: `dncheck.override { dotnetPackage = pkgs.dotnet-sdk_8; }`.
let
  registryDotnet = dotnetPackage;

  quiet = ''
    export HOME="$TMPDIR"
    export DOTNET_CLI_TELEMETRY_OPTOUT=1
    export DOTNET_NOLOGO=1
    export DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
    export DOTNET_CLI_USE_MSBUILD_SERVER=0
    export MSBUILDDISABLENODEREUSE=1
  '';

  make = { dotnetPackage ? registryDotnet }:
    assert nixpkgs.lib.assertMsg (nixpkgs.lib.versionAtLeast dotnetPackage.version "8.0.400")
      "dncheck needs .NET SDK 8.0.400 or newer, and this is ${dotnetPackage.version}.";
    nixpkgs.stdenvNoCC.mkDerivation (self: {
      pname = "dncheck";
      version = "0.1.0";
      src = nixpkgs.lib.cleanSourceWith {
        src = ./.;
        filter = path: _: !(builtins.elem (baseNameOf path) [ "bin" "obj" "tests" "default.nix" "README.md" ]);
      };
      nativeBuildInputs = [ dotnetPackage nixpkgs.makeWrapper ];
      buildPhase = ''
        ${quiet}
        dotnet build dncheck.csproj -c Release -o out
      '';
      # The dotnet on the caller's PATH builds the caller's code, as it would without dncheck.
      installPhase = ''
        mkdir -p $out/lib/dncheck
        cp -r out/dncheck.dll out/dncheck.runtimeconfig.json out/dncheck.deps.json out/build $out/lib/dncheck/
        makeWrapper ${dotnetPackage}/bin/dotnet $out/bin/dncheck \
          --add-flags $out/lib/dncheck/dncheck.dll \
          --suffix PATH : ${dotnetPackage}/bin
      '';
      passthru.tests = nixpkgs.runCommand "dncheck-tests" { nativeBuildInputs = [ dotnetPackage ]; } ''
        ${quiet}
        bash ${./tests}/run.sh ${self.finalPackage}/bin/dncheck | tee $out
        bash ${./tests}/cases.sh ${self.finalPackage}/bin/dncheck | tee -a $out
        bash ${./tests}/soak.sh 11 8 ${self.finalPackage}/bin/dncheck | tee -a $out
        bash ${./tests}/locks.sh 1 6 ${self.finalPackage}/bin/dncheck | tee -a $out
      '';
      meta.mainProgram = "dncheck";
    });
in
nixpkgs.lib.makeOverridable make { }
