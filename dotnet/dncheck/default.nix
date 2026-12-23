{ nixpkgs, dotnetPackage }:

# dncheck: lint and dead code for .NET, read from one build. See README.md.
#
# It compiles against, and runs on, the compiler inside the registry's SDK pin,
# so there is no package to restore and the build needs no network.
let
  version = "0.1.0";

  quiet = ''
    export HOME="$TMPDIR"
    export DOTNET_CLI_TELEMETRY_OPTOUT=1
    export DOTNET_NOLOGO=1
    export DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
    export DOTNET_CLI_USE_MSBUILD_SERVER=0
    export MSBUILDDISABLENODEREUSE=1
  '';

  dncheck = nixpkgs.stdenvNoCC.mkDerivation {
    pname = "dncheck";
    inherit version;
    src = nixpkgs.lib.cleanSourceWith {
      src = ./.;
      filter = path: _: !(builtins.elem (baseNameOf path) [ "bin" "obj" "tests" "default.nix" "README.md" ]);
    };
    nativeBuildInputs = [ dotnetPackage nixpkgs.makeWrapper ];
    buildPhase = ''
      ${quiet}
      dotnet build dncheck.csproj -c Release -o out
    '';
    installPhase = ''
      mkdir -p $out/lib/dncheck
      cp -r out/dncheck.dll out/dncheck.runtimeconfig.json out/dncheck.deps.json out/build $out/lib/dncheck/
      makeWrapper ${dotnetPackage}/bin/dotnet $out/bin/dncheck \
        --add-flags $out/lib/dncheck/dncheck.dll \
        --prefix PATH : ${dotnetPackage}/bin
    '';
    passthru.tests = nixpkgs.runCommand "dncheck-tests" { nativeBuildInputs = [ dotnetPackage ]; } ''
      ${quiet}
      bash ${./tests}/run.sh ${dncheck}/bin/dncheck | tee $out
      bash ${./tests}/cases.sh ${dncheck}/bin/dncheck | tee -a $out
    '';
    meta.mainProgram = "dncheck";
  };
in
dncheck
