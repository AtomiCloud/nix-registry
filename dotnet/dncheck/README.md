# dncheck

Lint and dead code for .NET, read from one build.

```sh
dncheck                      # build the solution here, then check it
dncheck App.slnx --lint      # lint only
dncheck --no-build           # answer from the last dncheck run; refused when anything changed since
```

Exit code 0: clean. 1: findings. 2: could not check, and the message says why. 3: the build failed.

It checks every C# project the solution names, wherever it lies, and every project those use. A project the
build leaves out is an error, not a silence. A project on disk that the solution does not name is not checked.

## How it works

1. It runs `dotnet build` with `build/dncheck.targets` attached. The compiler runs the
   SDK's style rules anyway; the targets make it write down every result, and the
   exact arguments each project was compiled with. The repository needs no setup.
2. **Lint** is that log: every `IDE` rule at suggestion level or higher. `build/dncheck.globalconfig`
   names the rules `dotnet format style --severity info` enforces by default. A
   repository's `.editorconfig` always wins. A style rule never fails the build by being a warning; one set
   to `error` does, and is then reported alone.
3. **Dead code** loads all projects once from those arguments, without MSBuild, and
   answers twice from the same data: with the tests counted, and without them. Code used in one
   target framework is used.

## Speed

- **Nothing changed since the last run:** the last answer is printed again.
- **Only C# files were edited:** the touched projects are compiled directly by the SDK's compiler server, and
  the projects that use them only when their public face changed. This leaves `bin` as it was; `dotnet build` updates it.
- **Anything else:** a normal build. So is an edit to a source generator, or to a project without a reference assembly.

## What counts as a change

Contents are compared, not times, and links are followed. The memory lives in the user cache folder.

- Every file the build says it read, inside the folder or not: sources, project files and their imports,
  analyzers, settings, resources, references. The compiler's records in `obj` count too, so a compile that failed or
  that another tool did is never trusted.
- Every other file below the root and the project folders, except each project's own `bin` and `obj`, dot folders,
  `node_modules` outside projects, and `.md`, `.trx` and `.log` files.
- `Directory.Build.*`, `Directory.Packages.props`, `global.json`, `NuGet.config` and `.editorconfig` in every folder above, also when they appear.
- The SDK, and every environment variable that some project file names.

Packages and the SDK's own files are compared by size and time.

**Not seen**, so delete `obj` or change a project file after one of these:

- something a build step of your own reads that is none of the above, such as a web address, or an environment variable used only inside a script;
- a build step of your own that turns C# files into other code: after an edit it runs again only in a normal build;
- a newer package behind a floating version, until the next restore.

It loads the compiler of the SDK that built the code, so it never lags the language
version. It is plain .NET: Linux, macOS and Windows.

## Dead-code rules

The names are JetBrains' own, so filters and `// ReSharper disable` comments keep working:
`UnusedType`, `UnusedMember`, `UnusedMemberInSuper`, `UnusedParameter`, `UnusedVariable`,
`UnusedTypeParameter`, `UnusedMethodReturnValue`, `UnusedAutoPropertyAccessor`,
`ClassNeverInstantiated`, `NotAccessedField`, `NotAccessedPositionalProperty`,
`UnassignedField`, `EventNeverSubscribedTo` and their local variants.

Not covered: `UnusedTupleComponentInReturnValue`.

F# and Visual Basic projects are not read, so C# code that only they use is reported.

`--production 'App*/*.csproj'` (repeatable) names the production projects. Without it,
every project that is not a test project counts. A pattern that matches nothing is an error.

## Known gap in lint

`IDE0038` (use pattern matching, for `x is T && ((T)x).Y`). `dotnet format` brings its own copy of that rule; the SDK's build
analyzers do not have it, so no setting makes a build report it. The same goes for `IDE0001`, `IDE0002`,
`IDE0003` and `IDE0049` in a repository that turns them on.

## Tests

`tests/run.sh <command>` plants dead code and style problems next to healthy code that only
a framework uses, and compares the answer with `tests/expected.txt`.
`tests/cases.sh <command>` tries the ways an old answer could be repeated, a problem lost, or used code reported.
