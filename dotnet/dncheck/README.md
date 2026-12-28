# dncheck

Lint and dead code for .NET, in one run.

```sh
dncheck                      # check the solution here
dncheck App.slnx --lint      # lint only
dncheck -c Debug             # one configuration: enough after an edit
```

Exit code 0: clean. 1: findings. 2: could not check, and the message says why. 3: the build failed.

It is a real `dotnet build` with a silent analyzer attached. So it is red wherever that build is red, your normal `bin` and `obj` are written, and after an
edit only what changed is compiled again. The compiler's own errors and warnings are printed as always.

It checks every C# project that the solution names, and every project those use. Without a solution it takes what `dotnet build` takes. A project that the build leaves
out is an error, not a silence, and so is an F# or Visual Basic project: dncheck cannot see which C# code it uses.

It checks `Release` and `Debug`, so code inside `#if DEBUG` counts and so does code outside it. With `-c` it checks only what you name, and the last line of every
answer says which. Use one after an edit; use both for a commit and in CI.

### A part of the solution

`dncheck Some.slnf` builds the projects of a solution filter, and those that they use. The projects that the filter leaves out may use this code too, and they are not built. So:

- **Dead code is only looked for in the projects that the filter names.** One that is only built because another needs it is maybe not built for all its target frameworks. Lint looks at all.
- dncheck reads the project files of the whole solution, with what they import and the `Directory.Build` files above them. **In a project that somebody outside the filter uses, directly or through others, only private code is called unused**, and of that no constructor and no property, because a library can use those. A condition on a reference does not matter, and a file that is also compiled outside is not judged at all.
  Lines say which projects and files these are. The last user of a public type may be gone there, and only the whole solution shows it.
- To judge a project completely, put everybody who uses it into the filter, with its tests.
- When a project file does not say plainly what it uses, as in `<ProjectReference Include="$(Needed)" />` or `<Import Project="$(Somewhere)/more.props" />`, the answer about dead code is exit code 2. `--lint` works all the same: it asks nobody else.
- Not seen: a reference that a package or an SDK of your own adds, a `PackageReference` to the package of one of these projects, an outside project whose folder lies above one of these and that compiles its files by the default pattern, and a project that is not in the solution. The solution is the world, also without a filter, and of a single project it is that project.

## Which SDK

It works with .NET SDK 8 (8.0.400 or newer), 9 and 10, and runs inside that SDK's own compiler. So it is made per SDK:

```nix
dncheck.override { dotnetPackage = pkgs.dotnet-sdk_8; }
```

It builds with the `dotnet` on your PATH and with what `global.json` asks for; without one on the PATH, with the SDK it was made with. When that SDK compiles in
another way, or the repository brings its own compiler (`Microsoft.Net.Compilers.Toolset`), dncheck stops with exit code 2.

## How it works

1. `dncheck` runs `dotnet build` with `build/dncheck.targets` attached. The repository needs no setup.
2. Inside the compiler, the analyzer runs the SDK's own style rules, and writes down what the project declares and uses. That goes to `obj/…/<project>.dncheck`.
   It reports nothing, so the assembly is the same, byte for byte.
3. MSBuild asks for that file as it asks for the assembly: missing or old means compile. Its facts count only after the whole build has passed, to its end: a warning can become an error after the compiler is done.
4. MSBuild goes by dates, and a file can come with an old one. So dncheck asks for the full command line of every project, also of those with nothing to compile, and compares the content of
   every file on it with what the facts were made from. The facts also hold the checksum of each source, and the version of each library, that the compiler really read.
   When anything differs, they are thrown away and that project is compiled again. If that does not help, the answer is exit code 2, never "clean".
   A project for files or scripts, whose compile step does nothing, is passed over, and named. A `.cs` file that just lies in its folder does not matter. The answer is exit code 2 when it lists one as `Compile`, when it runs the compiler
   in a step of its own, or when an assembly lies in its `obj` or `bin` or where it puts what it built: then something compiled code that dncheck did not see. An assembly from before the project lost its code counts too, until you delete it.
5. The last step reads the facts of all projects that this build named. **Lint** is every `IDE` rule at suggestion level or higher, as `dotnet format style --severity info` reports it, and the order of `using` lines
   (`IMPORTS`) where `dotnet_sort_system_directives_first` or `dotnet_separate_import_directive_groups` asks for it. As there, a file with `generated_code = true` in `.editorconfig`, with a name like `*.generated.cs` or with an
   `<auto-generated>` comment is not linted. **Dead code** joins what each project declares and uses, and answers twice: with the tests counted, and without them.

A rule that the project itself makes an error (`EnforceCodeStyleInBuild`, `TreatWarningsAsErrors`) stops the build, with exit code 3 and the compiler's own words.

