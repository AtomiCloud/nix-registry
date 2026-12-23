# dncheck

Lint and dead code for .NET, in one run.

```sh
dncheck                      # check the solution here
dncheck App.slnx --lint      # lint only
dncheck --no-build           # answer from the last dncheck run; refused when anything changed since
```

Exit code 0: clean. 1: findings. 2: could not check, and the message says why. 3: the build failed.

It checks every C# project the solution names, wherever it lies, and every project those use. A project the
build leaves out is an error, not a silence. A project on disk that the solution does not name is not checked.
A solution with an F# or Visual Basic project is refused: dncheck cannot see which C# code such a project uses.

It checks `Release` and `Debug`, so code inside `#if DEBUG` counts and so does code outside it. `-c Release` checks only
that one. A solution without one of the two needs `-c`.

## Which SDK

It works with .NET SDK 8 (8.0.400 or newer), 9 and 10, and uses that SDK's own compiler and rules. So it is made per SDK:

```nix
dncheck.override { dotnetPackage = pkgs.dotnet-sdk_8; }
```

It builds with the `dotnet` on your PATH and with what `global.json` asks for, exactly like `dotnet build`; without one on the PATH, with the
SDK it was made with. When that is another major version than the one it was made for, too old, or not installed, it
stops with exit code 2 and says so. The last line of every answer names the SDK.

## How it works

1. It runs MSBuild on the solution, with `build/dncheck.targets` attached, up to where the compiler would start, and
   writes down the exact arguments each project would be compiled with. The repository needs no setup. When a project needs something
   that another one builds first, such as a tool of your own, dncheck runs the whole build instead.
2. It compiles every project itself, in its own process, with the compiler inside your SDK. An error there is a failed build.
   Then it looks whether each file is there that a build would copy beside the assembly, without copying it.
3. **Lint** is the SDK's style rules on that code: every `IDE` rule at suggestion level or higher. The rules that
   `dotnet format style --severity info` enforces by default are on, and so is the order of `using` lines (`IMPORTS`) where
   `dotnet_sort_system_directives_first` or `dotnet_separate_import_directive_groups` asks for it. A repository's `.editorconfig` always wins. A style rule is a finding, also when it
   is set to `error`; any other rule set to `error` is a failed build.
4. **Dead code** joins what each project declares and uses, and answers twice: with the tests counted, and without
   them. Code used in one target framework or configuration is used.

**Your own `bin` and `obj` are never read or written**, so a build before or after dncheck behaves as if dncheck had not run. That also means
that dncheck does not build your program: `dotnet run --no-build` and `dotnet test --no-build` run what _you_ built last, not what dncheck checked.
All that dncheck writes is in the user cache folder: `$XDG_CACHE_HOME`, else `~/.cache` on Linux, `~/Library/Caches` on macOS
and `%LOCALAPPDATA%` on Windows. Without a memory there it starts from nothing.
A repository that sets its own `obj` path shares that one, and dncheck then trusts what lies there as `dotnet build` does.

## dncheck does not replace one real build in CI

It stops where the compiler is done. It does not run what comes after that, so keep one `dotnet build` (or `dotnet publish`) in the pipeline for:

- steps of your own after the compiler: `AfterBuild`, `PostBuildEvent`, a target with `AfterTargets="Build"`;
- the copying itself: a full disk, a file in use, two files with one name;
- satellite assemblies. The `.resx` files they are made from are read, and a broken one fails;
- the `.deps.json`, the program's own `.exe` starter, static web assets, trimming and AOT, packing and publishing.

It does check that every file with `CopyToOutputDirectory` is there (MSB3030) and that `runtimeconfig.template.json` can be read. A missing file in a project's `bin` or `obj` is no error: a build may make it.

## Speed

- **Nothing changed since the last run:** the last answer is printed again.
- **C# files or `.editorconfig` files were edited:** only those projects are checked again, and the projects that use them only when their public face changed. No MSBuild.
- **C# files were added, deleted or moved:** the same, when only the SDK's own `**/*.cs` decides which files belong to the project.
- **Anything else:** MSBuild first, then only the projects that differ.

`Debug` costs one more MSBuild pass only when something outside the SDK asks which configuration it is: a project file, a file it imports, a package or the solution.
Otherwise dncheck knows the `Debug` build from the `Release` one. A project that is the same code in both is checked once.

## What counts as a change

Contents are compared, not times, and links are followed. The memory lives in the user cache folder.

- Every file MSBuild says it read, inside the folder or not: sources, project files and their imports, response files,
  analyzers, settings, resources, references.
- Every file that the compiler's command line names, there or not: resources, linked resources, keys, rule sets and the ones they include, icons, manifests, source links, embedded texts,
  response files. A switch that dncheck does not know is taken to name a file.
- Every file that a build would copy to the output folder, and what `<include file="...">` in a doc comment or `[assembly: AssemblyKeyFile("...")]` names.
- Every other file below the root and the project folders, whatever its name, except each project's own `bin` and `obj`, dot folders and
  `node_modules` outside projects. Where a pattern in your project files reaches into one of these, what it finds there counts.
