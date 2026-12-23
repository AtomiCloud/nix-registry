# once

Skips a check when nothing it reads has changed since it last passed.

```bash
once files -- knip                                       # the check as a whole
once each -- prettier --check {files} a.md b.md          # only the files that have not passed yet
once commits -- infisical scan . '--log-opts={range}'    # only the commits not scanned yet
```

- **No list to keep.** The first run is traced with `strace`: every file the check and its child
  programs open, look for in vain, or list is written down with its content id. The check is skipped
  only when all of that is still the same. Nobody declares inputs, so nobody can forget one.
- **Any doubt means the check runs.** Only a pass is remembered, never a failure.
- **CI always runs everything.** `CI` set to anything but `""` or `false`, or `ONCE=off`, runs the
  command as if `once` were not there.
- **Nothing keeps running.** The passes are small files in `<git common dir>/once/`, shared by all
  worktrees of the clone. No daemon, nothing committed, nothing to clean up.

## What counts as an input

| Input                    | How                                                                                        |
| ------------------------ | ------------------------------------------------------------------------------------------ |
| Files                    | git content id and the executable bit; a new date alone changes nothing                    |
| Files that were missing  | creating one later is a change (a config that is looked up in every parent folder)         |
| Folders that were listed | an added, removed or renamed entry is a change, so new files a glob would match count      |
| Links                    | the link text and what it leads to                                                         |
| Outside the repository   | the same: home folder config, `../shared`, `/etc`                                          |
| Programs                 | every program started; `/nix/store` paths name their content                               |
| Command and environment  | arguments, folder, and the variables handed over (below)                                   |
| git                      | the index by what it tracks; refs and `HEAD` by content                                    |

The check gets a **clean environment**: `PATH`, `HOME`, locale, terminal, where git keeps the
repository, and the settings of the languages in use (`GO*`, `NODE_*`, ... see `passedOn` in
`memory.go`), all part of the key.
Any other variable is left out; hand it over with `--env NAME`, which puts it in the key too.
Standard input is empty and `TMPDIR` is a fresh folder.

## When a pass is not remembered

`once` says why on standard error. The check itself has run in full.

- An input changed while the check ran, also when it was put back or carries an old date.
- The check changed its own inputs, or made a file it had first looked for.
- It used the network or a service, left a process running, or did something the trace cannot follow.
- Tracing is not possible: macOS, a container without `ptrace`, or inside another `strace`.

A pass is forgotten after 14 days.

## Modes

**`files`** is right for checks that read files together: types, dead code, linters.

**`each`** is only for a check that judges every file by itself, such as a formatter. The files after
`{files}` are remembered one by one; everything else the check reads is config, and a changed config
checks every file again. A listed file counts as config too when another program reads it, or when its
name is also looked for in other folders, as tools do to find their config (`package.json` for
prettier). What is left are files that name each other: a workflow that calls a workflow. Those need
`--path .github` (a file or a folder), because when one program reads many files, the trace cannot
tell which file it read for which.

**`commits`** puts the commits that are not covered yet into `{range}`: all branches, tags and
remotes, so a fetched, amended or rebased commit is new. Another scanner, rule file or listed
variable scans all history again. The scanner must read history with `git log <range>`.

## When it pays

Tracing makes a real run slower, and a skipped run still costs about 0.02 s. Medians of three
alternating rounds on the workspace template, processor seconds of the whole hook, of which
pre-commit itself is about 0.28:

| Check       | plain | first run, traced | nothing changed | verdict                                   |
| ----------- | ----- | ----------------- | --------------- | ----------------------------------------- |
| secret scan | 33.5  | 37.8              | 0.34            | use it                                    |
| treefmt     | 3.9   | 4.7               | 0.31            | use it                                    |
| helm render | 1.8   | 2.5               | 0.29            | use it, charts rarely change              |
| shellcheck  | 0.84  | 0.90              | 0.30            | use it                                    |
| dlint       | 2.3   | 3.8               | 0.30            | not worth it: every edit is a change to it |
| ul          | 0.96  | 2.7               | 0.30            | not worth it: tracing costs more          |

Tracing costs most for a check that starts many small programs (shell scripts). Measure with
`ONCE=off` before you add one.

## Options

| Option           | Meaning                                                                                       |
| ---------------- | --------------------------------------------------------------------------------------------- |
| `--name <name>`  | Label in the output                                                                           |
| `--env <NAME>`   | Hand this variable to the command                                                             |
| `--own <dir>` | A folder that belongs to the check: its cache (the tool decides whether that is valid) or its output |
| `--offline` | Run without a network. Then a tool that phones home can be remembered, because the network cannot matter |
| `--path <path>`  | `each` only, see above                                                                        |

`once inputs [--name <name>]` prints what the passes stand on, as JSON.
`once trace --out <file> -- <command>` writes what a command looks at, per process and in order.
`once clear` forgets every pass of the clone.

## Not seen

- The date, the time zone data, random numbers, the kernel and `/proc`.
- File dates. A check that compares dates (`make`) is not a check for `once`.
- A folder named with `--own` that is itself wrong.

## Exit codes

The command's own. `2` for a usage error, `127` when the command cannot be started.