## What it cannot see

- **What other build steps read.** A step of your own, the copying, `.resx` files and NuGet go by dates, as in every `dotnet build` that does not start from nothing. If such a file changes and keeps an old date,
  dncheck and `dotnet build` both miss it until `obj` and `bin` are gone. CI starts from nothing, so it sees it.
- **Slower where MSBuild itself makes errors of warnings:** with `-warnaserror` in `Directory.Build.rsp`, with `MSBuildTreatWarningsAsErrors`, or with `WarningsAsErrors` for a code that is not one of the compiler (`CS`, `CA`, `IDE`, `SYSLIB`) or of NuGet (`NU`).
  A step that has nothing to do does not repeat its warnings, so there dncheck builds everything from nothing, each time, and says so. The usual `TreatWarningsAsErrors` does not cause this.
  dncheck hears of it from C# projects. A hand-written `.proj` that a step of yours starts, and that is strict only in itself, is not seen: its warnings are an error once, and then they are gone until it has something to do again.
- **What a killed build leaves running.** Two runs in one folder wait for each other, and when only dncheck was killed, the next run waits for the build that it left. When that build was killed too, and one of its worker processes still writes, nobody waits for it: the next run can say that the build failed. The run after it is right.
- **A line of the first try can stay on the screen.** When dncheck compiles a project again, a compiler error of the first try can stand above the result, although the second try went well. The findings, the last line and the exit code are those of the second.
- **A file that a rule or a source generator opens by itself**, and not as one of the `AdditionalFiles`: the compiler cannot say which.
- **A repository that switches analyzers off** (`RunAnalyzers`, `RunAnalyzersDuringBuild`): dncheck is one, so it stops with exit code 2 and does not switch them on. `Condition="'$(DnCheckRun)' == ''"` on that setting leaves them on for dncheck only.
- **Whose code is in a file.** A project that uses the assembly of another one by its path, not by a `ProjectReference`, is exit code 2 when that path is the other project's `bin`. A copy elsewhere is taken for a library, and then what only this copy's user needs is called unused.
- **Two builds into one `obj` folder** in one run, such as two target frameworks: exit code 2.
- **A project outside the solution** that uses its code. Without a solution, a project that takes MSBuild's `CustomAfterDirectoryBuildTargets` for itself is missed when no other project refers to it.

## Dead-code rules

The names are JetBrains' own, so filters and `// ReSharper disable` comments keep working:
`UnusedType`, `UnusedMember`, `UnusedMemberInSuper`, `UnusedParameter`, `UnusedParameterInPartialMethod`, `UnusedVariable`,
`UnusedTypeParameter`, `UnusedMethodReturnValue`, `UnusedAutoPropertyAccessor`,
`ClassNeverInstantiated`, `NotAccessedField`, `NotAccessedPositionalProperty`,
`UnassignedField`, `EventNeverSubscribedTo`, `UnusedAnonymousMethodSignature`, `UnusedTupleComponentInReturnValue` and their local variants.

Where it differs from JetBrains on purpose:

- What a serializer, a log line or a framework uses counts as used: see below. JetBrains does not know most of it. In a web service that is about half of what JetBrains names, and it is of these kinds:
  what a response holds, what a request or somebody else's JSON fills, a validator that a scan finds, a class that a library makes for a type argument, and a record that is written to the log.
- Milder than JetBrains: in a type that a library gets as `typeof(Row)` or as an `object`, as in `new XmlSerializer(typeof(Row))`, a property that nobody reads is not reported. The same goes for a type that a library fills and that your code hands to a library again, as in `Publish(order)` or a log line.
  JetBrains reports these. In the type that `System.Text.Json` is told to make, both are silent.
- Milder than JetBrains, too: `x.Count++` and `x.Count += 1` read the property, also when nobody else does. So does `a = x.Last = b`.
- Like JetBrains: an operator that nobody uses is not reported, also in internal code. They come as a set.
- dncheck looks inside your own generic code, and inside a method with a parameter of type `object`; JetBrains does not. What such code does with the value, it does with what each caller gives: see below.
- Stricter than JetBrains: a part of a returned tuple is reported when nobody reads it, also after `await` and where the calls say `Load().Row`. JetBrains only looks at `var (row, _) = Load()`. One call that takes the tuple as a whole keeps all of it, as in `var both = Load()`.
- One place, one finding. A property that is only used through its implementations is named once, and its accessors are not named as well. Of a class that nobody creates the constructors are not named as well.
- A class that nobody uses is named, also when a member of it has `[JsonInclude]`. For JetBrains such a member keeps its class alive.
- A partial constructor or indexer with an unused parameter is named once, at the part with the code. JetBrains names both parts.

