# The registry's public Attic cache

Every registry tool is published to a public, signed Attic cache so consumers (templates, CI jobs,
ratchet servers) substitute it instead of building it.

|                 |                                                                                                     |
| --------------- | --------------------------------------------------------------------------------------------------- |
| read (no token) | `https://attic.primordial.atomi.cloud/primordial`                                                   |
| public key      | `primordial:puK/sRe9wgfcreXNCR+rym2gwLuICwIWyAwTSG9ctkU=`                                           |
| push            | `https://attic-direct.primordial.atomi.cloud` (DNS-only, no 100 MB body cap), token = `ATTIC_TOKEN` |

`AtomiCloud/actions.setup-nix` configures the read side in CI (priority 35 on Linux, 45 on macOS; the plan to move Linux to 45 is AtomiCloud/actions.setup-nix PR 36). Nothing
else configures it: a plain `nix develop` on a developer machine or a server reads only what that machine's
`nix.conf` lists. See "Reading the cache" below.

## What is pushed, and when

| when                         | what                                                                             | who pushes                                          |
| ---------------------------- | -------------------------------------------------------------------------------- | --------------------------------------------------- |
| every push to `main`         | every output of every package, on x86_64-linux, aarch64-linux and aarch64-darwin | the `Push to Attic` step of `build` / `build-macos` |
| after a release THIS run cut | the new release tag: every output and closure checked, what is missing is pushed | `cache-release` (runs only when a tag was cut)      |

**Old releases are not backfilled.** Building old code in the same job as a push token is the one real
risk of this design, and templates are moving to current pins. A template still on an old registry pin
builds those tools from source (or fetches what an earlier main run pushed); bump the pin.

**Never from a pull request.** The workflow runs on `push`, and the push step runs only when
`github.ref == 'refs/heads/main'`. `cache-release` takes the tag from the `release` job's own effect (the
one new `vX.Y.Z` tag that run created, never "the highest tag"), and `cache-heal.sh` refuses anything that is
not a release tag.

## The token is in one step, and only there

Building, smoke-testing and evaluating never run with the push token. Every job that publishes has the
same three steps:

1. **Plan, no token.** Nix is set up without `attic-token`. `cache-build.sh` (main) or `cache-heal.sh`
   (the new release) evaluates and builds, then writes `roots.tsv` (every output that should be published)
   and `expected-count` (how many evaluation says there are).
2. **Push to Attic, token.** `ATTIC_TOKEN` is in the `env:` of this one step. `cache-push.sh` logs in,
   pushes, verifies, and removes the login on exit. The step has a time limit.
3. **Remove the Attic login**, an `always()` step, in case the script was killed.

`scripts/ci/tests/cache-scripts.sh` fails if the token appears in any other step, or if a push step has no
time limit or no login removal.

## Green means confirmed, and nothing less

`cache-push.sh` is green only when, for **every** root, the output and its **whole runtime closure** are
confirmed at the **direct** endpoint (the Cloudflare edge can say 200 for a path the origin lost), or are
served by cache.nixos.org. `closure_check` (`cache-lib.sh`) walks the `References:` of each narinfo, and for
each path of ours asks for the narinfo (it must be for exactly that path and carry a `NarHash`) and sends one
`HEAD` for its NAR file (the origin answers 200, or 307 to the storage backend, in which case one ranged GET of the first byte of the
storage object must answer, because the 307 alone does not look at the object).

**What this proves:** the metadata of the whole closure is at the origin, and the NAR object of each path
answers (a ranged GET of its first byte). **What it does not prove:** that the NAR's bytes are intact (that needs a download), or anything about
signatures: Nix checks those when a consumer downloads.

It fails closed. Anything it cannot tell is UNKNOWN and red, and every step of the checker checks its own
status (callers run it under `||`, where `set -e` is off):

