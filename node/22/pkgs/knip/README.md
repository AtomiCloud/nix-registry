# Parse cache shards

The package uses the standard Node 22 CLI builder and its pinned tarball and
dependency hashes. The patch changes only the root and plugin parse caches:
up to 64 sparse files replace one serialized Map. An unchanged parse cache is
not written, and an edit writes only the affected shards. Empty plugin caches
create no files. Completed shards are renamed atomically; temporary files are
ignored. Unreadable, missing and corrupt cache files fall back to parsing.

The two analysis modes retain their separate upstream parse-cache keys. The
auxiliary glob and ignore stores remain shared and monolithic. A new source file
can still rewrite the glob store. The patch changes no entry patterns, issue
types, findings, CLI arguments or exit status rules.

Use `knip` with Node 22 or `knip-bun` with the registry's pinned runtime.
Both interpreters are store paths, so neither command relies on an ambient runtime.
Enable `--cache --cache-location <directory>`
and preserve that directory between CI runs to receive the warm-cache benefit.
Keep caches outside tracked source. Use distinct cache keys for the tool version,
patch revision and runtime; serialized caches should not be mixed across runtimes.
Legacy monolithic parse caches are ignored once and replaced on demand.

Fresh CI checkouts change source mtimes, which otherwise invalidates every parse
entry even after the cache is restored. Before checking, run
`git ls-files -z | knip-cache-times restore <directory>`; after a successful check,
run the same command with `record`. Save that directory with the parse cache.
The helper restores a timestamp only when the current tracked file is regular
and its size and SHA-256 digest match the saved bytes. Edited, deleted or renamed
files and symlinks stay cold. Invalid metadata also stays cold.

The cache retains the entire parsed-file Map. This patch reduces cache I/O; it
does not bound the live import/export graph or promise a memory limit. Splitting
analysis by workspace would need shared usage facts to preserve cross-workspace
unused-export findings and is a separate design change.

## Updating

1. Change the existing manifest entry in `node/22/node-packages.json` and regenerate
   its production lockfile and hashes with `scripts/local/gen-node.sh 22`.
2. Rebase `sharded-cache.patch` onto the exact published source. An upstream
   cache-layout change requires reviewing the patch; do not silently drop hunks.
3. Build `nix build .#knip .#knip-tests`. The offline tests compare stock and
   patched findings after warming, editing, deleting and recreating files, changing
   dependencies and entry configuration, and removing an export's last user.
4. Repeat both passes on every current template and record byte-for-byte finding
   comparisons. Repeat generated-source measurements when cache or graph code changes.

The small patch stays in this repository; no separate package publication is
needed. The upstream ISC notice is retained in LICENSE and in the installed package.