- `Directory.Build.*`, `Directory.Packages.props`, `global.json`, `NuGet.config` and `.editorconfig` in every folder above, also when they appear.
- New files in any folder that a pattern in your project files names, and files they ask for with `Exists(...)`, also outside the root. When dncheck cannot
  work out where such a pattern looks, it says so and starts MSBuild every time.
- The SDK, and every environment variable that some project or response file names, or whose name starts with `NUGET_` or `MSBUILD`.

When dncheck cannot tell what a change means, it asks MSBuild. That is so for every file but C# files, `.editorconfig` files and `AdditionalFiles`, and for these too when a build step of your own could read them.

Packages and the SDK's own files are compared by size and time.

**A file that changes while dncheck runs** makes it check again, also when the change was undone or has an old date. After three times it gives up with exit code 2.
A file that no project file names or has a pattern for, such as the log you send dncheck's own output to, does not stop the run. The next run asks MSBuild about it.

**Not seen**, so change a project file after one of these:

- something a build step of your own reads that is none of the above, such as a web address, or an environment variable used only inside a script;
- a file that a rule or a generator opens by itself, and not as one of the `AdditionalFiles`: the compiler cannot say which;
- a file outside the solution that only a package's own build step reads, or an edit of a C# file that such a step reads without being given `@(Compile)`;
- your user's own MSBuild files and `NuGet.Config`, in your home folder;
- a package folder or an SDK that was changed by hand, with sizes and times as before;
- a file outside the solution that a project file reaches through an item's own text, as in `lib/%(Tool.Path)` where the path climbs out with `..`;
- a newer package behind a floating version, until the next restore.

It is plain .NET: Linux, macOS and Windows.

## Dead-code rules

The names are JetBrains' own, so filters and `// ReSharper disable` comments keep working:
`UnusedType`, `UnusedMember`, `UnusedMemberInSuper`, `UnusedParameter`, `UnusedVariable`,
`UnusedTypeParameter`, `UnusedMethodReturnValue`, `UnusedAutoPropertyAccessor`,
`ClassNeverInstantiated`, `NotAccessedField`, `NotAccessedPositionalProperty`,
`UnassignedField`, `EventNeverSubscribedTo` and their local variants.

Not covered: `UnusedTupleComponentInReturnValue`.

`--production 'App*/*.csproj'` (repeatable) names the production projects. Without it,
every project that is not a test project counts. A pattern that matches nothing is an error.

### What a library uses

JetBrains reports code that only a library reaches. dncheck does not, but only where a call in your code provably hands it over:

- a type given to `JsonSerializer.Serialize`, `JsonContent.Create`, `PostAsJsonAsync`, `TypedResults.Ok` and the like: its public properties, and theirs, without those that have `[JsonIgnore]` or a converter;
- a record that is printed, logged, interpolated or added to a string: its public members, unless it has a `ToString` of its own;
- the parameters and the result of a handler given to `MapGet`, `MapPost` and so on;
- `ApplyConfigurationsFromAssembly` and `AddValidatorsFromAssembly`, when the call names the assembly and has no filter;
- what ASP.NET Core finds by its own conventions, by base class, attribute and shape, and never by the name you chose:
  controllers and their public actions (not `[NonAction]`), page models and their `OnGet`, `OnPostAsync` and so on, view components, tag helpers, components with a route,
  hubs given to `MapHub`, middleware given to `UseMiddleware`, services given to the container; what they take from a request, and what they answer with;
  and properties with `[BindProperty]`, `[Parameter]`, `[Inject]` and the like. A helper method, a hub that nothing maps or a service that nothing adds is still reported;
- xUnit fixtures, and the member that `[MemberData("Name")]` names.

Dead code inside a `.razor` or `.cshtml` file is not reported, but what these files use counts. When the type cannot be told, the finding stays. A use in a test never hides a finding about production.

## Known differences from `dotnet format`

- dncheck names the line in your file. `dotnet format` can name another one when it has already moved the `using` lines above it.
- One `IDE0017` finding can be two lines: the object, and the assignment that belongs inside it.

Not covered:

`IDE0038` (use pattern matching, for `x is T && ((T)x).Y`). `dotnet format` brings its own copy of that rule; the SDK's
analyzers do not have it. The same goes for `IDE0001`, `IDE0002`,
`IDE0003` and `IDE0049` in a repository that turns them on.

## Tests

`tests/run.sh <command>` plants dead code and style problems next to healthy code that only
a framework uses, and compares the answer with `tests/expected.txt`.
`tests/cases.sh <command>` tries the ways an old answer could be repeated, a problem lost, or used code reported.
`tests/soak.sh <seed> <steps> <command>` changes a solution at random: edits, moves, branches, project files, a generator, every other kind of file the compiler gets, killed runs, two at once.
After every step the answer must be, word for word, that of a fresh copy without a memory. The Nix build runs a few steps; run a few hundred after a change to how dncheck remembers.
