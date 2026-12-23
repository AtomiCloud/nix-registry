# once

Runs a check, and remembers when it passed. The next time, if nothing the check reads has changed,
it answers from memory in a few hundredths of a second instead of running the check again.

```bash
once files --name golangci-lint --path '*.go' --path go.mod --path go.sum -- golangci-lint run ./...
once commits --name secrets --path .infisicalignore -- infisical scan . '--log-opts={range}'
```

## What it keeps true

- **Only a pass is remembered.** A failing check runs, and fails, every time.
- **Everything that can change the verdict is in the key:** the exact command, the program behind it
  (its Nix store path, or its content), the working folder, and the content and executable bit of
  every file under `--path`, tracked or not yet tracked. With no `--path` that is the whole repository.
- **A check that changes its own files is not remembered.**
- **CI always runs in full.** `CI=true` or `ONCE=off` never reads or writes a remembered pass.
- **No background process.** The passes are small files in the `once` folder of the git directory,
  shared by all worktrees of a clone and removed with it. `once clear` forgets them.

## What you must declare

`once` cannot see what a command reads. Name it:

| The check reads | Option |
| --- | --- |
| files of the repository | `--path <git pathspec>` |
| one file that git ignores | `--read <file>` |
| an installed folder such as `node_modules` | `--stat <folder>`, plus the lock file as `--path` |
| an environment variable | `--env <NAME>` |

When unsure, leave out `--path`: any edit then runs the check again.

## `commits`

For a check that reads history, such as a secret scan. A commit never changes, so one that was clean
under the same tool and config stays clean. `{range}` in the command becomes git-log arguments that
select every commit on every branch except those already checked. The first run covers everything. So
does a run after a change to the tool, to a `--path` config file, or to the depth of a shallow clone.
