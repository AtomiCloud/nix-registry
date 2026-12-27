{ nixpkgs, nodejs, bun, base }:
let
  knip = base.overrideAttrs (old: {
    patches = (old.patches or [ ]) ++ [ ./sharded-cache.patch ];
    postInstall = (old.postInstall or "") + ''
      substituteInPlace "$out/lib/node_modules/knip/bin/knip-bun.js" \
        --replace-fail '#!/usr/bin/env bun' '#!${bun}/bin/bun'
      substituteInPlace "$out/bin/knip-bun" \
        --replace-fail '${nodejs}/bin/node' '${bun}/bin/bun'
      cp ${./cache-times.mjs} "$out/lib/node_modules/knip/cache-times.mjs"
      substituteInPlace "$out/lib/node_modules/knip/cache-times.mjs" \
        --replace-fail '#!/usr/bin/env bun' '#!${bun}/bin/bun'
      chmod +x "$out/lib/node_modules/knip/cache-times.mjs"
      ln -s ../lib/node_modules/knip/cache-times.mjs "$out/bin/knip-cache-times"
    '';
    passthru = (old.passthru or { }) // {
      tests = nixpkgs.runCommand "knip-cache-tests-${base.version}"
        { nativeBuildInputs = [ nodejs nixpkgs.gnutar nixpkgs.gzip ]; }
        ''
          cp -r ${knip}/lib/node_modules/knip stock
          chmod -R u+w stock
          tar -xzf ${base.src} --strip-components=1 -C stock package/dist/util/file-entry-cache.js
          node ${./tests.mjs} ${knip}/lib/node_modules/knip "$PWD/stock"
          NODE_OPTIONS='--require ${./assert-bun.cjs}' PATH= ${knip}/bin/knip-bun --version | grep -Fx '${base.version}'
          node ${./cache-times-tests.mjs} ${knip}/lib/node_modules/knip/cache-times.mjs ${bun}/bin/bun
          touch "$out"
        '';
    };
  });
in
knip
