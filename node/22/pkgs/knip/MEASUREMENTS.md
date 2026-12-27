# Generated-source measurement

Historical pre-fix results only. The resolved-fact cache used here failed later
correctness tests. These numbers are not acceptance evidence for the syntax-only
candidate; new measurements are required after correctness passes.

[Completed run](https://github.com/adelphi-liong/diene-check-scale/actions/runs/52153051978).
Exactly 1,000,000 generated TypeScript lines in 10,102 files, with 10,000 modules.
Blocks of five modules have one shared module with four direct users. A body edit
changes one constant in a shared module. No generated source is committed.

Standard Linux runner, Node 22.22.3 and Bun 1.4.4. Tool version 6.23.0 on both sides.
The two passes are separate processes and keep separate parse facts.
Three runs per warm/no-cache case; p90 is nearest-rank, so the maximum of three.
RAM is maximum resident set from GNU time, including mapped files, in MiB.

| Runtime and pass                 | Cache          | Wall p50 / p90 (s) | CPU p50 / p90 (s) | RAM p50 / p90 (MiB) |
| -------------------------------- | -------------- | ------------------ | ----------------- | ------------------- |
| Node, repository, unchanged tool | none           | 2.42 / 2.51        | 4.39 / 4.44       | 660 / 667           |
| Node, repository, unchanged tool | warm, one edit | 0.99 / 1.00        | 1.86 / 1.89       | 270 / 271           |
| Node, repository, sharded        | warm, one edit | 0.78 / 0.84        | 1.39 / 1.46       | 250 / 252           |
| Node, production, unchanged tool | none           | 2.25 / 2.26        | 4.25 / 4.29       | 638 / 638           |
| Node, production, unchanged tool | warm, one edit | 0.90 / 0.93        | 1.67 / 1.71       | 262 / 264           |
| Node, production, sharded        | warm, one edit | 0.76 / 0.77        | 1.32 / 1.33       | 243 / 246           |
| Bun, repository, unchanged tool  | none           | 2.83 / 2.96        | 3.66 / 3.94       | 268 / 272           |
| Bun, repository, unchanged tool  | warm, one edit | 0.73 / 0.74        | 1.06 / 1.08       | 294 / 298           |
| Bun, repository, sharded         | warm, one edit | 0.38 / 0.39        | 0.65 / 0.66       | 205 / 207           |
| Bun, production, unchanged tool  | none           | 2.76 / 2.80        | 3.57 / 3.62       | 260 / 260           |
| Bun, production, unchanged tool  | warm, one edit | 0.67 / 0.68        | 0.98 / 0.98       | 280 / 290           |
| Bun, production, sharded         | warm, one edit | 0.36 / 0.36        | 0.60 / 0.60       | 196 / 197           |

All variants match unchanged uncached findings byte for byte. Planted faults:
unused export, removal of its last user, unused file in each pass, unused dependency
in repository mode. All five checks fail normally and name the planted fault.

This is a synthetic graph and a one-million-line measurement. It does not establish
ten-million-line memory use or a one-gigabyte limit. The patch retains the full
parse and analysis graphs. The auxiliary glob and ignore stores are unchanged.
