# The registry's public Attic cache

Every registry tool is published to a public, signed Attic cache so consumers (templates, CI jobs,
ratchet servers) substitute it instead of building it.

|                 |                                                                                                     |
| --------------- | --------------------------------------------------------------------------------------------------- |
| read (no token) | `https://attic.primordial.atomi.cloud/primordial`                                                   |
| public key      | `primordial:puK/sRe9wgfcreXNCR+rym2gwLuICwIWyAwTSG9ctkU=`                                           |
| push            | `https://attic-direct.primordial.atomi.cloud` (DNS-only, no 100 MB body cap), token = `ATTIC_TOKEN` |

`AtomiCloud/actions.setup-nix` configures the read side in CI (priority 35 on Linux, 45 on macOS). Nothing
else configures it: a plain `nix develop` on a developer machine or a server reads only what that machine's
`nix.conf` lists. See "Reading the cache" below.

## What is pushed, and when

| when                 | what                                                                             | who pushes                                          |
| -------------------- | -------------------------------------------------------------------------------- | --------------------------------------------------- |
| every push to `main` | every output of every package, on x86_64-linux, aarch64-linux and aarch64-darwin | the `Push to Attic` step of `build` / `build-macos` |
| after every release  | the newest release tag is audited and anything missing is built and pushed       | `cache-release`                                     |
| on demand            | any release tags you name (older releases pinned by templates)                   | `Cache backfill` workflow                           |

**Never from a pull request.** The workflow runs on `push`; the push token is passed to a job only when
`github.ref == 'refs/heads/main'`, and `Cache backfill` runs only from `main` and only for release tags
(`cache-heal.sh` refuses a branch name or a SHA).

## A failed push is loud, and does not hold a release

`release` needs `build`, so a push failure must not fail `build`. It is made loud another way:

1. `cache-build.sh` fails with an error annotation and a job summary (not logged in, push failed three
   times, or pushed but the cache does not serve the path).
2. The step is `continue-on-error`, so the release proceeds; `Report a failed push` marks the leg.
3. `cache-alert` fails, which turns the whole run red. Nothing lists it in `needs`.

To repair: run the `Cache backfill` workflow for the affected tag.

## Keeping the list honest

`scripts/ci/packages.sh` lists two sets: `REGISTRY_PACKAGES` (built, smoke-tested, pushed) and
`REGISTRY_UNSMOKED_PACKAGES` (built, pushed). `assert_package_lists_complete` (run by `nix-build.sh`) fails when
the flake exports a package that is on neither, so a new package cannot silently go unpushed again.

## Auditing

```sh
scripts/ci/cache-audit.sh --quiet                                   # this checkout, this system
scripts/ci/cache-audit.sh --flake 'git+file://'"$PWD"'?ref=refs/tags/v3.3.0' --system x86_64-linux
```

Nothing is built or pushed. Exit 0 = nothing missing, 1 = something is in neither cache, 2 = the cache did
not answer (an outage is never reported as "missing"). Evaluate another system only if none of its packages
needs a build to evaluate; CI audits each system on its own runner.

## Tests

`scripts/ci/tests/cache-scripts.sh` runs the scripts against stub `nix`, `curl` and `attic`: no network, no
token. It plants each failure (missing output, outage, failed login, failed push, push the cache does not
serve, unlisted package, ref that is not a release tag) and fails if any gets through. It runs in the
`Pre-Commit` job.

## Reading the cache

A consumer reads the cache only if its `nix.conf` (or CI setup) says so:

```
extra-substituters = https://attic.primordial.atomi.cloud/primordial
extra-trusted-public-keys = primordial:puK/sRe9wgfcreXNCR+rym2gwLuICwIWyAwTSG9ctkU=
```

A consumer that overrides a registry package (for example `dotnetlint.override { dotnetPackage = ... }`)
builds a different derivation than the registry pushed, so it builds from source: pin the same inputs the
registry builds with (the `nixpkgs-dotnet` input) instead of overriding.

## Do not store what the public cache already has

`attic push <path>` uploads the path's whole runtime closure. For a registry tool that closure is mostly
nixpkgs, so the cache used to hold copies of public paths (on 23 Dec a CI runner took 288 paths from it, 275
of them also on cache.nixos.org: 3.7 GB of the 4.2 GB). `push_ours` (`cache-lib.sh`) takes the closure,
drops every path cache.nixos.org serves, and pushes the rest with `--no-closure`. A path whose status cannot
be read (an outage) is kept, never skipped.

Paths already stored stay until the cache's retention removes them. Server side, the same effect can be had
once for every client with `attic cache configure primordial --upstream-cache-key-name cache.nixos.org-1`
(owner action; it needs the admin token).

Substituter order is the consumer's: `AtomiCloud/actions.setup-nix` ranks attic at priority 35, ahead of
cache.nixos.org (40). Put attic behind it (45): public paths then come from the faster cache and attic
answers only for what is ours.
