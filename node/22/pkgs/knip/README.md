# Raw syntax cache candidate

The package pins the ordinary Node entry point and the alternate Bun entry point.
Only raw single-file parser output may persist when `--cache` is enabled.
Import resolution, graph analysis, file discovery, ignore handling, manifests,
scripts and plugin results are computed again on every invocation.

Each entry is keyed by the source bytes and the parser's own filename/language
and option inputs. The namespace includes the exact tool, parser and runtime
versions. File times never validate an entry. Cached parsing uses the parser's
ordinary serializable representation; uncached parsing retains its default raw
transfer option. Returned syntax objects are loaded anew, so analysis cannot
mutate the persisted tree. Entries are renamed atomically; unreadable, invalid
or unwritable cache data falls back to ordinary parsing. A checksum binds the
serialized payload to its input key; the consumed parser envelope is validated
before reuse.

Use `knip` or `knip-bun` with `--cache --cache-location <directory>`. Preserve that
directory in CI. No timestamp restoration or persistent file index is needed.
Old resolved-fact, plugin, glob and ignore cache files are never read by this
candidate. They are not part of the syntax-only layout.

The package's offline tests retain the deleted-import regression and inspect the
serialized record schema. Acceptance also requires the directed stale-state
scenes, seeded mutation sequences compared at every step, and fresh one-million-
line measurements. Earlier performance tables describe an unsafe cache and do
not establish this candidate's performance or memory use.

For an update, change the existing manifest entry, regenerate its production lock
and hashes, rebase `syntax-only.patch`, run the offline tests and repeat the
correctness and performance checks. The upstream ISC notice is retained in
LICENSE and in the installed package. No separate package publication is needed.