As in JetBrains, a method that is given to somebody as a delegate can have unused parameters: the delegate says which there are. And `nameof(x)` is a use of x, except that a positional property must also be read.

`--production 'App*/*.csproj'` (repeatable) names the production projects. Without it,
every project that is not a test project counts. A pattern that matches nothing is an error.

### What a library uses

Code that only a library reaches is not reported where a call in your code hands it over. dncheck knows no package by name. It goes by what the library's method says about itself:

- **it makes one**: a type argument that no argument brings along, as in `DeserializeObject<Row>(text)`, `Query<Row>(sql)` or `Map<Target>(source)`, or `typeof(Row)` given to it. The type counts as created, and its public properties and fields as set, and so do the types inside it.
  Reading them is up to you when the library gives back what it made, as `DeserializeObject` and `Query` do, also in a list, a task or an `out` parameter, and when it is about .NET's settings: `Get<Options>()`, `Bind(options)`, `Configure<Options>(section)`, or a method of a package that answers with an `OptionsBuilder<Options>`. A property that nobody reads is then reported. JetBrains does the same, but is silent for `Get<Options>()` and `Configure<Options>(section)`. A setting with `[Required]` that only the validator looks at is reported, too: nobody uses its value.
  They count as read in every other case, as in `GetCollection<Row>()`, `AddType<Row>()` or a `DbSet<Row>`: the library can store them, or show them to somebody. Only a type that .NET's settings fill stays a setting when another library is told of it, as in `schema.Register<Options>(key)`. And of a type that a library gives, what your code changes counts as read, and all of it when your code also makes one with `new`: a session may store that.
  It counts as read after all when your code hands one on: to a log, or under a type parameter to a library, as in `Publish(order)`, `orders.Insert(order)` and `new Message<Order> { Value = order }`. Generic code cannot name a property, so what it does it does with all of them. JetBrains reports these.
  The same goes for one that your code treats as something wider, and for one whose class it looks through with `typeof(Order).GetProperties()`. After `Animal one = cat` that is where any `Animal` is handed on, and after `(object)order` at once: an `object` can go anywhere.
  Of .NET's own methods only those count that .NET marks as using reflection, such as `Configuration.Get<Options>()`. `Enumerable.Empty<Row>()` creates nothing;
- **it looks at one**: a value that it takes as `object`. Its public properties count as read;
- **it searches one of your assemblies**, as in `RegisterServicesFromAssembly(typeof(Program).Assembly)`: your classes that implement an interface or extend a class of that library count as created, unless the call has a filter.

An object that your code itself makes with `new` counts as read by a library when it goes there as `object`, or under a type parameter of the method and nothing with that type comes back: `Publish(new Order { Id = 1 })`. A method that is named like a check, as `Guard.NotNull(order)`, does not count, nor does a class of a library, as in `new Producer<Order>().Send(order)`: a validator that you wrote could stand behind it.

**Your own code in between** is followed, through all projects. `JsonStore<Order>.Save(order)` reads every property when `Save` or a method that it calls writes its `T` as JSON, compares it, prints it, hands it to a library or goes through `typeof(T).GetProperties()`; behind an interface, too. The same goes for `Send(object body)`. When your code only keeps, counts or wraps the object, nothing is read, and the finding stays.
`Load<Order>(text)` makes one when it calls `JsonSerializer.Deserialize<T>(text)`, and `Add<Service>()` when it calls `services.AddScoped<T>()`, `new T()` or keeps `typeof(T)` for later. A method that only asks for `typeof(T).Name`, or whether something is a `T`, makes none.
`(IPlugin)Activator.CreateInstance(type)` makes each class that implements `IPlugin`: which one it is only shows when the program runs, and a filter before it, on a name or a namespace, is not looked at. `typeof(Caches).GetFields()` reads all public fields. An object behind an interface is read by what it really is where a library takes it as an `object`, or where it goes into the `Extensions` of a `ProblemDetails`. What lies as an `object` in a list or dictionary of .NET counts as read when one such list becomes JSON anywhere. A private field that your code only fills and counts gives nothing away, and there the finding stays. What goes into `method.Invoke(handler, [order])` does not count as JSON, and the method that is called is not looked up: when it has an `object` parameter and writes that as JSON, a property that only this JSON shows is reported.
A search as in `GetTypes().Where(t => t.IsAssignableTo(typeof(IJob)))`, or by an attribute of yours, makes all that it can find. A name counts where it stands as a text, as in `Type.GetType("Lib.Job")` or `typeof(Job).GetMethod("Run")`; one that is put together or comes from a file does not. `Enum.Parse<Colour>(text)`, `(Colour)number` and an enum in something that is made from data use every member of the enum. After `typeof(T).GetProperty("Id")` only that one property counts. For a value that your code first puts away and reads later, the class counts as a whole: one place in it that writes its list as JSON is enough for all that was put into any list of it. And behind an interface of yours can stand each class that implements it.

