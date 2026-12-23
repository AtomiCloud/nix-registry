# dncheck

Lint and dead code for .NET, read from one build.

```sh
dncheck                      # build the solution here, then check it
dncheck App.slnx --lint      # lint only
dncheck --no-build           # check the last build; refused when it is out of date
```

Exit code 0: clean. 1: findings. 2: could not check (no build, or an outdated one). 3: the build failed.

## How it works

1. It runs `dotnet build` with `build/dncheck.targets` attached. The compiler runs the
   SDK's style rules anyway; the targets make it write down every result, and the
   exact arguments each project was compiled with. The repository needs no setup.
2. **Lint** is that log: every `IDE` rule at suggestion level or higher. `build/dncheck.globalconfig`
   names the rules `dotnet format style --severity info` enforces by default. A
   repository's `.editorconfig` always wins.
3. **Dead code** loads all projects once from those arguments, without MSBuild, and
   answers twice from the same data: with the tests counted, and without them.

## Speed

- **Nothing changed since the last run:** the last answer is printed again. Every file outside `bin`, `obj`
  and dot folders counts, except `.md`, `.trx` and `.log`. The memory lives in the user cache folder.
- **Only C# files were edited:** the touched projects are compiled directly by the SDK's compiler server, and
  the projects that use them only when their public face changed. This leaves `bin` as it was; `dotnet build` updates it.
- **Anything else:** a normal build.

It loads the compiler of the SDK that built the code, so it never lags the language
version. It is plain .NET: Linux, macOS and Windows.

## Dead-code rules

The names are JetBrains' own, so filters and `// ReSharper disable` comments keep working:
`UnusedType`, `UnusedMember`, `UnusedMemberInSuper`, `UnusedParameter`, `UnusedVariable`,
`UnusedTypeParameter`, `UnusedMethodReturnValue`, `UnusedAutoPropertyAccessor`,
`ClassNeverInstantiated`, `NotAccessedField`, `NotAccessedPositionalProperty`,
`UnassignedField`, `EventNeverSubscribedTo` and their local variants.

Not covered: `UnusedTupleComponentInReturnValue`.

`--production 'App*/*.csproj'` (repeatable) names the production projects. Without it,
every project that is not a test project counts.

## Tests

`tests/run.sh <command>` plants dead code and style problems next to healthy code that only
a framework uses, and compares the answer with `tests/expected.txt`.