- a failing `nix path-info`, `sort`, `comm`, `awk` or `grep` (status 2 or more; status 1 only means "no
  lines"), a dead worker, a row that is not a row, a root that was never visited, an empty list;
- a push that exits 0, a curl that dies after a 200 header, a 200 that is not a narinfo for that path, a
  narinfo whose NAR file is gone, a build with no outputs;
- a roots list whose row count is 0 or differs from the number of outputs evaluation expected, or has a
  malformed row. A last line without a newline is read, not dropped.
- a narinfo cut short: Attic leaves the `References:` line out for a path with none of its own, so a missing
  line means "no references" only when the narinfo also has its `NarSize` and `Sig` lines (a complete body);
  otherwise it is UNKNOWN. A failing `awk`, or a reference that is not a store basename, is UNKNOWN too.
- a verify loop that did not process every row: the number of outputs checked must equal the expected number.

## A failed push is loud, and does not hold a release

`release` needs `build`, so a push failure must not fail `build`. It is made loud another way:

1. `cache-build.sh` / `cache-push.sh` fail with an error annotation and a job summary (no token, login
   refused, push failed three times, something missing from the closure, or unconfirmed).
2. Both steps are `continue-on-error` with time limits, so the cache push adds at most
   **5 + 10 = 15 minutes** to a release: plan 5, push 10. These limits do not cover cache reads in the
   build steps. A login or setup failure of the cache stops nothing: the token is not even set up before the
   build. `Report a failed push` marks the leg (failure or timeout).
3. `cache-alert` fails, which turns the whole run red. Nothing lists it in `needs`.

Real times: on 23 Dec 2026 the old push step took 4 to 5 seconds when everything was already in the cache,
and a read-only closure check of a whole release (62 outputs, about 700 paths) took 77 seconds from a busy
box. The limits leave a margin over that, and a push that runs out of time simply continues on the next main
build (what is already stored is skipped).

To repair a failed `build` or `build-macos` push, push to `main` again: that run publishes its own outputs.
To repair a failed `cache-release` job, use **Re-run failed jobs** on the same run (**Re-run all jobs** skips it:
the tag is already there, so no release is "cut"). A later push does not check an earlier release tag.

## Keeping the list honest

`scripts/ci/packages.sh` lists two sets: `REGISTRY_PACKAGES` (built, smoke-tested, pushed) and
`REGISTRY_UNSMOKED_PACKAGES` (built, pushed). `assert_package_lists_complete` (run by `nix-build.sh`) fails when
the flake exports a package that is on neither, so a new package cannot silently go unpushed again.

## Auditing

```sh
scripts/ci/cache-audit.sh --quiet --closure --base https://attic-direct.primordial.atomi.cloud/primordial                                   # this checkout, this system
scripts/ci/cache-audit.sh --flake 'git+file://'"$PWD"'?ref=refs/tags/v3.3.0' --system x86_64-linux
```

Nothing is built or pushed. Exit 0 = nothing missing, 1 = something is in neither cache, 2 = the cache did
not answer (an outage is never reported as "missing"). Evaluate another system only if none of its packages
needs a build to evaluate; CI audits each system on its own runner.

## Tests

`scripts/ci/tests/cache-scripts.sh` runs the scripts against stub `nix`, `curl` and `attic`: no network, no
token. It plants each failure (missing output or runtime dependency, outage, failed login, failed push, failing `nix path-info`, curl dying after a 200, edge 200 against origin 404, push the cache does not
serve, build with no outputs, unlisted package, ref that is not a release tag, token in the wrong step) and fails if any gets through. It runs in the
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

## When a cold NAR is slow: three read-only checks on the attic server

Measured from outside on 23 Dec 2026: a NAR that Cloudflare does not have comes from the origin at 0.35 to 0.4 MB/s **per stream** (1 stream 0.39, 4 streams 1.40, 8 streams 2.73 MB/s in total), from a GitHub runner and from elsewhere alike. The origin is Caddy in front of attic, with no `content-length`. That fits attic rebuilding the NAR one chunk at a time from the storage backend, each chunk costing one round trip. It is an inference: these checks confirm or kill it. All are read-only.

Pick a NAR that is big and not in Cloudflare, e.g. `nar/10g6zm8c8miwinzikyid1br7s41x4gh8.nar` (dotnet-sdk, 724 MB unpacked).

1. **Server or the path to it?** On the droplet, fetch from attic itself, bypassing Caddy: `curl -s -o /dev/null -w '%{speed_download} B/s\n' http://127.0.0.1:<attic-port>/primordial/nar/<hash>.nar` (the port is in the attic unit or compose file). Then the same through Caddy on localhost. Slow on the first: attic or its storage. Fast on the first and slow on the second: Caddy (buffering, `flush_interval`, HTTP/2 settings). Fast on both: the network between the droplet and the client.
2. **What does one chunk cost?** While check 1 runs: `top -H -p <attic-pid>` (one thread at 100 % means CPU-bound; idle threads mean it is waiting), and from the droplet time a single object read from the storage backend: `curl -s -o /dev/null -w '%{time_total}\n' <backend-endpoint>/<one-chunk-key>` (R2 or S3; the endpoint and bucket are in `server.toml` under `[storage]`). A chunk time near 0.1 to 0.2 s with a chunk of about 64 KiB gives 0.3 to 0.6 MB/s, which is what we see.
3. **How many chunks, how big?** In `server.toml`, read `[chunking]` (`nar-size-threshold`, `min-size`, `avg-size`, `max-size`; attic's defaults give about 64 KiB) and `[compression]`. In the database (read-only, `\dt` first to confirm table names): the number of rows in the chunk-reference table for that NAR and `avg(chunk_size)` over the chunk table. Chunks per NAR times the time from check 2 should equal the download time we measured (about 600 s for dotnet-sdk). If it does, larger chunks, a storage backend next to the droplet, or reading several chunks at once are the levers; if it does not, the cause is elsewhere and checks 1 and 2 say where.