Of a class with several constructors, those count as called that the library can take. `where T : new()` takes the public one without parameters, and .NET's own marks say it for `Activator.CreateInstance`, `AddSingleton<Service>()` or a `DbSet<Row>`: the public ones, say.
A .NET method that is marked as using reflection takes any of them, also one that only writes, as in `JsonSerializer.Serialize(row, typeof(Row))`. JetBrains sees it the same way.
Where nothing says it, the one without parameters is not reported, and the others are judged as if there were no library.

A type argument that goes through a generic method of your own is not followed: there the finding stays, as in JetBrains.

By name dncheck knows .NET, ASP.NET Core and a few conventions:

- a type given to `JsonSerializer.Serialize`, `JsonContent.Create`, `PostAsJsonAsync`, `TypedResults.Ok` and the like: its public properties, and theirs, without those that have `[JsonIgnore]` or a converter;
- a record that is printed, logged, interpolated or added to a string: its public members, unless it has a `ToString` of its own;
- a record that is compared, by `==`, `Equals`, as a key, in a set, or by `Distinct` and the like: all that it stores, unless it has an `Equals` of its own;
- the parameters and the result of a handler given to `MapGet`, `MapPost` and so on;
- `ApplyConfigurationsFromAssembly` and `AddValidatorsFromAssembly`, when the call names the assembly and has no filter;
- the search of a container, `RegisterAssemblyTypes` (Autofac) and `FromAssemblyOf<T>` (Scrutor): every class there that implements an interface of yours counts as created. A filter in a call behind it is not looked at;
- what ASP.NET Core finds by its own conventions: base class, attribute and shape. Like ASP.NET Core it also takes a public class for a controller or view component when its name ends in `Controller` or `ViewComponent`, but only in a project that uses MVC.
  A public method of a controller is an action, also without `[HttpGet]`, unless it is static, has `[NonAction]`, or belongs to an `[ApiController]` with no route on the class or the method.
  A controller base class that is not abstract is a controller to ASP.NET Core, and so here.
  Used are: controllers and their actions, page models and their `OnGet`, `OnPostAsync` and so on, view components, tag helpers, components with a route,
  hubs given to `MapHub`, middleware given to `UseMiddleware`, services given to the container; what they take from a request, and what they answer with;
  and properties with `[BindProperty]`, `[Parameter]`, `[Inject]` and the like. A helper method, a hub that nothing maps or a service that nothing adds is still reported;
- what an attribute of a test framework names, such as `[assembly: AssemblyFixture(typeof(World))]`, and xUnit's `IClassFixture<World>`: the framework makes one, and sets and reads nothing in it. Also the member that `[MemberData("Name")]` names;
- the fields of a struct with `[InlineArray]` or `[StructLayout]`, the members of an interface with `[ComImport]` or `[GeneratedComInterface]`, and what `[DebuggerDisplay]` shows.

Dead code inside a `.razor` or `.cshtml` file is reported with the line of that file, except for a name in `Context="row"` that nobody uses, which JetBrains does see. Style rules do not look into these files. When the type cannot be told, the finding stays. A use in a test never hides a finding about production.

## Known differences from `dotnet format`

- dncheck names the line in your file. `dotnet format` can name another one when it has already moved the `using` lines above it.
- One `IDE0017` finding can be two lines: the object, and the assignment that belongs inside it.

Not covered:

`IDE0001`, `IDE0002`, `IDE0003`, `IDE0049` and `JSON002`, in a repository that turns them on. `dotnet format` brings its own copy of these rules; the SDK's
analyzers do not have them. The same goes for `IDE0038`, but that one is on by default, so dncheck takes it from there.

## Tests

- `tests/run.sh <command>` plants dead code and style problems next to healthy code that only a framework uses, and compares the answer with `tests/expected.txt`.
- `tests/cases.sh <command>` tries the ways an old answer could be repeated, a problem lost, or used code reported.
  For the dead-code rules it takes `tests/rules`: behind each line stands what JetBrains itself says about it.
- `tests/soak.sh <seed> <steps> <command>` changes a solution at random: edits, old dates, moves, branches, project files, a generator, every other kind of file the compiler gets, killed runs, two at once.
  After every step the answer must be, word for word, that of a fresh copy, and red exactly when a build of that copy is red.
- `tests/edits` makes C# solutions up and changes them: types, inheritance, interfaces, partial classes, shared files. It is the proof for a look at only what an edit can change, which dncheck does not offer yet.
