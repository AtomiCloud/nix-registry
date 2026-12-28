#!/usr/bin/env bash
# cases.sh <command that starts dncheck>: ways an old answer could be repeated, a problem lost, or used code reported.
# Each case is a function on its own two-project solution: App calls Lib. ONLY='name name' runs some of them, and PART=2/3 the second of three parts, for as many machines.
# shellcheck disable=SC2154 # setup.sh sets sdk, net and sln
set -euo pipefail
work="$(cd "$(mktemp -d)" && pwd -P)"
export MSBUILDDISABLENODEREUSE=1
# A compiler server of its own, so that nobody else's is asked.
export SharedCompilationId="${SharedCompilationId:-dncheck-cases-$$}"
dncheck=("$@")
here="$(cd "$(dirname "$0")" && pwd)"
# shellcheck source=/dev/null
source "$here/setup.sh"

# want <exit code> <text the output must have, or !text it must not have> <arguments>
want() {
  local code=0 expected="$1" text="$2"
  shift 2
  "${dncheck[@]}" "$@" >"$out" 2>&1 || code=$?
  echo "--- $* -> $code" && cat "$out"
  [ "$code" -eq "$expected" ] || fail "wanted exit $expected, got $code"
  case "$text" in
  !*) ! grep -q -- "${text#!}" "$out" || fail "did not want: ${text#!}" ;;
  *) grep -q -- "$text" "$out" || fail "wanted: $text" ;;
  esac
}
fail() { echo "FAILED at line ${BASH_LINENO[1]}: $1" && exit 1; }
# compiled <project>...: those, and no others, are compiled by what comes after `since`.
since() { sleep 0.1 && touch "$out.since" && sleep 0.1; }
compiled() {
  local got
  got="$(find . -name '*.dncheck' -newer "$out.since" | sed 's|.*/||; s|\.dncheck$||' | sort -u | tr '\n' ' ')"
  [ "$got" = "${*:+$* }" ] || fail "compiled '$got', wanted '$*'"
}
green() { want 0 "no issues found" "${@:-.}"; }

lib() { printf 'namespace Lib;\n\npublic static class Calc\n{\n    public static int One() => %s;\n}\n' "$1" >src/Lib/Calc.cs; }
dead() { printf 'namespace %s;\n\npublic class %s;\n' "$2" "$3" >"$1"; }
style() { printf 'namespace Lib;\n\npublic static class Calc\n{\n    private static int counter = 1;\n    public static int One() => counter;\n}\n' >src/Lib/Calc.cs; }
# Git Bash copies instead of linking, unless Windows lets it.
no_links() { ! ln -s . "$work/link.$1" 2>/dev/null || [ ! -L "$work/link.$1" ]; }
old() { touch -t 202001010000 "$@"; }
# Not where a locked file can be read all the same: on Windows, and as root.
no_locks() { echo x >"$work/lock.$1" && chmod 000 "$work/lock.$1" && cat "$work/lock.$1" >/dev/null 2>&1; }
warned() { printf 'namespace Lib;\n\npublic static class Calc\n{\n#warning later\n    public static int One() => 1;\n}\n' >src/Lib/Calc.cs; }
strict() { echo "<Project><PropertyGroup><TreatWarningsAsErrors>$1</TreatWarningsAsErrors></PropertyGroup></Project>" >"$2"; }
imports() { project src/Lib/Lib.csproj '' "</ItemGroup><Import Project=\"$1\" />${2:-}<ItemGroup>"; }

skipped_folder() {
  mkdir src/Lib/reports && lib 'reports.R.X()'
  printf 'namespace Lib.reports;\n\ninternal static class R\n{\n    public static int X() => 1;\n}\n' >src/Lib/reports/R.cs
  green
  echo broken >>src/Lib/reports/R.cs
  want 3 'build failed' .
}

file_outside_root() {
  mkdir ws shared && mv src "all.$sln" ws/
  printf 'namespace Lib;\n\npublic static class S\n{\n    public static int X() => 1;\n}\n' >shared/S.cs
  (cd ws && lib 'S.X()' && project src/Lib/Lib.csproj '' '<Compile Include="../../../shared/S.cs" />')
  green ws
  echo broken >>shared/S.cs
  want 3 'build failed' ws
}

settings_outside_root() {
  mkdir ws && mv src "all.$sln" ws/
  green ws
  settings '<LangVersion>nonsense</LangVersion>'
  old Directory.Build.props
  want 3 'build failed' ws
  settings
  green ws
  printf '[*.cs]\ncsharp_style_namespace_declarations = block_scoped:warning\ndotnet_diagnostic.IDE0160.severity = warning\n' >.editorconfig
  old .editorconfig
  want 1 IDE0160 ws --lint
}

solution_elsewhere() {
  mkdir sln && mv src/App sln/App
  project sln/App/App.csproj '<OutputType>Exe</OutputType>' '<ProjectReference Include="../../src/Lib/Lib.csproj" />'
  solution sln/all App/App.csproj ../src/Lib/Lib.csproj
  green "sln/all.$sln"
  dead src/Lib/Dead.cs Lib Dead
  want 1 "'Dead' is never used" "sln/all.$sln"
  echo broken >>src/Lib/Dead.cs
  want 3 'build failed' "sln/all.$sln"
}

project_left_out() {
  solution all src/App/App.csproj src/Lib/Lib.csproj !src/Alone/Alone.csproj
  mkdir src/Alone && project src/Alone/Alone.csproj '' && dead src/Alone/Dead.cs Alone Dead
  want 2 'Alone.csproj left no facts' .
}

project_not_in_solution() {
  mkdir -p samples/S && project samples/S/S.csproj '' && dead samples/S/Dead.cs S Dead
  green "all.$sln"
}

no_reference_assembly() {
  project src/Lib/Lib.csproj '<ProduceReferenceAssembly>false</ProduceReferenceAssembly>'
  green
  printf 'namespace Lib;\n\npublic static class Calc\n{\n    public static int Uno() => 1;\n}\n' >src/Lib/Calc.cs
  want 3 "definition for 'One'" .
}

generator_edit() {
  generator Two true && lib 'Made.Two()'
  green
  sed 's/Two()/Three()/' src/Gen/G.cs >"$work/g.txt" && cat "$work/g.txt" >src/Gen/G.cs
  want 3 "definition for 'Two'" .
}

# The real compiler runs it, so it cannot tell that dncheck is there.
generator_gives_nothing() {
  generator Two 'AppDomain.CurrentDomain.FriendlyName != "dncheck"' && lib 'Made.Two()'
  green . --dead-code
}

sees_a_moved_file() {
  dead dead.txt Lib Dead && old dead.txt
  green
  mv dead.txt src/Lib/Dead.cs
  want 1 "'Dead' is never used" .
}

sees_a_deleted_file() {
  green . --lint
  mv src/Lib/Calc.cs calc.txt
  want 3 'build failed' . --lint
}

sees_an_import() {
  settings '' '<Import Project="common.xml" />'
  echo '<Project />' >common.xml
  green
  echo '<Project><PropertyGroup><LangVersion>nonsense</LangVersion></PropertyGroup></Project>' >common.xml
  old common.xml
  want 3 'build failed' .
}

two_questions() {
  dead src/Lib/Dead.cs Lib Dead
  want 1 "'Dead' is never used" .
  mv src/Lib/Dead.cs dead.txt
  green . --lint
  mv dead.txt src/Lib/Dead.cs
  echo '// edit' >>src/Lib/Calc.cs
  want 1 "'Dead' is never used" .
}

failed_compile_keeps_no_log() {
  style
  want 1 IDE0044 . --lint
  cp -p src/Lib/Calc.cs calc.txt
  echo broken >>src/Lib/Calc.cs
  want 3 'build failed' . --lint
  mv calc.txt src/Lib/Calc.cs
  echo '// edit' >>src/App/Program.cs
  want 1 IDE0044 . --lint
}

failed_build_keeps_no_log() {
  style
  want 1 IDE0044 . --lint
  cp -p src/Lib/Calc.cs calc.txt
  echo broken >>src/Lib/Calc.cs && echo '// new' >src/Lib/New.cs
  want 3 'build failed' . --lint
  mv calc.txt src/Lib/Calc.cs
  want 1 IDE0044 . --lint
}

own_error_log() {
  green
  # shellcheck disable=SC2016 # MSBuild reads the variable
  settings '<ErrorLog>$(MSBuildProjectDirectory)/obj/mine.sarif</ErrorLog>'
  style
  want 1 IDE0044 .
}

analyzers_off() {
  settings '<RunAnalyzers>false</RunAnalyzers>'
  style
  want 2 'switches analyzers off' . --lint
  settings && echo '-p:RunAnalyzers=false' >Directory.Build.rsp
  want 2 'switches analyzers off' . --lint
  rm Directory.Build.rsp
  want 1 IDE0044 . --lint
}

links() {
  no_links links && return 0
  mkdir "$work/links.out" && ln -s "$work/links.out" src/Lib/linked
  dead "$work/links.txt" Lib.linked Dead && cp "$work/links.txt" "$work/one.cs"
  printf 'namespace Lib.linked;\n\npublic static class L\n{\n    public static int X() => 1;\n}\n' >"$work/links.out/L.cs"
  lib 'linked.L.X()'
  green
  mv "$work/links.txt" "$work/links.out/Dead.cs"
  want 1 "'Dead' is never used" .
  rm "$work/links.out/Dead.cs"
  echo '// one' >"$work/one.cs" && ln -s "$work/one.cs" src/Lib/One.cs
  green
  echo broken >>"$work/one.cs"
  want 3 'build failed' .
}

link_cycle() {
  no_links link_cycle && return 0
  ln -s .. src/Lib/loop && ln -s ../.. src/App/loop
  project src/Lib/Lib.csproj '<EnableDefaultCompileItems>false</EnableDefaultCompileItems>' '<Compile Include="*.cs" />'
  project src/App/App.csproj '<OutputType>Exe</OutputType><EnableDefaultCompileItems>false</EnableDefaultCompileItems>' '<Compile Include="*.cs" /><ProjectReference Include="../Lib/Lib.csproj" />'
  green
  green
}

under_a_folder_named_obj() {
  mkdir -p obj/x && mv src "all.$sln" obj/x/
  dead obj/x/src/Lib/Dead.cs Lib Dead
  want 1 "'Dead' is never used" obj/x
}

resharper_restore() {
  printf 'namespace Lib;\n\n// ReSharper disable UnusedType.Global\npublic class Wanted;\n// ReSharper restore UnusedType.Global\npublic class Unwanted;\n// ReSharper disable once UnusedType.Global\npublic class Once;\n' >src/Lib/Dead.cs
  want 1 "'Unwanted' is never used" . --dead-code
  ! grep -q "'Wanted'\|'Once'" "$out" || fail 'a disabled rule was reported'
}

# Every comment of a block counts, not only the lowest. One behind code is no block.
resharper_stacked() {
  printf 'namespace Lib;\n\n// ReSharper disable once UnusedType.Global\n// ReSharper disable once ClassNeverInstantiated.Global\npublic class Once;\n// ReSharper disable once UnusedType.Global\n\npublic class Apart;\n' >src/Lib/Dead.cs
  want 1 "'Apart' is never used" . --dead-code
  ! grep -q "'Once'" "$out" || fail 'the upper one of two comments was not honoured'
  printf 'namespace Lib;\n\npublic class One; // ReSharper disable once UnusedType.Global\npublic class Two; // ReSharper disable once ClassNeverInstantiated.Global\npublic class Three;\n' >src/Lib/Dead.cs
  want 1 "'Three' is never used" . --dead-code
}

# Operators come as a set, so an unused one is no finding. A method beside them is, and so is a parameter that an operator ignores.
unused_operators() {
  cat >src/Lib/Money.cs <<'CS'
namespace Lib;

public readonly struct Money(int value)
{
    public int Value { get; } = value;

    public static bool operator ==(Money a, Money b) => a.Value == b.Value;

    public static bool operator !=(Money a, Money b) => a.Value != b.Value;

    public static Money operator +(Money a, Money b) => new(a.Value + b.Value);

    public static Money operator -(Money a, Money ignored) => a;

    public static implicit operator Money(int value) => new(value);

    public static explicit operator int(Money a) => a.Value;

    public static Money Doubled(Money a) => new(a.Value * 2);

    public override bool Equals(object? obj) => obj is Money other && this.Value == other.Value;

    public override int GetHashCode() => this.Value;
}
CS
  lib 'new Money(1).Value'
  want 1 "Method 'Doubled' is never used" . --dead-code
  grep -q "Parameter 'ignored' is never used" "$out" || fail 'an unused parameter of an operator was missed'
  ! grep -q "'op_" "$out" || fail 'an unused operator was reported'
}

# An interface can make what it inherits abstract again. Nothing implements that member, and nobody can call it.
abstract_again() {
  cat >src/Lib/Again.cs <<'CS'
using System;

namespace Lib;

public interface IOne
{
    int Size { get; }

    event Action Done;

    static abstract int Count();

    int Go(int x);

    int Went() => 1;
}

public interface ITwo : IOne
{
    abstract int IOne.Size { get; }

    abstract event Action IOne.Done;

    static abstract int IOne.Count();

    abstract int IOne.Go(int x);

    abstract int IOne.Went();
}

public sealed class Both : ITwo
{
    public event Action? Done;

    public int Size => 1;

    public static int Count() => 2;

    public int Go(int x)
    {
        this.Done?.Invoke();
        return x;
    }

    public int Went() => 3;
}

public static class Again
{
    public static int All()
    {
        ITwo two = new Both();
        two.Done += () => { };

        return two.Size + two.Go(1) + two.Went() + Of<Both>();
    }

    private static int Of<T>() where T : ITwo => T.Count();
}
CS
  lib 'Again.All()'
  want 0 'no issues found' . --dead-code
}

# What an implementation does with a parameter or a type parameter is why the contract has it.
parameters_of_a_contract() {
  cat >src/Lib/Book.cs <<'CS'
using System;

namespace Lib;

public interface IBook
{
    string Add<TPlain>();

    string Hide<TExplicit>(string explicitly);

    string Given<TDefault>() => "";

    string Drop<TNever>(string never);
}

public interface IElsewhere
{
    string Far<TFar>(string far);
}

public interface IShelf : IBook;

public interface IMade<TSelf> where TSelf : IMade<TSelf>
{
    static abstract string Name<TStatic>();
}

public class Page
{
    public string Add<T>() => typeof(T).Name;

    public virtual string Turn<TVirtual>() => "";

    public virtual string Tear<TNeverEither>() => "";
}

public abstract class Cover : Page
{
    public abstract string Put<TAbstract>();
}

public sealed class Book : Cover, IShelf, IMade<Book>, IDisposable
{
    public static string Name<T>() => typeof(T).Name;

    public string Given<T>() => typeof(T).Name;

    public override string Put<T>() => typeof(T).Name;

    public override string Turn<T>() => typeof(T).Name;

    public override string Tear<T>() => "";

    string IBook.Hide<T>(string text) => text + typeof(T).Name;

    string IBook.Drop<T>(string text) => "";

    void IDisposable.Dispose()
    {
    }
}

public static class Books
{
    public static string Far(IElsewhere elsewhere) => elsewhere.Far<int>("c");

    public static string All()
    {
        using var book = new Book();
        IBook one = book;
        Cover two = book;

        return one.Add<int>() + one.Hide<int>("a") + one.Given<int>() + one.Drop<int>("b") + two.Put<int>() + two.Turn<int>() + two.Tear<int>() + Of<Book>();
    }

    private static string Of<T>() where T : IMade<T> => T.Name<int>();
}
CS
  lib 'Books.All().Length + Books.Far(null!).Length'
  want 1 "Type parameter 'TNever' is never used" . --dead-code
  grep -q "Type parameter 'TNeverEither' is never used" "$out" || fail 'a type parameter that no override uses was missed'
  grep -q "Parameter 'never' is never used" "$out" || fail 'a parameter that no implementation uses was missed'
  [ "$(grep -c 'dead-code/all' "$out")" -eq 3 ] || fail 'something that an implementation uses was reported'
}

extension_block() {
  case "$sdk" in 8.* | 9.*) return 0 ;; esac
  printf 'namespace Lib;\n\npublic static class Ext\n{\n    extension(int x)\n    {\n        public int Alive() => x;\n\n        public int Gone() => x + 1;\n\n        public int GoneToo => x + 2;\n    }\n}\n' >src/Lib/Ext.cs
  lib '1.Alive()'
  want 1 "'Gone' is never used" . --dead-code
  grep -q "'GoneToo' is never used" "$out" || fail 'a dead extension property was missed'
  ! grep -q "'Alive'\|'Ext'" "$out" || fail 'a used extension was reported'
}

glob_without_match() { want 2 "'Srcc/\*' matches no project" . --production 'src/*' --production 'Srcc/*'; }

environment() {
  # shellcheck disable=SC2016 # MSBuild reads the variable
  settings '' '<PropertyGroup Condition="'"'"'$(APP_MODE)'"'"' == '"'"'1'"'"'"><LangVersion>nonsense</LangVersion></PropertyGroup>'
  green
  APP_MODE=1 want 3 'build failed' .
  green
}

same_size_same_time() {
  green
  cp -p src/Lib/Calc.cs calc.txt
  lib x
  touch -r calc.txt src/Lib/Calc.cs
  want 3 'build failed' .
}

space_in_path() {
  mkdir 'src/Lib/My Dir' && lib 'Z.X()'
  project src/Lib/Lib.csproj '<NoWarn>IDE0130</NoWarn>'
  printf 'namespace Lib;\n\npublic static class Z\n{\n    public static int X() => 1;\n}\n' >'src/Lib/My Dir/Z z.cs'
  green
  echo '// edit' >>'src/Lib/My Dir/Z z.cs'
  green
}

docs_and_plain_build() {
  settings '<GenerateDocumentationFile>true</GenerateDocumentationFile><NoWarn>CS1591</NoWarn>'
  dotnet build -c Release -v quiet
  green
  style
  dotnet build -c Release -v quiet
  want 1 IDE0044 .
}

two_frameworks() {
  project src/Lib/Lib.csproj '<TargetFramework></TargetFramework><TargetFrameworks>'"$net;$net"'-windows</TargetFrameworks><EnableWindowsTargeting>true</EnableWindowsTargeting><DisableTransitiveFrameworkReferenceDownloads>true</DisableTransitiveFrameworkReferenceDownloads>'
  green
  project src/Lib/Lib.csproj ''
  echo '// edit' >>src/Lib/Calc.cs
  green
}

pack_on_build() {
  project src/Lib/Lib.csproj '<GeneratePackageOnBuild>true</GeneratePackageOnBuild>'
  green
  green
}

leaves_no_trace() {
  since
  green
  [ -z "$(find . -type f -newer "$out.since" -not -path '*/bin/*' -not -path '*/obj/*')" ] || fail 'something else than build output is new'
}

# With the check attached, the build makes the same files, byte for byte, and the user's own build after it has nothing to do.
own_build_is_untouched() {
  # shellcheck disable=SC2016 # MSBuild reads the variable
  settings '<ErrorLog>$(MSBuildProjectDirectory)/mine.sarif</ErrorLog>'
  sums() { find src -path '*/obj/Release/*' -type f \( -name '*.dll' -o -name '*.pdb' \) -o -name mine.sarif | sort | while read -r file; do echo "$file $(cksum <"$file")"; done; }
  dotnet build -c Release -v quiet && sums >"$out.plain" && [ -s "$out.plain" ]
  rm -r src/*/obj src/*/bin src/*/mine.sarif
  green . -c Release
  sums | diff "$out.plain" - || fail 'the build made something else'
  since
  dotnet build -c Release -v quiet
  [ -z "$(find src -newer "$out.since" -name '*.dll')" ] || fail 'the build after dncheck did it all again'
}

# The project makes its own build stop at a style rule, so this stops there too, with the same words.
warnings_as_errors() {
  settings "<TreatWarningsAsErrors>true</TreatWarningsAsErrors><EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>${1:-}"
  style
  printf '[*.cs]\ndotnet_diagnostic.IDE0044.severity = warning\n' >.editorconfig
  want 3 'error IDE0044' . --lint
  ! dotnet build -c Release -v quiet || fail 'a normal build passed because dncheck ran before it'
}

# CA2211 is a hint by itself, and CA2200 a warning.
other_rules_that_stop_a_build() {
  settings '<TreatWarningsAsErrors>true</TreatWarningsAsErrors><AnalysisLevel>latest</AnalysisLevel>'
  printf 'namespace Lib;\n\npublic static class Calc\n{\n    public static int Zero = 1;\n    public static int One() => Zero;\n}\n' >src/Lib/Calc.cs
  want 0 'no issues' . --lint
  printf 'root = true\n[*.cs]\ndotnet_diagnostic.CA2211.severity = warning\n' >.editorconfig
  want 3 CA2211 . --lint
  settings ''
  want 0 'no issues' . --lint
  printf 'root = true\n[*.cs]\ndotnet_diagnostic.CA2211.severity = error\n' >.editorconfig
  want 3 CA2211 . --lint
  rm .editorconfig
  settings '<TreatWarningsAsErrors>true</TreatWarningsAsErrors>'
  printf 'namespace Lib;\n\npublic static class Calc\n{\n    public static int One()\n    {\n        try\n        {\n            return Math.Abs(1);\n        }\n        catch (OverflowException e)\n        {\n            throw e;\n        }\n    }\n}\n' >src/Lib/Calc.cs
  want 3 CA2200 . --lint
}

# An item names the folder, so only MSBuild knows which ones it looks in.
file_asked_for_by_an_item() {
  mkdir -p parts/a parts/b
  # shellcheck disable=SC2016 # MSBuild reads the variable
  project src/Lib/Lib.csproj '' '<Part Include="a;b" /></ItemGroup><Target Name="Parts" BeforeTargets="CoreCompile"><ItemGroup><Compile Include="$(MSBuildProjectDirectory)/../../parts/%(Part.Identity)/Part.cs" Condition="Exists('"'"'$(MSBuildProjectDirectory)/../../parts/%(Part.Identity)/Part.cs'"'"')" /></ItemGroup></Target><ItemGroup>'
  green
  dead parts/b/Part.cs Lib Dead
  want 1 "'Dead' is never used" .
}

# shellcheck disable=SC2016 # MSBuild reads the variable
warnings_as_errors_in_own_obj() { warnings_as_errors '<BaseIntermediateOutputPath>$(MSBuildProjectDirectory)/made/</BaseIntermediateOutputPath>'; }

same_project_name() {
  mkdir -p other/Lib && project other/Lib/Lib.csproj '<AssemblyName>Other</AssemblyName>' && dead other/Lib/Dead.cs Lib Dead
  project src/App/App.csproj '<OutputType>Exe</OutputType>' '<ProjectReference Include="../Lib/Lib.csproj" /><ProjectReference Include="../../other/Lib/Lib.csproj" />'
  want 1 "'Dead' is never used" .
  grep -q '3 projects' "$out" || fail 'a project was lost'
}

using_order() {
  local code='namespace Lib;\n\npublic static class Calc\n{\n    public static int One() => Math.Max(1, new StringBuilder().Append(CultureInfo.InvariantCulture.LCID).Length);\n}\n'
  # shellcheck disable=SC2059 # the code has line breaks to print
  printf "using System.Text;\nusing System.Globalization;\nusing System;\n\n$code" >src/Lib/Calc.cs
  want 0 '!IMPORTS' . --lint
  printf 'root = true\n[*.cs]\ndotnet_sort_system_directives_first = true\n' >.editorconfig
  want 1 'Calc.cs:1: \[lint\] IMPORTS' . --lint
  # shellcheck disable=SC2059
  printf "using System;\nusing System.Globalization;\nusing System.Text;\n\n$code" >src/Lib/Calc.cs
  want 0 '!IMPORTS' . --lint
}

# As `dotnet format`, for lint only: dead code is reported in these files too.
generated_code() {
  local code='using System.Text;\nusing System;\n\nnamespace Lib.Migrations%s\n{\n    public class First\n    {\n        private int counter = 1;\n        public int One() => counter;\n    }\n}\n'
  local sorted='root = true\n[*.cs]\ndotnet_sort_system_directives_first = true\ndotnet_diagnostic.IDE0161.severity = error\n'
  mkdir -p src/Lib/Migrations/Old
  # shellcheck disable=SC2059 # the code has line breaks to print
  { printf "$code" '' >src/Lib/Migrations/First.cs && printf "$code" .Old >src/Lib/Migrations/Old/First.cs && printf "$sorted" >.editorconfig; }
  want 1 'Old/First.cs:1: \[lint\] IMPORTS' . --lint
  grep -q 'Migrations/First.cs:8: \[lint\] IDE0044' "$out" || fail 'a file without a mark was left out'
  printf '[src/Lib/Migrations/**.cs]\ngenerated_code = true\n' >>.editorconfig
  green . --lint
  want 1 "Migrations/First.cs:6: .*'First' is never used" . --dead-code
  grep -q 'Old/First.cs:6: ' "$out" || fail 'dead code went with the lint'
  # shellcheck disable=SC2059
  printf "${sorted}[src/Lib/Migrations/**.cs]\ngenerated_code = false\n" >.editorconfig
  want 1 'Old/First.cs:1: \[lint\] IMPORTS' . --lint
  # A name or a first comment marks a file too, unless a setting says otherwise.
  # shellcheck disable=SC2059
  { printf "$sorted" >.editorconfig && printf "// <auto-generated />\n$code" '' >src/Lib/Migrations/First.cs && mv src/Lib/Migrations/Old/First.cs src/Lib/Migrations/Old/First.generated.cs; }
  green . --lint
}

debug_asked_for_by_another_name() {
  printf 'namespace Lib;\n\npublic static class Calc\n{\n#if EXTRA\n    private static int counter = 1;\n    public static int One() => counter;\n#else\n    public static int One() => 1;\n#endif\n}\n' >src/Lib/Calc.cs
  green
  local condition
  # shellcheck disable=SC2016 # MSBuild reads the variables
  for condition in '$(ConfigurationName.StartsWith(`Deb`))' '$(OutputPath.Contains(`Debug`))' '$(OutputPath.Contains(Debug))' '!$(OutputPath.Contains(&quot;Release&quot;))'; do
    printf '<Project><PropertyGroup><DefineConstants Condition="%s">$(DefineConstants);EXTRA</DefineConstants></PropertyGroup></Project>\n' "$condition" >Directory.Build.targets
    want 1 'Calc.cs:6: \[lint\] IDE0044' .
    rm Directory.Build.targets
    green
  done
}

debug_only_code() {
  printf 'namespace Lib;\n\npublic static class Calc\n{\n#if DEBUG\n    private static int counter = 1;\n    public static int One() => counter;\n#else\n    public static int One() => 1;\n#endif\n}\n' >src/Lib/Calc.cs
  want 1 'Calc.cs:6: \[lint\] IDE0044' .
  green . -c Release
}

# What Debug builds differently without any `#if`.
debug_only_in_a_project_file() {
  printf 'namespace Lib;\n\npublic static class Calc\n{\n#if EXTRA\n    private static int counter = 1;\n    public static int One() => counter;\n#else\n    public static int One() => 1;\n#endif\n}\n' >src/Lib/Calc.cs
  green
  # shellcheck disable=SC2016 # MSBuild reads the variable
  settings '<DefineConstants Condition="'"'"'$(Configuration)'"'"' == '"'"'Debug'"'"'">$(DefineConstants);EXTRA</DefineConstants>'
  want 1 'Calc.cs:6: \[lint\] IDE0044' .
}

# As in a build: the project that is wrong, and not those that only suffer from it.
the_cause_and_not_what_follows() {
  green
  printf 'namespace Lib;\n\npublic static class Calc\n{\n    public static int Uno() => Missing;\n}\n' >src/Lib/Calc.cs
  want 3 "'Missing' does not exist" .
  ! grep -q "definition for 'One'" "$out" || fail 'App only suffers from it'
}

# Two projects that agree in Debug and in Release, each time on something else.
debug_only_member() {
  printf 'namespace Lib;\n\npublic static class Calc\n{\n#if DEBUG\n    public static int One() => 1;\n#else\n    public static int Two() => 2;\n#endif\n}\n' >src/Lib/Calc.cs
  printf '#if DEBUG\nSystem.Console.WriteLine(Lib.Calc.One());\n#else\nSystem.Console.WriteLine(Lib.Calc.Two());\n#endif\n' >src/App/Program.cs
  green
  printf 'System.Console.WriteLine(Lib.Calc.Two());\n' >src/App/Program.cs
  want 3 'CS0117' .
}

fsharp_project() {
  mkdir src/F && project src/F/F.fsproj '' '<Compile Include="F.fs" /><ProjectReference Include="../Lib/Lib.csproj" />'
  printf 'module F\n\nlet two () = Lib.Calc.One() + 1\n' >src/F/F.fs
  solution all src/App/App.csproj src/Lib/Lib.csproj src/F/F.fsproj
  want 2 'F.fsproj: dncheck reads C# projects only' .
}

old_json_is_removed() {
  green . --json found.json
  [ "$(cat found.json)" = '[]' ] || fail 'no findings were written'
  echo broken >>src/Lib/Calc.cs
  want 3 'build failed' . --json found.json
  [ ! -e found.json ] || fail 'the answer of the last run is still there'
}

environment_in_a_response_file() {
  # Windows alone reads the variable there under any name; elsewhere MSBuild does too, in the percent form.
  echo '-p:LangVersion=%APP_LANG%' >Directory.Build.rsp
  APP_LANG=latest want 0 'no issues' .
  APP_LANG=nonsense want 3 'build failed' .
}

after_a_delete() {
  dead src/Lib/Dead.cs Lib Dead
  want 1 "'Dead' is never used" .
  rm src/Lib/Dead.cs
  green
}

# Only dncheck dies; the build it started goes on.
killed_with_a_build_running() {
  project src/Lib/Lib.csproj '' '</ItemGroup><Target Name="Slow" BeforeTargets="CoreCompile"><WriteLinesToFile File="begun" Lines="begun" /><Exec Command="sleep 4" /></Target><ItemGroup>'
  local left=600
  "${dncheck[@]}" . >"$out.killed" 2>&1 &
  until [ -s src/Lib/begun ] || [ "$((left -= 1))" -eq 0 ]; do sleep 0.1; done
  kill -9 $! && ! wait $!
  dead src/Lib/Dead.cs Lib Dead
  want 1 "'Dead' is never used" .
  grep -q 'its build goes on (process [0-9]*). Waiting for it' "$out" || fail 'did not wait for the build'
  want 1 "!goes on" .
}

# What changes while a run waits for the build of a killed one, that run says.
edited_while_it_waits() {
  local left=600 code=0
  project src/Lib/Lib.csproj '' '</ItemGroup><Target Name="Slow" BeforeTargets="CoreCompile"><WriteLinesToFile File="begun" Lines="begun" /><Exec Command="sleep 6" /></Target><ItemGroup>'
  "${dncheck[@]}" . >"$out.killed" 2>&1 &
  until [ -s src/Lib/begun ] || [ "$((left -= 1))" -eq 0 ]; do sleep 0.1; done
  kill -9 $! && ! wait $!
  "${dncheck[@]}" . >"$out" 2>&1 &
  until grep -q 'Waiting for it' "$out" || [ "$((left -= 1))" -le 0 ]; do sleep 0.1; done
  dead src/Lib/Dead.cs Lib Dead && old src/Lib/Dead.cs
  wait $! || code=$?
  cat "$out"
  [ "$code" -eq 1 ] || fail "wanted exit 1, got $code"
  grep -q 'Waiting for it' "$out" || fail 'did not wait for the build'
  grep -q "'Dead' is never used" "$out" || fail 'did not see the edit'
}

# A build that has ended is not waited for: neither when nobody has taken note of its end, as in many containers, nor when another process has its number now.
no_build_to_wait_for() {
  local lock ticks holder
  mkdir locks && export TMPDIR="$PWD/locks" TMP="$PWD/locks" TEMP="$PWD/locks"
  green . --lint
  lock="$(find locks -name 'dncheck-*.lock')" && ticks="$(cut -d' ' -f2 "$lock")"
  echo "$$ $((ticks - 36000000000))" >"$lock"
  want 0 '!goes on' . --lint
  local text
  for text in '' "$$" "$$ " "$$ x" "$$ 99999999999999999999" "$$ 9223372036854775807" "99999999999 $ticks" 'an old form'; do
    printf '%s' "$text" >"$lock"
    want 0 '!goes on' . --lint
  done
  [ -r /proc/self/stat ] || return 0
  bash -c 'sleep 0.1 & echo $! >ended && exec sleep 60' &
  holder=$! && sleep 1
  echo "$(cat ended) $(((62135596800 + $(date +%s)) * 10000000))" >"$lock"
  want 0 '!goes on' . --lint
  kill "$holder"
}

output_of_another_state() {
  # shellcheck disable=SC2016 # MSBuild reads the variable
  project src/Lib/Lib.csproj '' '</ItemGroup><Target Name="Make" BeforeTargets="CoreCompile" Inputs="made.txt" Outputs="$(IntermediateOutputPath)Made.cs"><Copy SourceFiles="made.txt" DestinationFiles="$(IntermediateOutputPath)Made.cs" /></Target><Target Name="Add" BeforeTargets="CoreCompile"><ItemGroup><Compile Include="$(IntermediateOutputPath)Made.cs" /></ItemGroup></Target><ItemGroup>'
  lib 'Made.A()'
  printf 'namespace Lib;\n\npublic static class Made\n{\n    public static int A() => 1;\n}\n' >src/Lib/made.txt
  old src/Lib/made.txt
  dotnet build -c Release -v quiet
  green
  sed 's/A()/B()/' src/Lib/made.txt >"$work/made" && cat "$work/made" >src/Lib/made.txt && old src/Lib/made.txt
  if ! dotnet build -c Release -v quiet || ! dotnet build -c Debug -v quiet; then fail 'the build sees it now, so this must be red too'; fi
  green
  rm -r src/Lib/obj
  want 3 'build failed' .
}

missing_sdk() {
  echo '{ "sdk": { "version": "1.0.0", "rollForward": "disable" } }' >global.json
  want 3 'build failed' .
  rm global.json
  green
}

# The compiler of an SDK that is older than the one dncheck was made with cannot load it. That stops the build.
other_sdk() {
  # Windows only starts a real program under that name.
  [ -z "$(command -v cygpath)" ] && [ -n "${OTHER_SDK:-}" ] || return 0
  settings && sed "s/$net/net$("$OTHER_SDK/dotnet" --version | cut -d. -f1-2)/" Directory.Build.props >"$work/other.props" && cat "$work/other.props" >Directory.Build.props
  style
  PATH="$OTHER_SDK:$PATH" DOTNET_ROOT="$OTHER_SDK" want "${OTHER_WANT:-3}" "${OTHER_TEXT:-build failed}" .
}

bad_doc_comment() {
  settings '<TreatWarningsAsErrors>true</TreatWarningsAsErrors>'
  printf 'namespace Lib;\n\n/// <summary>See <typeparamref name="T"/> and <paramref name="x"/>, <see cref="Gone(int"/>.</summary>\npublic static class Calc\n{\n    /// <summary>&bad;</summary>\n    /// <param name="q">None.</param>\n    public static int One() => 1;\n}\n' >src/Lib/Calc.cs
  green
}

style_rule_as_error() {
  settings '<TreatWarningsAsErrors>true</TreatWarningsAsErrors>'
  style && dead src/Lib/Dead.cs Lib Dead
  printf '[*.cs]\ndotnet_diagnostic.IDE0044.severity = warning\n' >.editorconfig
  want 1 'Calc.cs:5: \[lint\] IDE0044' .
  grep -q "'Dead' is never used" "$out" || fail 'dead code was not checked'
  printf '[*.cs]\ndotnet_diagnostic.IDE0044.severity = error\n' >.editorconfig
  want 1 'Calc.cs:5: \[lint\] IDE0044' .
}

one_edit_compiles_one_project() {
  green
  echo "// edit" >>src/Lib/Calc.cs
  since
  green
  compiled Lib
  since
  green
  compiled
}

internals() {
  project src/Lib/Lib.csproj '' '<InternalsVisibleTo Include="App" />'
  printf 'namespace Lib;\n\ninternal static class Calc\n{\n    public static int One() => 1;\n}\n' >src/Lib/Calc.cs
  green
  printf 'namespace Lib;\n\ninternal static class Calc\n{\n    public static int Uno() => 1;\n}\n' >src/Lib/Calc.cs
  want 3 "definition for 'One'" .
}

edited_while_running() {
  local here
  here="$(native "$PWD")"
  settings '' '<Target Name="Race" AfterTargets="CoreCompile" Condition="Exists('"'$here/once'"')"><Delete Files="'"$here/once"'" /><WriteLinesToFile File="'"$here/src/Lib/Calc.cs"'" Lines="broken" /></Target>'
  green
  touch once && project src/Lib/Lib.csproj '<NoWarn>CS0001</NoWarn>'
  want 3 'build failed' . --lint
}

two_at_once() {
  dead src/Lib/Dead.cs Lib Dead
  "${dncheck[@]}" . >"$out.2" 2>&1 &
  want 1 "'Dead' is never used" .
  ! wait $! || fail 'the other run found nothing'
  grep -q "'Dead' is never used" "$out.2"
}

# building <what to do>...: does that when MSBuild has begun, and goes on. The exit code is in $code, the text in $out.
building() {
  local running waited=0
  code=0
  since
  "${dncheck[@]}" . >"$out" 2>&1 &
  running=$!
  until [ -n "$(find . -name project.assets.json -newer "$out.since" 2>/dev/null)" ] || [ "$waited" -gt 600 ]; do sleep 0.05 && waited=$((waited + 1)); done
  "$@"
  wait "$running" || code=$?
  sed 's/^/     /' "$out"
}

# An edit during the run: that run, or else the next one, says so. Also when the edit has an old date.
edit_while_it_builds() {
  # shellcheck disable=SC2329 # Called by its name.
  edit() { dead src/Lib/Dead.cs Lib Dead && old src/Lib/Dead.cs; }
  building edit
  [ "$code" -le 2 ] || fail "wanted an answer, got $code"
  want 1 "'Dead' is never used" .
}

# While MSBuild looks for sources one is not there, and then it is back as it was. The next run must not believe the first.
away_for_a_moment() {
  mkdir src/Lib/Models && dead src/Lib/Models/Dead.cs Lib.Models Dead && old src/Lib/Models/Dead.cs src/Lib/Models && sleep 1
  local what
  for what in src/Lib/Models/Dead.cs src/Lib/Models; do
    rm -rf src/*/obj src/*/bin && mv "$what" "$work/${FUNCNAME[0]}.away"
    # shellcheck disable=SC2329 # Called by its name.
    back() { sleep 2 && mv "$work/away_for_a_moment.away" "$what"; }
    building back
    want 1 "'Dead' is never used" .
  done
}

source_swapped_for_the_build() {
  local here
  here="$(native "$PWD")"
  style && cp src/Lib/Calc.cs dirty.txt && lib 1 && cp src/Lib/Calc.cs clean.txt && style
  project src/Lib/Lib.csproj '' '</ItemGroup><Target Name="Swap" BeforeTargets="CoreCompile"><Copy SourceFiles="'"$here/clean.txt"'" DestinationFiles="'"$here/src/Lib/Calc.cs"'" /></Target><Target Name="Back" AfterTargets="CoreCompile"><Copy SourceFiles="'"$here/dirty.txt"'" DestinationFiles="'"$here/src/Lib/Calc.cs"'" /></Target><ItemGroup>'
  want 2 'Did a file change while this ran' . --lint
  want 2 'Did a file change while this ran' . --lint
}

new_file_for_an_outside_pattern() {
  mkdir ws shared && mv src "all.$sln" ws/
  # shellcheck disable=SC2016 # MSBuild reads the variable
  (cd ws && project src/Lib/Lib.csproj '<Outside>../../../shared</Outside>' '<Compile Include="$(Outside)/**/*.cs" />')
  green ws
  mkdir shared/deep && dead shared/deep/Dead.cs Lib Dead && old shared/deep/Dead.cs shared/deep
  want 1 "'Dead' is never used" ws
}

new_file_that_a_condition_asks_for() {
  mkdir ws && mv src "all.$sln" ws/
  (cd ws && project src/Lib/Lib.csproj '' '</ItemGroup><Import Project="../../../more.xml" Condition="Exists('"'../../../more.xml'"')" /><ItemGroup>')
  green ws
  echo '<Project><PropertyGroup><LangVersion>nonsense</LangVersion></PropertyGroup></Project>' >more.xml && old more.xml
  want 3 'build failed' ws
}

pattern_that_cannot_be_followed() {
  mkdir shared
  # shellcheck disable=SC2016 # MSBuild reads the variable
  project src/Lib/Lib.csproj '' '<Compile Include="$([System.IO.Path]::GetFullPath('"'"'$(MSBuildProjectDirectory)/../../shared'"'"'))/*.cs" />'
  green
  dead shared/Dead.cs Lib Dead
  want 1 "'Dead' is never used" .
}

# Stars that name no C# file, so a new one needs no build; and a folder that is taken out, so it does.
file_added_beside_other_patterns() {
  # shellcheck disable=SC2016 # MSBuild reads the variable
  settings '<Words>$([System.Text.RegularExpressions.Regex]::Replace('"'a (b)'"', '"'^.*\\s'"', '"''"').Trim())</Words>' '<ItemGroup><Data Include="data/*.json" /></ItemGroup><Target Name="Note"><Message Text="is it new?" /></Target>'
  project src/Lib/Lib.csproj '' '<Compile Remove="skipped/**" />'
  green
  dead src/Lib/Dead.cs Lib Dead
  want 1 "'Dead' is never used" .
  mkdir src/Lib/skipped && dead src/Lib/skipped/Skip.cs Lib Skip
  want 1 '!Skip' .
  rm src/Lib/Dead.cs
  green
}

file_added_while_running() {
  local here
  here="$(native "$PWD")"
  settings '' '<Target Name="Race" AfterTargets="CoreCompile" Condition="Exists('"'$here/once'"')"><Delete Files="'"$here/once"'" /><WriteLinesToFile File="'"$here/src/App/Late.cs"'" Lines="namespace App%3B public class Late%3B" /></Target>'
  touch once
  want 1 "'Late' is never used" .
}

# A file that every build changes is no reason to go on forever.
never_still() {
  local here
  here="$(native "$PWD")"
  # shellcheck disable=SC2016 # MSBuild reads the expression
  settings '' '<Target Name="Race" AfterTargets="CoreCompile"><WriteLinesToFile File="'"$here/src/App/more.props"'" Lines="&lt;Project&gt;&lt;!-- $([System.Guid]::NewGuid()) --&gt;&lt;/Project&gt;" Overwrite="true" /></Target>'
  green
  dead src/Lib/Dead.cs Lib Dead
  want 1 "'Dead' is never used" .
}

large_file() {
  {
    printf 'namespace Lib;\n\npublic static class Calc\n{\n    private static readonly int counter = 1;\n    public static int One() => counter;\n}\n'
    head -c 9000000 /dev/zero | tr '\0' ' '
  } >src/Lib/Calc.cs
  green . --lint
  cp -p src/Lib/Calc.cs large.txt
  sed 's/static readonly int counter/static          int counter/' large.txt >src/Lib/Calc.cs && touch -r large.txt src/Lib/Calc.cs
  want 1 IDE0044 . --lint
}

second_main() {
  printf 'return Lib.Calc.One();\n' >src/App/Program.cs
  printf 'namespace App;\n\npublic static class Other\n{\n    public static int Main() => 1;\n}\n' >src/App/Other.cs
  project src/App/App.csproj '<OutputType>Exe</OutputType><NoWarn>CS7022</NoWarn>' '<ProjectReference Include="../Lib/Lib.csproj" />'
  want 1 "'Other' is never used" . --dead-code
}

partial_type_per_framework() {
  project src/Lib/Lib.csproj '<TargetFramework></TargetFramework><TargetFrameworks>'"$net;$net"'-windows</TargetFrameworks><EnableWindowsTargeting>true</EnableWindowsTargeting><DisableTransitiveFrameworkReferenceDownloads>true</DisableTransitiveFrameworkReferenceDownloads>'
  printf '#if WINDOWS\nnamespace Lib;\n\npublic partial class Widget;\n#endif\n' >src/Lib/A.cs
  printf 'namespace Lib;\n\npublic partial class Widget\n{\n    public int Value() => 42;\n}\n' >src/Lib/B.cs
  printf 'namespace Lib;\n\npublic static class Calc\n{\n#if WINDOWS\n    public static int One() => new Widget().Value();\n#else\n    public static int One() => 1;\n#endif\n}\n' >src/Lib/Calc.cs
  green . --dead-code
}

# Rules that dncheck skips as long as nothing asks for them.
slow_rules() {
  printf 'using System.Text;\n\nnamespace Lib;\n\npublic static class Calc\n{\n    private static readonly string name = "a";\n    public static string Name => name;\n    public static int One()\n    {\n        var  one = (int)1;\n        return one + Name!.Length;\n    }\n}\n' >src/Lib/Calc.cs
  want 0 'no issues' . --lint
  printf 'root = true\n[*.cs]\ncsharp_style_var_for_built_in_types = false:suggestion\ndotnet_style_prefer_auto_properties = true:suggestion\ndotnet_diagnostic.IDE0004.severity = warning\ndotnet_diagnostic.IDE0055.severity = suggestion\n' >.editorconfig
  want 1 'Calc.cs:11: \[lint\] IDE0004' . --lint
  want 1 'Calc.cs:11: \[lint\] IDE0055' . --lint
  want 1 'Calc.cs:11: \[lint\] IDE0008' . --lint
  want 1 'Calc.cs:7: \[lint\] IDE0032' . --lint
}

# The SDK's analyzers do not have this one, only `dotnet format` does.
cast_after_a_check() {
  casts() { printf 'namespace Lib;\n\npublic static class Calc\n{\n    private static readonly object Given = "a";\n\n    public static int One() => %s ? 1 : 2;\n}\n' "$1" >src/Lib/Calc.cs; }
  casts 'Given is string && ((string)Given).Length > 0'
  want 1 'Calc.cs:7: \[lint\] IDE0038' . --lint
  [ "$(grep -c '\[lint\]' "$out")" -eq 1 ] || fail 'one place, one finding'
  casts 'Given is string && ((System.IComparable)Given).CompareTo("b") > 0'
  green . --lint
  casts 'Given is string && ((string)Given).Length > 0'
  printf '[*.cs]\ndotnet_diagnostic.IDE0038.severity = none\n' >.editorconfig
  green . --lint
  printf '[*.cs]\ncsharp_style_pattern_matching_over_is_with_cast_check = false\n' >.editorconfig
  green . --lint
  printf '[*.cs]\ndotnet_diagnostic.IDE0038.severity = error\n' >.editorconfig
  want 1 'Calc.cs:7: \[lint\] IDE0038' . --lint
}

all_style_rules_off() {
  style
  want 1 IDE0044 . --lint
  printf '[*.cs]\ndotnet_analyzer_diagnostic.category-Style.severity = none\n' >.editorconfig
  green . --lint
  printf '[*.cs]\ndotnet_analyzer_diagnostic.category-Style.severity = none\ndotnet_diagnostic.IDE0044.severity = warning\n' >.editorconfig
  want 1 IDE0044 . --lint
}

style_error_in_an_edit() {
  printf '[*.cs]\ndotnet_diagnostic.IDE0044.severity = error\n' >.editorconfig
  settings '<EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>'
  green . --lint
  style
  want 3 'error IDE0044' . --lint
  ! dotnet build -c Release -v quiet || fail 'a normal build passed because dncheck ran before it'
}

# Stands in for packages: the tests cannot download any.
package() { # <name>
  mkdir "$1" && project "$1/$1.csproj" '' && cp "$here/library/$1.cs" "$1/"
  dotnet build "$1" -c Release -o packages -v quiet
}

# What a library does with a type counts only when a call provably hands it over.
libraries() {
  mkdir library && project library/Library.csproj '' && cp "$here/library/Library.cs" "$here/library/Testing.cs" library/
  dotnet build library -c Release -o library/out -v quiet
  mkdir handlers && project handlers/Handlers.csproj '' && cp "$here/library/Handlers.cs" handlers/
  dotnet build handlers -c Release -o library/out -v quiet
  project src/Lib/Lib.csproj '' '<Reference Include="Library" HintPath="../../library/out/Library.dll" /><Reference Include="Handlers" HintPath="../../library/out/Handlers.dll" />'
  cp "$here/library/User.cs" src/Lib/ && lib 'Used.Run()'
  want 1 'DeadHidden' "all.$sln" --dead-code
  grep '\[dead-code/all\]' "$out" | sed "s/.*'\(.*\)'.*/\1/" | sort >"$out.found"
  grep -o 'Dead[A-Z][A-Za-z]*' "$here/library/User.cs" | sort -u | diff - "$out.found" || fail 'the names that start with Dead, and no others, must be reported'
}

only_dead() { # <file>: in its code the names that start with Dead are reported, and no others
  want 1 'dead-code/all' . --dead-code
  grep '\[dead-code/all\]' "$out" | sed "s/.*'\(.*\)'.*/\1/" | sort >"$out.found"
  grep -o 'Dead[A-Z][A-Za-z]*' "$1" | sort -u | diff - "$out.found" || fail 'the names that start with Dead, and no others, must be reported'
}

record_as_text_for_anything() {
  printf 'namespace Lib;\n\npublic record Shown(int Number);\n\npublic record Hidden(int DeadUnread);\n\npublic static class Used\n{\n    public static int Run() => Take($"{new Shown(1)}") + Take(new Hidden(1));\n\n    private static int Take(object value) => value is null ? 1 : 2;\n}\n' >src/Lib/Used.cs
  lib 'Used.Run()' && only_dead src/Lib/Used.cs
}

# The library, or generic code of ours, gets all of the object, however it is packed.
handed_on() {
  package Handlers && project src/Lib/Lib.csproj '' '<Reference Include="Handlers" HintPath="../../packages/Handlers.dll" />'
  cat >src/Lib/Used.cs <<'EOF'
using Handlers;

namespace Lib;

public class InList { public int Number { get; set; } }

public class Outer { public List<Inner> Inners { get; set; } = []; }

public class Inner { public int Number { get; set; } }

public class OnShelf { public int Number { get; set; } }

public class InLetter { public int Number { get; set; } }

public class InBulk { public int Number { get; set; } }

public class Basket { public List<Line> Lines { get; set; } = []; public int DeadInBasket { get; set; } }

public class Line { public int Number { get; set; } }

public class ByHelper { public int Number { get; set; } }

public class ByStore { public int Number { get; set; } }

public class InMap { public int DeadInMap { get; set; } }

public class ByOut { public int DeadByOut { get; set; } }

public class Store<T>
{
    private readonly Shelf<T> shelf = new();

    public void Save(T value) => this.shelf.Put(value);
}

public static class Used
{
    public static int Run()
    {
        Bus.Publish(Rows.Read<List<InList>>(""));
        Bus.Publish(Rows.Read<Outer>(""));
        new Shelf<OnShelf>().Put(Rows.Read<OnShelf>("")!);
        Bus.Publish(new Letter<InLetter> { Value = Rows.Read<InLetter>("") });
        Bus.Publish(new Bulk<InBulk> { Items = Rows.Read<List<InBulk>>("") });
        Rows.Read<Basket>("")!.Lines.Add(new Line { Number = 1 });
        Ship(Rows.Read<ByHelper>("")!);
        new Store<ByStore>().Save(Rows.Read<ByStore>("")!);
        Console.WriteLine(Later.TryRead<ByOut>("", out var one) && one is not null);
        return Later.Map<InMap>("").Result.Count;
    }

    private static void Ship<T>(T value) => Bus.Publish(value);
}
EOF
  lib 'Used.Run()' && only_dead src/Lib/Used.cs
}

# From there on the code does not say what it is. A library had filled it, so it may be read there.
seen_as_something_else() {
  package Handlers && project src/Lib/Lib.csproj '' '<Reference Include="Handlers" HintPath="../../packages/Handlers.dll" />'
  cat >src/Lib/Used.cs <<'EOF'
using Handlers;

namespace Lib;

public class Animal { public int Legs { get; set; } }

public class Cat : Animal { public int OfCat { get; set; } }

public class Dog : Animal { public int OfDog { get; set; } }

public class Cow : Animal { public int OfCow { get; set; } }

public class Hen : Animal { public int OfHen { get; set; } }

public class Pig : Animal { public int OfPig { get; set; } }

public class InBranch : Animal { public int OfInBranch { get; set; } }

public class InArm { public int OfInArm { get; set; } }

public class OrElse : Animal { public int OfOrElse { get; set; } }

public class Lambda : Animal { public int OfLambda { get; set; } }

public class AsAnimal : Animal { public int OfAsAnimal { get; set; } }

public class IsAnimal : Animal { public int OfIsAnimal { get; set; } }

public class Extended : Animal { public int OfExtended { get; set; } }

public class Spread : Animal { public int OfSpread { get; set; } }

public class ToList : Animal { public int OfToList { get; set; } }

public class InGroup : Animal { public int OfInGroup { get; set; } }

public class Casted { public int OfCasted { get; set; } }

public abstract class Entity { public void Save() => Bus.Publish(this); }

public class Row : Entity { public int OfRow { get; set; } }

public abstract class Envelope { protected Envelope(object body) => Bus.Publish(body); }

public abstract class Box<T> { protected Box(T body) => Bus.Publish(body); }

public class ToBase { public int OfToBase { get; set; } }

public class ToPrimary { public int OfToPrimary { get; set; } }

public class ToBox { public int OfToBox { get; set; } }

public class First : Envelope { public First(ToBase row) : base(row) { } }

public class Second(ToPrimary row) : Envelope(row);

public class Third(ToBox row) : Box<ToBox>(row);

public delegate void Act(object one);

public class ToDelegate { public int OfToDelegate { get; set; } }

public interface IApi { void Send(object one); }

public class ToApi { public int OfToApi { get; set; } }

public interface IQuiet { bool Has(object? one); }

public class Quiet : IQuiet { public bool Has(object? one) => one is not null; }

public class ToQuiet { public int DeadInQuiet { get; set; } }

public abstract class Stored<TId> { public TId? Id { get; set; } public void Store() => Bus.Publish(this); }

public class StoredRow : Stored<int> { public int OfStoredRow { get; set; } }

public interface IAudited;

public abstract class Record;

public class AskedFor : Record, IAudited { public int OfAskedFor { get; set; } }

public class AskedInside : IAudited { public int OfAskedInside { get; set; } }

public class InCase : IAudited { public int OfInCase { get; set; } }

public class InSwitch : IAudited { public int OfInSwitch { get; set; } }

public class CastOver : Record, IAudited { public int OfCastOver { get; set; } }

public class InNot : IAudited { public int OfInNot { get; set; } }

public class InEmpty : IAudited { public int OfInEmpty { get; set; } }

public interface ISpare;

public class AcrossEmpty : ISpare, IAudited { public int OfAcrossEmpty { get; set; } }

public class InPlain : IAudited { public int OfInPlain { get; set; } }

public class InVar : IAudited { public int OfInVar { get; set; } }

public class AskedEmpty : IUnsent { public int DeadAskedEmpty { get; set; } }

public interface IUnsent;

public class OnlyAsked : IAudited { public int DeadOnlyAsked { get; set; } }

public class Shape { public int Corners { get; set; } }

public class Square : Shape { public int DeadInSquare { get; set; } }

public interface INamed;

public class ByInterface : INamed { public int OfByInterface { get; set; } }

public class ByObject { public int OfByObject { get; set; } }

public class Loose { public int OfLoose { get; set; } }

public class InQueue { public int OfInQueue { get; set; } }

public class Listed { public int OfListed { get; set; } }

public class ByReflection { public int OfByReflection { get; set; } }

public class ByName { public int OfByName { get; set; } public int DeadBeside { get; set; } }

public class ByItsType { public int OfByItsType { get; set; } public int DeadBesideIt { get; set; } }

public class StillItself { public int DeadInItself { get; set; } }

public class Parent { public int DeadInParent { get; set; } }

public class Child : Parent { public int DeadInChild { get; set; } }

public class Tested { public int DeadInTested { get; set; } }

public class InLambda { public int DeadInLambda { get; set; } }

public class Counted { public int DeadInCounted { get; set; } }

public interface ICounter<T> { int Count(T one); }

public class Counter<T> : ICounter<T> { public int Count(T one) => one is null ? 0 : 1; }

public static class Used
{
    private static readonly List<object> Queue = [];

    public static int Run()
    {
        Animal cat = Rows.Read<Cat>("")!;
        Bus.Publish(cat);
        Animal later;
        later = Rows.Read<Dog>("")!;
        Bus.Publish(later);
        Bus.Publish(Born());
        Send(Rows.Read<Hen>("")!);
        foreach (Animal pig in Rows.Read<List<Pig>>("")!) Bus.Publish(pig);
        Bus.Publish(Queue.Count > 1 ? Rows.Read<InBranch>("")! : cat);
        object arm = Queue.Count switch { 1 => Rows.Read<InArm>("")!, _ => "" };
        Bus.Publish(arm);
        Bus.Publish(Rows.Read<OrElse>("") ?? later);
        Func<Animal> make = () => Rows.Read<Lambda>("")!;
        Bus.Publish(make());
        Bus.Publish((Rows.Read<AsAnimal>("") as Animal)!);
        if (Rows.Read<IsAnimal>("") is Animal it) Bus.Publish(it);
        Rows.Read<Extended>("")!.Ship();
        Animal[] spread = [.. Rows.Read<List<Spread>>("")!];
        Bus.Publish(spread);
        Bus.Publish(Rows.Read<List<ToList>>("")!.ToList<Animal>());
        Func<Animal> group = Group;
        Bus.Publish(group());
        Bus.Publish(Rows.Read<List<Casted>>("")!.Cast<object>().ToList());
        Rows.Read<Row>("")!.Save();
        Console.WriteLine(new First(Rows.Read<ToBase>("")!).ToString() + new Second(Rows.Read<ToPrimary>("")!) + new Third(Rows.Read<ToBox>("")!));
        Act act = one => Bus.Publish(one);
        act(Rows.Read<ToDelegate>("")!);
        Rows.Read<IApi>("")!.Send(Rows.Read<ToApi>("")!);
        IQuiet quiet = new Quiet();
        Console.WriteLine(quiet.Has(Rows.Read<ToQuiet>("")));
        var stored = Rows.Read<StoredRow>("")!;
        stored.Store();
        Console.WriteLine(stored.Id);
        Record asked = Rows.Read<AskedFor>("")!;
        if (asked is IAudited audited) Bus.Publish(audited);
        var inside = Rows.Read<AskedInside>("")!;
        Inside(inside);
        var inCase = Rows.Read<InCase>("")!;
        Case(inCase);
        var inSwitch = Rows.Read<InSwitch>("")!;
        Bus.Publish(Switch(inSwitch)!);
        var inNot = Rows.Read<InNot>("")!;
        Not(inNot);
        var inEmpty = Rows.Read<InEmpty>("")!;
        Empty(inEmpty);
        ISpare across = Rows.Read<AcrossEmpty>("")!;
        if (across is IAudited { } sent) Bus.Publish(sent);
        var inPlain = Rows.Read<InPlain>("")!;
        Plain(inPlain);
        var inVar = Rows.Read<InVar>("")!;
        Var(inVar);
        var askedEmpty = Rows.Read<AskedEmpty>("")!;
        Console.WriteLine(Unsent(askedEmpty));
        Record over = Rows.Read<CastOver>("")!;
        Bus.Publish((IAudited)over);
        Console.WriteLine(Rows.Read<OnlyAsked>("") is IAudited);
        // Nobody hands on a Shape.
        Shape shape = Rows.Read<Square>("")!;
        Console.WriteLine(shape.Corners);
        INamed named = Rows.Read<ByInterface>("")!;
        Bus.Publish(named);
        var plain = (object)Rows.Read<ByObject>("")!;
        Bus.Publish(plain);
        dynamic loose = Rows.Read<Loose>("")!;
        Console.WriteLine(loose.OfLoose);
        Keep(Rows.Read<InQueue>("")!);
        foreach (var one in Queue) Bus.Publish(one);
        Bus.Publish(new List<object> { Rows.Read<Listed>("")! });
        var row = Rows.Read<ByReflection>("")!;
        foreach (var property in typeof(ByReflection).GetProperties()) Console.WriteLine(property.GetValue(row));
        Console.WriteLine(typeof(ByName).GetProperty("OfByName")!.GetValue(Rows.Read<ByName>("")));
        var typed = Rows.Read<ByItsType>("")!;
        Console.WriteLine(typed.GetType().GetProperty("OfByItsType")!.GetValue(typed));
        Delegate handler = (InLambda one) => one is null ? 0 : 1;
        Console.WriteLine(handler.Method.Name + (Rows.Read<InLambda>("") is null));
        ICounter<Counted> counter = new Counter<Counted>();
        Console.WriteLine(counter.Count(Rows.Read<Counted>("")!));
        IEnumerable<StillItself> many = Rows.Read<List<StillItself>>("")!;
        var child = (Child?)Rows.Read<Parent>("");
        return many.Count() + (child is null ? 1 : 2) + (Rows.Read<Child>("") is null ? 1 : 2) + ((object?)Rows.Read<Tested>("") == null ? 1 : 2);
    }

    private static void Inside(object one) { if (one is IAudited it) Bus.Publish(it); }

    private static void Not(object one)
    {
        if (one is not IAudited it) return;
        Bus.Publish(it);
    }

    private static void Empty(object one) { if (one is IAudited { } it) Bus.Publish(it); }

    private static void Plain(object one) { if (one is { } it) Bus.Publish(it); }

    private static void Var(object one) { if (one is var it) Bus.Publish(it); }

    private static bool Unsent(object one) => one is not IUnsent it || it is null;

    private static void Case(object one) { switch (one) { case IAudited it: Bus.Publish(it); break; default: break; } }

    private static IAudited? Switch(object one) => one switch { IAudited it => it, _ => null };

    private static InGroup Group() => Rows.Read<InGroup>("")!;

    private static void Ship(this Animal one) => Bus.Publish(one);

    private static Animal Born() => Rows.Read<Cow>("")!;

    private static void Send(Animal one) => Bus.Publish(one);

    private static void Keep(object one) => Queue.Add(one);
}
EOF
  lib 'Used.Run()' && only_dead src/Lib/Used.cs
}

# The compiler's own comparison looks at all that a record stores.
compared_records() {
  cat >src/Lib/Used.cs <<'EOF'
namespace Lib;

public record ByOperator(int Number);

public record ByMethod(int Number);

public record Key(Part Part);

public record Part(int Number);

public record InSet(int Number);

public record Once(int Number);

public record InTuple(int Number);

public record struct Small(int Number);

public record InNameless(int Number);

public record InPair(int Number);

public record OnlyValue(int DeadInValue);

public record OwnWay(int DeadInOwnWay)
{
    public virtual bool Equals(OwnWay? other) => other is not null;

    public override int GetHashCode() => 1;
}

public static class Used
{
    public static int Run()
    {
        var one = new ByOperator(1) == new ByOperator(2) || new ByMethod(1).Equals(new ByMethod(2)) || new Small(1) != new Small(2) || new OwnWay(1) == new OwnWay(2);
        one |= (new InPair(1), 1) == (new InPair(2), 1) || new[] { 1 }.GroupBy(n => new { A = new InNameless(n) }).Any();
        var keys = new Dictionary<Key, OnlyValue> { [new(new(1))] = new(1) };
        return keys.Count + new HashSet<InSet> { new(1) }.Count + new[] { new Once(1) }.Distinct().Count() + new[] { 1 }.GroupBy(n => (new InTuple(n), 1)).Count() + (one ? 1 : 2);
    }
}
EOF
  lib 'Used.Run()' && only_dead src/Lib/Used.cs

}
# Generic code of ours says what happens, and its callers to what. They can be in different projects.
inside_own_code() {
  cat "$here/library/Inside.cs" >src/Lib/Used.cs && lib 'Used.Run()' && only_dead src/Lib/Used.cs
  mkdir src/Rows && project src/Rows/Rows.csproj '' && project src/Lib/Lib.csproj '' '<ProjectReference Include="../Rows/Rows.csproj" />' && solution all src/App/App.csproj src/Lib/Lib.csproj src/Rows/Rows.csproj
  { echo 'namespace Lib;' && grep -E '^public (class [A-Za-z]+ (: WithId )?\{|record (Same|Equaled|Text|Untold)|enum)' src/Lib/Used.cs; } >src/Rows/Rows.cs
  grep -vE '^public (class [A-Za-z]+ (: WithId )?\{|record (Same|Equaled|Text|Untold)|enum)' src/Lib/Used.cs >other && cat other >src/Lib/Used.cs
  want 1 'dead-code/all' . --dead-code
  grep '\[dead-code/all\]' "$out" | sed "s/.*'\(.*\)'.*/\1/" | sort >"$out.found"
  grep -ho 'Dead[A-Z][A-Za-z]*' src/Rows/Rows.cs | sort -u | diff - "$out.found" || fail 'the names that start with Dead, and no others, must be reported'
}

# `Add<T>()` of our own hands T to the container, or keeps typeof(T) until there is some JSON for it.
made_through_own_code() {
  project src/Lib/Lib.csproj '' '<FrameworkReference Include="Microsoft.AspNetCore.App" />'
  cat >src/Lib/Used.cs <<'EOF'
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Lib;

public interface IPart { int Weigh(); }

public class Module<T>(IServiceCollection services) where T : class { public void Load() => services.AddSingleton<T>(); }

public class Builder(IServiceCollection services)
{
    private readonly List<Type> asked = [];

    public void Add<T>() where T : class => services.AddScoped<T>();

    public void Provide<TContract, T>() where TContract : class where T : class, TContract => services.AddScoped<TContract, T>();

    public void Enlist<T>() where T : class, IPart => services.TryAddEnumerable(ServiceDescriptor.Scoped<IPart, T>());

    public void Again<T>() where T : class => this.Add<T>();

    public void Work<T>() where T : class, IHostedService => services.AddHostedService<T>();

    public void Ask<T>() => this.asked.Add(typeof(T));

    public object? Answer(string json) => JsonSerializer.Deserialize(json, this.asked[0]);

    public static int Name<T>() => typeof(T).Name.Length;

    public static bool Test<T>(object value) => value is T;

    public static bool Same<T>(Type type) => typeof(T) == type;
}

// What it is given.
public class Alone : IPart { public int Weigh() => 1; }

public class Behind(TimeProvider clock) : IPart { public int Weigh() => clock.GetHashCode(); }

public class Listed : IPart { public int Weigh() => 3; }

public class TwoSteps : IPart { public int Weigh() => 4; }

public class InModule : IPart { public int Weigh() => 5; }

public class Handler<T> : IPart { public int Weigh() => typeof(T).Name.Length; }

public class Night : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => Task.Delay(1, cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) => Task.Delay(1, cancellationToken);
}

public class Asked { public int Limit { get; set; } }

public class DeadNamed : IPart { public int Weigh() => 6; }

public class DeadTested : IPart { public int Weigh() => 7; }

public class DeadCompared : IPart { public int Weigh() => 8; }

public static class Used
{
    public static int Run()
    {
        var services = new ServiceCollection();
        var builder = new Builder(services);
        builder.Add<Alone>();
        builder.Provide<IPart, Behind>();
        builder.Enlist<Listed>();
        builder.Again<TwoSteps>();
        new Module<InModule>(services).Load();
        builder.Add<Handler<Asked>>();
        builder.Work<Night>();
        builder.Ask<Asked>();
        var asked = builder.Answer("{}") as Asked;
        return services.Sum(s => s.ImplementationInstance is IPart part ? part.Weigh() : 1) + (asked?.Limit ?? 1)
            + Builder.Name<DeadNamed>() + (Builder.Test<DeadTested>(services) ? 1 : 2) + (Builder.Same<DeadCompared>(typeof(int)) ? 1 : 2);
    }
}
EOF
  lib 'Used.Run()' && only_dead src/Lib/Used.cs
  # The method in one project, the classes in another, and a filter that only names the second.
  mkdir src/Kit && project src/Kit/Kit.csproj '' '<FrameworkReference Include="Microsoft.AspNetCore.App" />'
  sed '/^\/\/ What it is given/,$d' src/Lib/Used.cs >src/Kit/Kit.cs
  sed '/^public interface IPart/,/^\/\/ What it is given/d' src/Lib/Used.cs >other && cat other >src/Lib/Used.cs
  project src/Lib/Lib.csproj '' '<FrameworkReference Include="Microsoft.AspNetCore.App" /><ProjectReference Include="../Kit/Kit.csproj" />'
  solution all src/App/App.csproj src/Lib/Lib.csproj src/Kit/Kit.csproj && only_dead src/Lib/Used.cs
  cp "$out.found" before
  printf '{ "solution": { "path": "all.%s", "projects": [ "src/App/App.csproj", "src/Lib/Lib.csproj" ] } }\n' "$sln" >some.slnf
  want 1 'dead-code/all' some.slnf --dead-code
  grep '\[dead-code/all\]' "$out" | sed "s/.*'\(.*\)'.*/\1/" | sort | diff before - || fail 'the filter changes nothing for them'
}

# Classes that the program itself looks for, makes, and writes as JSON by what they really are.
found_by_reflection() {
  package Handlers && project src/Lib/Lib.csproj '' '<FrameworkReference Include="Microsoft.AspNetCore.App" /><Reference Include="Handlers" HintPath="../../packages/Handlers.dll" />'
  cat >src/Lib/Used.cs <<'EOF'
using System.Reflection;
using System.Text.Json.Serialization;
using Handlers;
using Microsoft.AspNetCore.Mvc;

namespace Lib;

public interface IFault { string Id { get; } }

public class NotFound : IFault
{
    public NotFound() { }

    public NotFound(string name) => this.Name = name;

    public string Id => "not_found";

    public string Name { get; } = "";

    [JsonIgnore]
    public string DeadIgnored { get; } = "";
}

public class Expired : IFault
{
    public Expired() { }

    public Expired(int days) => this.Days = days;

    public string Id => "expired";

    public int Days { get; }
}

public interface IOther { int Weigh(); }

public class Other(int weight) : IOther
{
    public Other() : this(1) { }

    public int Weigh() => weight;

    public string DeadInOther { get; } = "";
}

public interface IPlugin { int Load(); }

public class Plugin : IPlugin { public int Load() => 1; }

public class Schema { public int Depth { get; set; } }

public static class Caches
{
    public const string Main = "main";

    public static readonly string Side = "side";
}

public static class Names
{
    public const string First = "first";

    public const string DeadSecond = "second";
}

public static class Shelves { public const string DeadShelf = "shelf"; }

public static class Used
{
    private static readonly IEnumerable<Type> Types = Assembly.GetExecutingAssembly().GetTypes().Where(t => t.IsClass);

    public static int Run()
    {
        var faults = Types.Where(t => t.IsAssignableTo(typeof(IFault))).Select(t => (IFault)Activator.CreateInstance(t)!).Select(f => f.Id).ToList();
        var plugins = Types.Where(t => t.IsAssignableTo(typeof(IPlugin))).Select(Activator.CreateInstance).OfType<IPlugin>().Sum(p => p.Load());
        IFault fault = faults.Count > 1 ? new NotFound("a") : new Expired(1);
        var details = new ProblemDetails();
        details.Extensions["data"] = fault;
        var schema = new Schema { Depth = 1 };
        Rows.Read("", schema.GetType());
        IOther other = new Other(2);
        var names = typeof(Caches).GetFields().Select(f => f.GetValue(null)).ToList();
        var first = typeof(Names).GetField("First")!.GetValue(null);
        return names.Count + plugins + other.Weigh() + typeof(Shelves).Name.Length + (first is null ? 1 : 2) + details.Extensions.Count;
    }
}
EOF
  # The constructor without parameters of Other has no name of its own.
  lib 'Used.Run()' && want 1 'dead-code/all' . --dead-code
  grep '\[dead-code/all\]' "$out" | sed "s/.*'\(.*\)'.*/\1/" | sort >"$out.found"
  printf 'DeadIgnored\nDeadInOther\nDeadSecond\nDeadShelf\nOther\n' | diff - "$out.found" || fail 'these are dead, and no others'
}

# The ways of a program to find its own classes, and to give away what it holds only as an object.
found_by_a_search() {
  project src/Lib/Lib.csproj '' '<FrameworkReference Include="Microsoft.AspNetCore.App" />'
  cat >src/Lib/Used.cs <<'EOF'
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Lib;

public interface IJob { int Do(); }

public class Job : IJob { public int Do() => 1; }

public interface IStep { int Go(); }

public class Step : IStep { public int Go() => 1; }

public interface IHandle<T> { int Take(T one); }

public class Handle : IHandle<int> { public int Take(int one) => one; }

[AttributeUsage(AttributeTargets.Class)]
public class ToolAttribute(string name) : Attribute { public string Name { get; } = name; }

[Tool("a")]
public class Hammer { public override string ToString() => "hammer"; }

public interface IUnasked { int Rest(); }

public class DeadUnasked : IUnasked { public int Rest() => 1; }

public class ByText { public int Number { get; } = 1; }

public class Called { public int Hidden() => 1; public int DeadBeside() => 2; }

public class Sent { public int Seen { get; set; } public int DeadSent { get; set; } }

public class Mailed { public int Seen { get; set; } public int DeadMailed { get; set; } }

public class Cloned { public int Seen { get; set; } }

public class Taker { public int Take(Sent one, Mailed two) => one.Seen + two.Seen; }

[JsonDerivedType(typeof(Dog), "dog")]
public abstract class Pet { public string Name { get; set; } = ""; }

public class Dog : Pet { public int Bark { get; set; } public int DeadInDog { get; set; } }

public class InBag { public int Seen { get; set; } }

public class InProblem { public int Seen { get; set; } }

public interface IShape;

public class Round : IShape { public int Seen { get; set; } }

public class Square : IShape { public int Seen { get; set; } [JsonIgnore] public int DeadIgnored { get; set; } }

public class OutOfBag { public int DeadOutside { get; set; } }

public class OnlyKept { public int DeadKept { get; set; } }

public class KeptAndShown { public int Seen { get; set; } }

public class Keeper
{
    private readonly List<object> kept = [];

    private readonly List<object> shown = [];

    public int Keep(object one)
    {
        this.kept.Add(one);
        return this.kept.Count;
    }

    public string Show(object one)
    {
        this.shown.Add(one);
        return JsonSerializer.Serialize(this.shown);
    }
}

public static class Used
{
    public static void Register(IServiceCollection services)
    {
        var all = typeof(Used).Assembly.GetTypes();
        foreach (var type in all.Where(t => t.IsClass && t.IsAssignableTo(typeof(IJob)))) services.AddScoped(typeof(IJob), type);
        foreach (var type in all.Where(t => t.GetInterfaces().Contains(typeof(IStep)))) services.AddScoped(typeof(IStep), type);
        foreach (var type in all.Where(t => t.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IHandle<>)))) services.AddScoped(typeof(IHandle<int>), type);
        foreach (var type in all) if (type.GetCustomAttribute<ToolAttribute>() is { } tool) services.AddKeyedScoped(typeof(object), tool.Name, type);
        services.AddScoped(typeof(object), Type.GetType("Lib.ByText")!);
    }

    public static int Run()
    {
        var services = new ServiceCollection();
        Register(services);
        var made = services.BuildServiceProvider();
        var bag = new Dictionary<string, object> { ["a"] = new InBag { Seen = 1 } };
        var shapes = new List<IShape> { new Round { Seen = 1 }, new Square { Seen = 1, DeadIgnored = 1 } };
        var text = JsonSerializer.Serialize(bag) + JsonSerializer.Serialize<object[]>([.. shapes]);
        var pet = JsonSerializer.Deserialize<Pet>("{}");
        var called = typeof(Called).GetMethod("Hidden")!.Invoke(new Called(), null);
        var take = typeof(Taker).GetMethod("Take")!;
        var taken = take.Invoke(new Taker(), [new Sent { Seen = 1, DeadSent = 1 }, new Mailed { Seen = 1 }]) ?? take.Invoke(new Taker(), new object[] { new Sent(), new Mailed { DeadMailed = 1 } });
        var again = take.Invoke(parameters: [new Sent { DeadSent = 2 }, new Mailed()], obj: new Taker()) ?? take.Invoke(new Taker(), BindingFlags.Default, null, [new Sent(), new Mailed { DeadMailed = 2 }], null);
        // The array is what is called here, and not what goes in.
        var cloned = typeof(Array).GetMethod("Clone")!.Invoke(new object[] { new Cloned { Seen = 1 } }, null);
        var outside = new OutOfBag { DeadOutside = 1 };
        IUnasked? unasked = null;
        var keeper = new Keeper();
        Console.WriteLine(keeper.Keep(new OnlyKept { DeadKept = 1 }) + keeper.Show(new KeptAndShown { Seen = 1 }));
        return made.GetServices<IJob>().Sum(j => j.Do()) + made.GetServices<IStep>().Sum(s => s.Go()) + made.GetServices<IHandle<int>>().Sum(h => h.Take(1))
            + text.Length + (pet?.Name.Length ?? 1) + ((pet as Dog)?.Bark ?? 1) + (called is null ? 1 : 2) + (taken is null ? 1 : 2) + (again is null ? 1 : 2) + (cloned is null ? 1 : 2) + (outside is null ? 1 : 2) + (unasked?.Rest() ?? 1)
            + (made.GetService<object>() is ByText { Number: 1 } ? 1 : 2) + (Problem() is null ? 1 : 2);
    }

    private static IResult Problem() => Results.Problem(extensions: new Dictionary<string, object?> { ["data"] = new InProblem { Seen = 1 } });
}
EOF
  lib 'Used.Run()' && only_dead src/Lib/Used.cs
}

# After an update the facts of the old one lie there, and in Nix every file is from 1970.
facts_of_another_dncheck() {
  dead src/Lib/B.cs Lib B && want 1 "'B' is never used" . --dead-code && cp "$out" before
  find src -name '*.dncheck' >facts && [ -s facts ] || fail 'there are no facts'
  while read -r one; do tail -c +5 "$one" >other && cat other >"$one"; done <facts
  want 1 "'B' is never used" . --dead-code && diff before "$out"
}

# JetBrains only sees what `var (a, _) = M()` leaves out.
tuple_parts() {
  printf 'namespace Lib;\n\npublic static class Pairs\n{\n    public static (int A, int DeadPart) ByName() => (1, 2);\n\n    public static (int, int B) ByNumber() => (1, 2);\n\n    public static async Task<(int A, int DeadLater)> Later()\n    {\n        await Task.Yield();\n        return (1, 2);\n    }\n\n    public static Task<(int A, int B)> Kept() => Task.FromResult((1, 2));\n\n    public static (int A, int B) Chained() => ByNumber() is { B: 2 } same ? same : (1, 2);\n}\n' >src/Lib/Pairs.cs
  printf 'using Lib;\n\nnamespace App;\n\npublic static class Program\n{\n    public static async Task<int> Main()\n    {\n        var (a, _) = await Pairs.Later();\n        var all = await Task.WhenAll(Pairs.Kept());\n        return Pairs.ByName().A + Pairs.ByNumber().Item1 + a + all[0].A + (await Pairs.Later().ConfigureAwait(false)).A + Pairs.Chained().Item1 + Pairs.Chained().B + Calc.One();\n    }\n}\n' >src/App/Program.cs
  want 1 "'DeadPart', is never read" . --dead-code
  grep -q "'DeadLater', is never read" "$out" || fail 'after await'
  [ "$(grep -c 'dead-code/all' "$out")" -eq 2 ] || fail 'only those two are dead'
}

# In the assembly of another project nothing says at once that nobody wrote a member.
record_of_another_project() {
  printf 'namespace Lib;\n\npublic record Pair(int First, int Second);\n\npublic record Matched(int Left, int Right);\n\npublic record Shown(int Depth);\n\npublic record Other(int DeadUnread);\n\npublic readonly record struct Key(int Row, int Column);\n\npublic record struct Small(int Text);\n\npublic record struct Split(int Head, int Tail);\n\npublic record Same(int Number);\n' >src/Lib/Records.cs
  printf 'using Lib;\n\nnamespace App;\n\npublic static class Program\n{\n    public static int Main()\n    {\n        var (first, second) = new Pair(1, 2);\n        var (head, tail) = new Split(1, 2);\n        Console.WriteLine(new HashSet<Key> { new(head, tail) }.Count + $"{new Small(1)}" + (new Same(1) == new Same(2)));\n        object matched = new Matched(1, 2);\n        Console.WriteLine($"{new Shown(1)}{new Other(1) is null}");\n        return matched is Matched(1, 2) ? first : second + Calc.One();\n    }\n}\n' >src/App/Program.cs
  want 1 DeadUnread . --dead-code
  [ "$(grep -c 'dead-code/all' "$out")" -eq 1 ] || fail 'only DeadUnread is dead'
}

scan_with_a_filter() {
  mkdir library && project library/Library.csproj '' && cp "$here/library/Library.cs" library/
  dotnet build library -c Release -o library/out -v quiet
  project src/Lib/Lib.csproj '' '<Reference Include="Library" HintPath="../../library/out/Library.dll" />'
  printf 'namespace Lib;\n\npublic class Entity;\n\npublic class Maybe : Library.IEntityTypeConfiguration<Entity>;\n' >src/Lib/Maybe.cs
  printf 'namespace Lib;\n\npublic static class Calc\n{\n    public static int One()\n    {\n        Library.Scans.ApplyConfigurationsFromAssembly(typeof(Calc).Assembly, t => t.IsPublic);\n        return 1;\n    }\n}\n' >src/Lib/Calc.cs
  want 1 "'Maybe' is never used" . --dead-code
}

web_handler() {
  sed 's/Microsoft.NET.Sdk/Microsoft.NET.Sdk.Web/' src/App/App.csproj >"$work/web.csproj" && cat "$work/web.csproj" >src/App/App.csproj
  printf 'using Microsoft.AspNetCore.Http.HttpResults;\n\nnamespace App;\n\npublic record Payload(string Name);\n\npublic record Reply(string Message);\n\npublic record Other(string DeadText);\n\npublic static class Program\n{\n    public static async Task Main()\n    {\n        var app = WebApplication.CreateBuilder().Build();\n        app.MapPost("/", (Payload p) => new Reply(p.Name));\n        app.MapGet("/", Results<Ok<Reply>, NotFound> () => TypedResults.Ok(new Reply("a")));\n        Console.WriteLine(new Other("a") is null ? 1 : Lib.Calc.One());\n        await app.RunAsync();\n    }\n}\n' >src/App/Program.cs
  want 1 DeadText . --dead-code
  ! grep -q "Payload\|Reply\|'Name'\|'Message'" "$out" || fail 'what a handler takes and gives was reported'
}

# Whatever the compiler's command line names is an input, there or not.
gone() { # <file> <error>
  mv "src/App/$1" kept && want 3 "$2" . && mv kept "src/App/$1"
}
compiler_files() {
  other_files src/App && project src/App/App.csproj "$other_settings" '<ProjectReference Include="../Lib/Lib.csproj" />'"$other_items"
  dead src/App/Program.cs App Program
  green . --lint
  gone data.txt CS1566
  gone link.txt CS1566
  gone response.txt CS1566
  gone more.rsp CS2011
  gone key.snk 'error CS'
  green . --lint
}
compiler_files_too() {
  other_files src/App && project src/App/App.csproj "$other_settings" '<ProjectReference Include="../Lib/Lib.csproj" />'"$other_items"
  dead src/App/Program.cs App Program
  green . --lint
  gone app.ico CS7064
  gone app.manifest CS1926
  gone source.json CS0016
  gone embed.txt CS2001
  echo damaged >src/App/app.ico
  want 3 CS7065 .
}

rule_sets() {
  # shellcheck disable=SC2016 # MSBuild reads the variable
  settings '<CodeAnalysisRuleSet>$(MSBuildThisFileDirectory)rules/outer.ruleset</CodeAnalysisRuleSet>'
  other_files rules
  printf 'namespace Lib;\n\npublic static class Calc\n{\n    public static int One()\n    {\n        try\n        {\n            return 1;\n        }\n        catch (Exception e)\n        {\n            throw e;\n        }\n    }\n}\n' >src/Lib/Calc.cs
  green . --lint
  ruleset Error '<Include Path="inner.ruleset" Action="Default" />' >rules/outer.ruleset
  want 3 CA2200 . --lint
  printf '<RuleSet Name="r" ToolsVersion="17.0"><Include Path="inner.ruleset" Action="Default" /></RuleSet>' >rules/outer.ruleset
  green . --lint
  ruleset Error >rules/inner.ruleset
  want 3 CA2200 . --lint
}

copied_files() {
  mkdir "$work/outside.$$" && echo x | tee "$work/outside.$$/far.txt" src/Lib/note.md app.config >/dev/null
  echo '<configuration />' >src/App/app.config
  project src/Lib/Lib.csproj '' '<None Include="note.md" CopyToOutputDirectory="PreserveNewest" /><Content Include="'"$(native "$work/outside.$$")"'/far.txt" CopyToOutputDirectory="Always" />'
  green
  mv src/Lib/note.md kept && want 3 MSB3030 . && mv kept src/Lib/note.md
  green
  mv "$work/outside.$$/far.txt" kept && want 3 MSB3030 . && mv kept "$work/outside.$$/far.txt"
  green
  # There, but nothing that a build could copy.
  if ! no_locks "${FUNCNAME[0]}"; then
    chmod 000 src/Lib/note.md && rm -r src/Lib/bin && want 3 MSB3021 . && chmod 644 src/Lib/note.md
    green
  fi
  mv src/Lib/note.md kept && mkdir src/Lib/note.md && rm -r src/Lib/bin && want 3 MSB3025 . && rmdir src/Lib/note.md && mv kept src/Lib/note.md
  green
  project src/App/App.csproj '<OutputType>Exe</OutputType>' '<ProjectReference Include="../Lib/Lib.csproj" /><None Include="../Lib/bin/Release/made.txt" CopyToOutputDirectory="Always" />'
  want 3 MSB3030 .
  mkdir -p src/Lib/bin/Release && echo x >src/Lib/bin/Release/made.txt
  green
  echo '{' >src/App/runtimeconfig.template.json
  want 3 'build failed' .
}

empty_files() {
  : >src/Lib/Empty.cs && : >src/Lib/empty.txt
  project src/Lib/Lib.csproj '' '<AdditionalFiles Include="empty.txt" /><EmbeddedResource Include="empty.txt" />'
  green
  rm src/Lib/Empty.cs && green
}

# A rule may ask for any file. This generator stops the build at a text without a title.
text_of_any_ending() {
  mkdir -p src/Lib/{docs,.hidden/deep} && echo '# a' | tee src/Lib/docs/a.md src/Lib/.hidden/deep/a.log >/dev/null
  generator Two true
  cat >src/Gen/G.cs <<'EOF'
using Microsoft.CodeAnalysis;

namespace Gen;

[Generator]
public class G : IIncrementalGenerator
{
    private static readonly DiagnosticDescriptor Title = new("DOC1", "Title", "No title in {0}", "Docs", DiagnosticSeverity.Error, true);

    public void Initialize(IncrementalGeneratorInitializationContext context) => context.RegisterSourceOutput(context.AdditionalTextsProvider, (c, text) =>
    {
        if (text.GetText()?.ToString().StartsWith('#') != true) c.ReportDiagnostic(Diagnostic.Create(Title, null, Path.GetFileName(text.Path)));
    });
}
EOF
  project src/Lib/Lib.csproj '' '<ProjectReference Include="../Gen/Gen.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" /><AdditionalFiles Include="docs/**/*.md;.hidden/**/*.log" />'
  green . --lint
  echo a >src/Lib/docs/b.md && want 3 'No title in b.md' .
  rm src/Lib/docs/b.md && echo a >src/Lib/.hidden/deep/b.log && want 3 'No title in b.log' .
  rm src/Lib/.hidden/deep/b.log && green . --lint
  project src/Lib/Lib.csproj '' '<ProjectReference Include="../Gen/Gen.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" /><AdditionalFiles Include="gone.md" />'
  want 3 CS2001 . --lint
}

# Then an edit means whatever the step makes of it.
own_step_reads_a_file() {
  lib 'Made.A()'
  printf 'namespace Lib;\n\npublic static class Made\n{\n    public static int A() => 1;\n}\n' >src/Lib/made.txt
  # shellcheck disable=SC2016 # MSBuild reads the variable
  project src/Lib/Lib.csproj '' '<AdditionalFiles Include="made.txt" /></ItemGroup><Target Name="Make" BeforeTargets="CoreCompile"><Copy SourceFiles="made.txt" DestinationFiles="$(IntermediateOutputPath)Made.cs" /><ItemGroup><Compile Include="$(IntermediateOutputPath)Made.cs" /></ItemGroup></Target><ItemGroup>'
  green
  sed 's/A()/B()/' src/Lib/made.txt >"$work/made.b" && cat "$work/made.b" >src/Lib/made.txt
  want 3 'build failed' .
}

setting_from_a_file() {
  echo false >strict.txt
  # shellcheck disable=SC2016 # MSBuild reads the variable
  settings "<TreatWarningsAsErrors>\$([System.IO.File]::ReadAllText('\$(MSBuildThisFileDirectory)strict.txt').Trim())</TreatWarningsAsErrors>"
  printf 'namespace Lib;\n\npublic static class Calc\n{\n#warning later\n    public static int One() => 1;\n}\n' >src/Lib/Calc.cs
  green
  echo true >strict.txt
  want 3 CS1030 .
  # Also when the compiler is given the same file.
  echo false >strict.txt
  project src/Lib/Lib.csproj '' '<AdditionalFiles Include="../../strict.txt" />'
  green
  lib 2 && green
  printf 'namespace Lib;\n\npublic static class Calc\n{\n#warning later\n    public static int One() => 1;\n}\n' >src/Lib/Calc.cs
  green
  echo true >strict.txt
  want 3 CS1030 .
}

folder_that_a_condition_asks_for() {
  # shellcheck disable=SC2016 # MSBuild reads the variable
  settings '' '<PropertyGroup Condition="Exists('"'"'$(MSBuildThisFileDirectory)strict'"'"')"><LangVersion>nonsense</LangVersion></PropertyGroup>'
  green
  mkdir strict
  want 3 'build failed' .
}

# Named by the code itself.
file_that_a_comment_includes() {
  settings '<GenerateDocumentationFile>true</GenerateDocumentationFile><NoWarn>CS1591</NoWarn><WarningsAsErrors>CS1589</WarningsAsErrors>'
  mkdir "$work/told.$$" && echo '<a><b>Text.</b></a>' >"$work/told.$$/d.xml"
  printf 'namespace Lib;\n\n/// <include file="%s/d.xml" path="a/b"/>\npublic static class Calc\n{\n    public static int One() => 1;\n}\n' "$(native "$work/told.$$")" >src/Lib/Calc.cs
  green
  mv "$work/told.$$/d.xml" kept
  want 3 CS1589 .
  mv kept "$work/told.$$/d.xml"
  green
}

# When dncheck itself fails it says so, and where. Here it is told of one library twice.
says_that_it_failed() {
  want 0 'no issues found' .
  cp src/Lib/Lib.csproj good
  # shellcheck disable=SC2016 # these are for MSBuild
  sed 's#</Project>#<Target Name="Twice" AfterTargets="DnCheckPrepare"><WriteLinesToFile File="$(DnCheckFacts).given" Lines="reference=/a|/b;reference=/a|/b" /></Target></Project>#' good >src/Lib/Lib.csproj
  want 2 'dncheck itself failed at src/Lib/Lib.csproj' .
  { grep -q 'same key' "$out" && grep -q 'at DnCheck\.About\.Owners' "$out"; } || fail 'the first cause is not there'
  cat good >src/Lib/Lib.csproj && want 0 'no issues found' .
}

# The keys of a dictionary are a type inside it, without a type argument of its own.
keys_of_a_dictionary() {
  cat >src/Lib/Keys.cs <<'EOF'
using System.Collections.Immutable;

namespace Lib;

public record Key(int Number, int Other);

public class Unasked { public int DeadValue { get; set; } }

public static class Keys
{
    public static bool Run()
    {
        var all = new Dictionary<Key, int> { [new Key(1, 2)] = 1 };
        var names = new Dictionary<string, Unasked> { ["a"] = new Unasked { DeadValue = 1 } };
        var some = ImmutableHashSet.CreateBuilder<Key>();
        return all.Keys.Contains(new Key(1, 2)) && names.Keys.Contains("a") && some.Contains(new Key(1, 2));
    }
}
EOF
  lib '(Keys.Run() ? 1 : 0)' && only_dead src/Lib/Keys.cs
}

only_debug_lacks_a_file() {
  project src/Lib/Lib.csproj '' '<EmbeddedResource Include="gone.txt" Condition="'"'\$(Configuration)'"' == '"'Debug'"'" />'
  want 3 CS1566 .
  project src/Lib/Lib.csproj '<GenerateDocumentationFile Condition="'"'\$(Configuration)'"' == '"'Debug'"'">true</GenerateDocumentationFile><WarningsAsErrors>CS1591</WarningsAsErrors>'
  want 3 CS1591 .
}

# What the framework calls has no name in the code. What is dead beside it has Dead in its name.
web_conventions() {
  # Without that setting SDK 10 downloads the scripts of Blazor, and the Nix build has no network.
  cp -R "$here/web/." src/App/ && project src/App/App.csproj '<NoWarn>CA1822</NoWarn><RequiresAspNetWebAssets>false</RequiresAspNetWebAssets>' '<ProjectReference Include="../Lib/Lib.csproj" />'
  sed 's/Microsoft.NET.Sdk/Microsoft.NET.Sdk.Web/' src/App/App.csproj >"$work/conventions.csproj" && cat "$work/conventions.csproj" >src/App/App.csproj
  want 1 "'DeadType' is never used" . --dead-code
  ! grep '^src/App' "$out" | grep -v "'[A-Za-z]*Dead[A-Za-z]*'" || fail 'the framework uses these'
  grep -rhoE '\b[A-Za-z]*Dead[A-Za-z]*' src/App --include='*.cs' --include='*.razor' --include='*.cshtml' | sort -u >names
  { grep -q '^src/App/Components/Counter.razor:3: .*DeadService' "$out" && grep -q '^src/App/Pages/Sign.cshtml:6: .*DeadInPage' "$out"; } || fail 'a page is named by its own lines'
  while read -r name; do grep -q "'$name'" "$out" || fail "$name is dead"; done <names
}

# A test that writes a type out says nothing about production.
used_only_by_a_test() {
  mkdir src/Tests && project src/Tests/Tests.csproj '<IsTestProject>true</IsTestProject>' '<ProjectReference Include="../Lib/Lib.csproj" />'
  solution all src/App/App.csproj src/Lib/Lib.csproj src/Tests/Tests.csproj
  printf 'namespace Lib;\n\npublic record Answer(string Text);\n\npublic static class Calc\n{\n    public static int One() => new Answer("a") is null ? 1 : 2;\n}\n' >src/Lib/Calc.cs
  printf 'namespace Tests;\n\npublic static class T\n{\n    [System.Runtime.CompilerServices.ModuleInitializer]\n    internal static void Run() => Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new Lib.Answer("a")));\n}\n' >src/Tests/T.cs
  want 1 "\[dead-code/production\] NotAccessedPositionalProperty.Global: Positional property 'Text'" . --dead-code
  ! grep -q "\[dead-code/all\]" "$out" || fail 'the test does use it'
}

switch_of_sdk() {
  two_sdks "$work/dotnet"
  [ "${#sdks[@]}" -eq 2 ] || return 0
  pin "${sdks[0]}"
  green
  pin "${sdks[1]}"
  green
  pin "${sdks[0]}" && lib 2
  green
}

folder_under_two_names() {
  no_links "${FUNCNAME[0]}" && return 0
  settings '<ImplicitUsings>disable</ImplicitUsings>'
  mkdir src/Lib/Models && ln -s ../Lib/Models src/App/Models
  printf 'internal static class M\n{\n    internal static int A() => 1;\n}\n' >src/Lib/Models/M.cs
  lib 'M.A()' && printf 'namespace App;\n\npublic static class Program\n{\n    public static int Main() => Lib.Calc.One() + M.A();\n}\n' >src/App/Program.cs
  green
  printf 'internal static class U\n{\n    internal static int B() => 2;\n}\n' >src/Lib/Models/U.cs && lib 'M.A() + U.B()'
  sed 's/M.A();/M.A() + U.B();/' src/App/Program.cs >"$work/two.txt" && cat "$work/two.txt" >src/App/Program.cs
  green
  rm src/App/Models
  want 3 'build failed' .
  ln -s ../Lib/Models src/App/Models
  green
  # A whole folder goes, beside the one with two names and inside it.
  for gone in src/Lib/Gone src/Lib/Models/Gone; do
    mkdir "$gone" && printf 'internal static class G\n{\n    internal static int C() => 3;\n}\n' >"$gone/G.cs"
    want 1 'G.cs' .
    rm -r "$gone"
    green
  done
}

# Not a new C# file for a project: one of its other files, or a C# file that it leaves out and another project has.
edited_beside_a_new_file() {
  local n=0 file
  mkdir src/Lib/docs && echo one >src/Lib/docs/a.md && printf '[*.cs]\n' >src/Lib/.editorconfig
  printf 'namespace App;\n\ninternal static class Side\n{\n    internal static int X() => nameof(Program).Length;\n}\n' >src/Lib/Side.cs
  project src/Lib/Lib.csproj '' '<Compile Remove="Side.cs" /><AdditionalFiles Include="docs/*.md" />'
  project src/App/App.csproj '<OutputType>Exe</OutputType>' '<ProjectReference Include="../Lib/Lib.csproj" /><Compile Include="../Lib/Side.cs" />'
  printf 'namespace App;\n\npublic static class Program\n{\n    public static int Main() => Lib.Calc.One() + Side.X();\n}\n' >src/App/Program.cs
  green
  for file in src/Lib/docs/a.md src/Lib/.editorconfig src/Lib/Side.cs; do
    n=$((n + 1)) && echo '# edited' >"$work/line.txt"
    if [ "$file" = src/Lib/Side.cs ]; then echo '// edited' >"$work/line.txt"; fi
    cat "$work/line.txt" >>"$file" && echo '// new' >"src/Lib/New$n.cs"
    green
    cat "$work/line.txt" >>"$file" && rm "src/Lib/New$n.cs"
    green
  done
}

warnings_are_shown() {
  printf 'namespace Lib;\n\npublic static class Calc\n{\n    public static int One() => Environment.GetEnvironmentVariable("x").Length;\n}\n' >src/Lib/Calc.cs
  want 0 'Calc.cs(5,32): warning CS8602: ' .
  settings '<TreatWarningsAsErrors>true</TreatWarningsAsErrors>'
  want 3 'error CS8602' .
  settings '<NoWarn>CS8602</NoWarn>'
  want 0 '!CS8602' .
}

# A package can know better than the compiler, as EF Core does about a DbSet that nobody sets.
warnings_that_a_package_takes_back() {
  mkdir know
  # shellcheck disable=SC2016 # MSBuild reads the variable
  project know/Know.csproj '' '<Reference Include="Microsoft.CodeAnalysis" HintPath="$(MSBuildToolsPath)/Roslyn/bincore/Microsoft.CodeAnalysis.dll" Private="false" />'
  cat >know/Know.cs <<'EOF'
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public class Know : DiagnosticSuppressor
{
    private static readonly SuppressionDescriptor Set = new("KN1", "CS8618", "set elsewhere");
    public override ImmutableArray<SuppressionDescriptor> SupportedSuppressions => [Set];
    public override void ReportSuppressions(SuppressionAnalysisContext context)
    {
        foreach (var one in context.ReportedDiagnostics.Where(d => d.GetMessage().Contains("Known"))) context.ReportSuppression(Suppression.Create(Set, one));
    }
}
EOF
  dotnet build know -c Release -o know/out -v quiet
  project src/Lib/Lib.csproj '' '<Analyzer Include="../../know/out/Know.dll" />'
  printf 'namespace Lib;\n\npublic class Row\n{\n    public string Known { get; set; }\n}\n' >src/Lib/Row.cs
  want 1 '!CS8618' . --dead-code
  settings '<TreatWarningsAsErrors>true</TreatWarningsAsErrors>'
  want 1 '!CS8618' . --dead-code
  sed 's/Known/Other/' src/Lib/Row.cs >"$work/row.txt" && cat "$work/row.txt" >src/Lib/Row.cs
  want 3 CS8618 .
}

web() { # <what it registers> <more code>
  sed 's/Microsoft.NET.Sdk"/Microsoft.NET.Sdk.Web"/' src/App/App.csproj >"$work/${FUNCNAME[1]}.txt" && cat "$work/${FUNCNAME[1]}.txt" >src/App/App.csproj
  printf 'using App;\nusing Microsoft.AspNetCore.Mvc;\n\nvar builder = WebApplication.CreateBuilder(args);\n%b\nvar app = builder.Build();\nConsole.WriteLine(Lib.Calc.One());\napp.Run();\n' "$1" >src/App/Program.cs
}

api_controller() {
  web 'builder.Services.AddControllers();'
  printf 'using Microsoft.AspNetCore.Mvc;\n\nnamespace App;\n\n[ApiController]\n[Route("a")]\npublic class AController : ControllerBase\n{\n    [HttpGet]\n    public int Get() => 1;\n\n    public int NoVerb() => 1;\n\n    [NonAction]\n    public int DeadHelper() => 2;\n\n    public static int DeadStatic() => 3;\n\n    public int DeadSize { get; set; }\n}\n\n[ApiController]\npublic class BController\n{\n    [HttpGet("b")]\n    public int Get() => 1;\n\n    public int DeadWithoutRoute() => 1;\n}\n' >src/App/Api.cs
  want 1 DeadWithoutRoute . --dead-code
  [ "$(grep -c 'dead-code/all' "$out")" -eq 4 ] && [ "$(grep 'dead-code/all' "$out" | grep -vc Dead)" -eq 0 ] || fail 'the four that start with Dead, and no other'
}

controller_by_name() {
  web ''
  printf 'namespace App;\n\npublic class MotorController\n{\n    public int Turn(int speed) => speed;\n}\n' >src/App/Motor.cs
  want 1 "'MotorController' is never used" . --dead-code
  web 'builder.Services.AddControllers();'
  green . --dead-code
}

# Options and JSON: the program names the type once, and a library makes it, with all that it holds. Who reads it is our own code.
made_from_settings() {
  web 'Console.WriteLine(builder.Configuration.GetSection("a").Get<Mail>()?.Hosts[0].Name);\nbuilder.Services.Configure<Shop>(builder.Configuration.GetSection("b"));\nbuilder.Services.AddOptions<Bank>().Bind(builder.Configuration.GetSection("c")).ValidateDataAnnotations();\nvar bound = new Bound();\nbuilder.Configuration.Bind(bound);\nConsole.WriteLine(builder.Configuration.GetSection("d").Get(typeof(ByType)));\nusing var log = LoggerFactory.Create(_ => { });\nlog.CreateLogger("a").LogInformation("{@Logged}", builder.Configuration.Get<Logged>());\nSettings.Registration.Tell<Registered>("e");\nSettings.Registration.RegisterOption<Registered>(builder.Services, "e").PostConfigure(r => r.DeadChanged = 1);'
  mkdir settings && project settings/Settings.csproj '' '<FrameworkReference Include="Microsoft.AspNetCore.App" />'
  printf 'using Microsoft.Extensions.DependencyInjection;\nusing Microsoft.Extensions.Options;\n\nnamespace Settings;\n\npublic static class Registration\n{\n    public static OptionsBuilder<T> RegisterOption<T>(IServiceCollection services, string key) where T : class => services.AddOptions<T>().BindConfiguration(key);\n\n    public static void Tell<T>(string key) => Console.WriteLine(key);\n}\n' >settings/Settings.cs
  dotnet build settings -c Release -o packages -v quiet
  sed 's|</Project>|<ItemGroup><Reference Include="Settings" HintPath="../../packages/Settings.dll" /></ItemGroup></Project>|' src/App/App.csproj >app && cat app >src/App/App.csproj
  cat >src/App/Options.cs <<'EOF'
using Microsoft.Extensions.Options;

namespace App;

public class Mail
{
    public List<Server> Hosts { get; set; } = [];

    public int DeadPort { get; set; }
}

public class Server
{
    public string? Name { get; set; }

    public string? DeadSetting { get; set; }

    public int DeadMethod() => 1;
}

public class Shop
{
    public int Size { get; set; }

    public int DeadSize { get; set; }

    public Room? Room { get; set; }
}

public class Room
{
    public int DeadInside { get; set; }
}

public class Bank
{
    [System.ComponentModel.DataAnnotations.Range(1, 2)]
    public int DeadRate { get; set; }
}

public class Bound
{
    public int DeadValue { get; set; }
}

public class ByType
{
    public int DeadNumber { get; set; }
}

public class Logged
{
    public int Number { get; set; }
}

// A package that answers with .NET's options only fills it.
public class Registered
{
    public int DeadPlace { get; set; }

    public int DeadChanged { get; set; }
}

[Microsoft.AspNetCore.Mvc.ApiController]
[Microsoft.AspNetCore.Mvc.Route("a")]
public class ShopController(IOptions<Shop> shop) : Microsoft.AspNetCore.Mvc.ControllerBase
{
    [Microsoft.AspNetCore.Mvc.HttpGet]
    public string Get() => $"{shop.Value.Size}{shop.Value.Room}";
}
EOF
  want 1 DeadMethod . --dead-code
  grep '\[dead-code/all\]' "$out" | sed "s/.*'\(.*\)'.*/\1/" | sort >"$out.found"
  grep -o 'Dead[A-Z][A-Za-z]*' src/App/Options.cs | sort -u | diff - "$out.found" || fail 'the names that start with Dead, and no others, must be reported'
}

# Autofac and Scrutor register the classes of an assembly under their interfaces.
invoke_of_somebody_else() {
  mkdir library && project library/Library.csproj '' && cp "$here/library/Library.cs" library/
  dotnet build library -c Release -o library/out -v quiet
  project src/Lib/Lib.csproj '' '<Reference Include="Library" HintPath="../../library/out/Library.dll" />'
  printf 'using System.Text.Json;\n\nnamespace Lib;\n\npublic class Sent\n{\n    public int Seen { get; set; }\n}\n\npublic static class Calc\n{\n    public static int One()\n    {\n        var back = new Library.MethodInfo().Invoke(null, [new Sent { Seen = 1 }]);\n        return JsonSerializer.Serialize(new object?[] { back }).Length;\n    }\n}\n' >src/Lib/Calc.cs
  green
}

container_scan() {
  mkdir library && project library/Library.csproj '' && cp "$here/library/Library.cs" library/
  dotnet build library -c Release -o library/out -v quiet
  project src/Lib/Lib.csproj '' '<Reference Include="Library" HintPath="../../library/out/Library.dll" />'
  cat >src/Lib/Ships.cs <<'EOF'
namespace Lib;

public interface IShip
{
    int Go();
}

public class Fast : IShip
{
    public int Go() => 1;

    public int DeadBeside() => 2;
}

public class Checked : Library.IValidator<int>;

public class DeadAlone : IDisposable
{
    public void Dispose() => GC.SuppressFinalize(this);
}

public static class Harbour
{
    public static int Run(IShip? one) => one?.Go() ?? 0;
}
EOF
  scan() { printf 'namespace Lib;\n\npublic static class Calc\n{\n    public static int One()\n    {\n        %s\n        return Harbour.Run(null);\n    }\n}\n' "$1" >src/Lib/Calc.cs; }
  scan 'Library.Scans.RegisterAssemblyTypes(typeof(IShip).Assembly);' && only_dead src/Lib/Ships.cs
  scan 'Library.Scans.FromAssemblyOf<IShip>();' && only_dead src/Lib/Ships.cs
  scan 'Library.Scans.FromAssemblyOf<string>();' && want 1 "'Fast' is never used" . --dead-code
}

# Windows calls these by their number, so one that nobody uses has to stay for the ones after it.
com_interfaces() {
  settings '<AllowUnsafeBlocks>true</AllowUnsafeBlocks>'
  cat >src/Lib/Com.cs <<'EOF'
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Lib;

[ComImport, Guid("00000000-0000-0000-0000-000000000001"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IOld
{
    void Reserved(int flags);

    int State { get; }

    int Count();
}

[GeneratedComInterface, Guid("00000000-0000-0000-0000-000000000002")]
public partial interface INew
{
    void Reserved(int flags);

    int Count();
}

[ComImport, Guid("00000000-0000-0000-0000-000000000003"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface DeadOld
{
    int Nobody();
}

public interface IPlain
{
    int DeadPlain(int flags);

    int Count();
}

public static class Com
{
    public static int Run(object one) => one switch { IOld old => old.Count(), INew other => other.Count(), IPlain plain => plain.Count(), _ => 0 };
}
EOF
  lib 'Com.Run(1)' && only_dead src/Lib/Com.cs
}

# Microsoft.Build.NoTargets does this: a project for files or scripts, with a compile step that does nothing.
nothing_to_compile() {
  mkdir src/Files && echo text >src/Files/notes.txt
  no_step() { echo "<Project><Import Project=\"Sdk.props\" Sdk=\"Microsoft.NET.Sdk\" /><PropertyGroup><EnableDefaultCompileItems>$1</EnableDefaultCompileItems><SkipCopyBuildProduct>true</SkipCopyBuildProduct><ProduceReferenceAssembly>false</ProduceReferenceAssembly></PropertyGroup><Import Project=\"Sdk.targets\" Sdk=\"Microsoft.NET.Sdk\" />${2:-<Target Name=\"CoreCompile\" />}</Project>" >src/Files/Files.csproj; }
  no_step false && solution all src/App/App.csproj src/Lib/Lib.csproj src/Files/Files.csproj
  green
  want 0 'these projects compile nothing (1): src/Files/Files.csproj' .
  dead src/Lib/B.cs Lib B && want 1 "'B' is never used" . --dead-code && rm src/Lib/B.cs
  # As Microsoft.Build.NoTargets does it.
  # shellcheck disable=SC2016 # MSBuild reads the variables
  no_step false '<Target Name="CoreCompile" DependsOnTargets="$(CoreCompileDependsOn)"><CallTarget Targets="$(TargetsTriggeredByCompilation)" Condition="'"'$(TargetsTriggeredByCompilation)' != ''"'" /></Target>'
  green
  green
  # Code that nobody compiles could use anything.
  no_step true && dead src/Files/C.cs Files C
  want 2 'Files.csproj' .
  # One that just lies there is no code of this project.
  no_step false
  green
  # What is left of the time when it had code could be of now.
  mkdir -p src/Files/bin/Debug/net && echo old >src/Files/bin/Debug/net/Files.dll
  want 2 'Is that from before' .
  rm -r src/Files/bin
  green
  solution all src/Files/Files.csproj
  want 2 'no project here compiles anything' .
}

# own_step <before the compiler> <sources, or nothing for no compiler> <properties> <assembly> [target after an empty compile step]: src/Own compiles by itself, with a list that dncheck does not see. Lib.Extra is used there, so nobody may call it unused.
own_step() {
  local target='<Target Name="CoreCompile">' compiler="<Csc Sources=\"$2\" References=\"@(ReferencePathWithRefAssemblies)\" OutputAssembly=\"$4\" TargetType=\"library\" ToolExe=\"\$(CscToolExe)\" ToolPath=\"\$(CscToolPath)\" />"
  [ -z "${5:-}" ] || target="<Target Name=\"CoreCompile\" /><Target Name=\"$5\" AfterTargets=\"CoreCompile\">"
  [ -n "$2" ] || compiler=''
  mkdir -p src/Own && echo 'namespace Lib; public static class Extra { public static int One() => 1; }' >src/Lib/Extra.cs
  echo 'namespace Own { public static class Dead { public static int Two() => Lib.Extra.One() + 1; } }' >src/Own/Mine.txt
  cp src/Own/Mine.txt src/Own/Mine.cs
  echo "<Project><Import Project=\"Sdk.props\" Sdk=\"Microsoft.NET.Sdk\" /><PropertyGroup><EnableDefaultCompileItems>false</EnableDefaultCompileItems><ProduceReferenceAssembly>false</ProduceReferenceAssembly>$3</PropertyGroup><ItemGroup><Mine Include=\"Mine.cs\" /><ProjectReference Include=\"../Lib/Lib.csproj\" /></ItemGroup><Import Project=\"Sdk.targets\" Sdk=\"Microsoft.NET.Sdk\" />$target$1$compiler</Target></Project>" >src/Own/Own.csproj
  solution all src/App/App.csproj src/Lib/Lib.csproj src/Own/Own.csproj
}
not_seen() {
  want 2 'src/Own/Own.csproj: it' .
  ! grep -q "'Extra'" "$out" || fail 'Lib.Extra is used'
}
no_copy='<SkipCopyBuildProduct>true</SkipCopyBuildProduct>'

own_compile_step() {
  own_step '' '@(Mine)' '' '@(IntermediateAssembly)'
  not_seen
  not_seen
  solution all src/Own/Own.csproj
  not_seen
}

# shellcheck disable=SC2016 # MSBuild reads the variables
own_step_with_a_new_file() {
  own_step '<Copy SourceFiles="Mine.txt" DestinationFiles="$(IntermediateOutputPath)Mine.cs" /><ItemGroup><Compile Include="$(IntermediateOutputPath)Mine.cs" /></ItemGroup>' '@(Compile)' '' '@(IntermediateAssembly)'
  not_seen
}

# shellcheck disable=SC2016 # MSBuild reads the variables
own_step_below_obj() {
  own_step '<MakeDir Directories="$(IntermediateOutputPath)custom" />' '@(Mine)' "$no_copy" '$(IntermediateOutputPath)custom/Own.dll'
  not_seen
}

# shellcheck disable=SC2016 # MSBuild reads the variables
own_step_outside_bin() {
  own_step '<MakeDir Directories="$(OutDir)" />' '@(Mine)' "$no_copy<OutDir>../../elsewhere/</OutDir>" '$(OutDir)$(TargetFileName)'
  not_seen
}

own_step_under_another_name() {
  own_step '<MakeDir Directories="../../elsewhere" />' '@(Mine)' "$no_copy" '../../elsewhere/Another.dll'
  not_seen
}

# Its compile step is empty, and another one compiles.
own_step_beside_an_empty_one() {
  own_step '<MakeDir Directories="../../elsewhere" />' '@(Mine)' "$no_copy" '../../elsewhere/Another.dll' Mine
  not_seen
}

# A part of the project that is only there for this solution.
own_step_for_one_solution() {
  own_step '<MakeDir Directories="../../elsewhere" />' '@(Mine)' "$no_copy" '../../elsewhere/Another.dll' Mine
  { echo '<Project>' && grep -o '<Target Name="Mine".*</Target>' src/Own/Own.csproj && echo '</Project>'; } >src/Own/mine.targets
  # shellcheck disable=SC2016 # MSBuild reads the variables
  sed -i.bak 's#<Target Name="Mine".*</Target>#<Import Project="mine.targets" Condition="'"'\$(SolutionName)|\$(SolutionFileName)|\$(SolutionExt)' == 'all|all.$sln|.$sln'"'" />#' src/Own/Own.csproj
  not_seen
}

# Something else can start a compiler, a script for example. Then only the assembly shows it, below obj or where the project puts what it built.
# shellcheck disable=SC2016 # MSBuild reads the variables
own_step_by_other_means() {
  own_step '<MakeDir Directories="$(IntermediateOutputPath)custom" /><Touch Files="$(IntermediateOutputPath)custom/Own.dll" AlwaysCreate="true" />' '' "$no_copy" '' Mine
  not_seen
  rm -r src/Own/obj
  own_step '<MakeDir Directories="$(OutDir)" /><Touch Files="$(TargetPath)" AlwaysCreate="true" />' '' "$no_copy<OutDir>../../elsewhere/</OutDir>" '' Mine
  not_seen
}

# A project of Microsoft.Build.Traversal compiles nothing itself. That package cannot be downloaded here, so this one does what it does.
traversal() {
  rm "all.$sln"
  export NUGET_PACKAGES="$work/${FUNCNAME[0]}.packages"
  mkdir -p "$NUGET_PACKAGES/traversal"
  # shellcheck disable=SC2016 # MSBuild reads the variables
  echo '<Project InitialTargets="SkipProjects"><PropertyGroup><TraversalProjectNames>dirs.proj</TraversalProjectNames></PropertyGroup><Import Project="$(MSBuildToolsPath)/Microsoft.Common.targets" /><Target Name="SkipProjects"><ItemGroup><NotThere Include="@(ToSkip)" Condition="!Exists('"'%(ToSkip.Identity)'"')" /></ItemGroup></Target><Target Name="Build"><MSBuild Projects="@(ProjectReference)" Targets="Build" /></Target></Project>' >"$NUGET_PACKAGES/traversal/Sdk.targets"
  # shellcheck disable=SC2016 # MSBuild reads the variables
  echo '<Project><Import Project="$(MSBuildExtensionsPath)/$(MSBuildToolsVersion)/Microsoft.Common.props" /><ItemGroup><ProjectReference Include="src/*/*.csproj" /></ItemGroup><Import Project="$(NUGET_PACKAGES)/traversal/Sdk.targets" /></Project>' >dirs.proj
  green
  green
  mkdir src/New && project src/New/New.csproj '' && dead src/New/Dead.cs New Dead
  want 1 "'Dead' is never used" .
  echo broken >>src/New/Dead.cs
  want 3 'build failed' .
}

plain_words() {
  want 0 'usage: dncheck' --help
  want 2 "does not know '--nonsense'" --nonsense
  # Whoever may do everything can read this too.
  [ -z "$(command -v cygpath)" ] && [ "$(id -u)" -ne 0 ] || return 0
  chmod 000 src/Lib/Calc.cs
  want 3 'Calc.cs' .
  chmod 644 src/Lib/Calc.cs
  green
}

default_rules() {
  printf 'namespace Lib;\n\npublic readonly record struct Money(int Value)\n{\n    public static Money operator +(Money a, Money b) => new(a.Value + b.Value);\n\n    public static implicit operator Money(int value) => new(value);\n\n    public int Twice => this.Value * 2;\n}\n' >src/Lib/Money.cs
  green . --lint
  printf '[*.cs]\ncsharp_style_expression_bodied_operators = false:silent\ncsharp_style_expression_bodied_properties = false:silent\n' >.editorconfig
  green . --lint
  printf '[*.cs]\ncsharp_style_expression_bodied_operators = false:suggestion\n' >.editorconfig
  want 1 'Money.cs:5: \[lint\] IDE0024' . --lint
  ! grep -q IDE0025 "$out" || fail 'nobody asked for IDE0025'
}

used_code() {
  cp "$here/used/Lib.cs" src/Lib/Used.cs
  lib 'Used.Run()'
  green . --dead-code
}

# Behind each line stands what JetBrains says about it. Nobody may say more, or less.
rules_of_jetbrains() {
  rm src/Lib/Calc.cs && cp "$here"/rules/Lib/*.cs src/Lib/ && cp "$here"/rules/App/*.cs src/App/
  # Their code asks for C# 14.
  case "$sdk" in 8.* | 9.*) rm src/{Lib,App}/{Field,PartialMembers}.cs ;; esac
  settings '<AllowUnsafeBlocks>true</AllowUnsafeBlocks>'
  want 1 'issue(s)' . --dead-code
  grep 'dead-code/all' "$out" | tr -d '\r' | sed 's/^\([^:]*:[0-9]*\): \[[^]]*\] \([A-Za-z.]*\):.*/\1 \2/' | LC_ALL=C sort >"$out.found"
  grep -rn ' // ' src --include='*.cs' | tr -d '\r' | sed 's|^\([^:]*:[0-9]*\):.* // |\1 |' | while read -r at rules; do for rule in $rules; do echo "$at $rule"; done; done | LC_ALL=C sort >"$out.planted"
  [ "$(wc -l <"$out.planted")" -gt 90 ] || fail 'the planted lines were not read'
  diff "$out.planted" "$out.found" || fail 'other findings than the planted ones'
}

run() {
  out="$work/$1.answer"
  mkdir -p "$work/$1/src/App" "$work/$1/src/Lib" && cd "$work/$1"
  settings && lib 1
  solution all src/App/App.csproj src/Lib/Lib.csproj
  project src/App/App.csproj '<OutputType>Exe</OutputType>' '<ProjectReference Include="../Lib/Lib.csproj" />'
  project src/Lib/Lib.csproj ''
  printf 'namespace App;\n\npublic static class Program\n{\n    public static int Main() => Lib.Calc.One();\n}\n' >src/App/Program.cs
  "$1"
}

# What dncheck could not look at is never "as before". In a linked folder each file is a relative link, and one leads to the next.
linked_settings() {
  no_links "${FUNCNAME[0]}" && return 0
  local away="$work/${FUNCNAME[0]}.out"
  mkdir -p "$away/real" "$away/view" && warned && strict false "$away/real/c.props"
  ln -s ../real/c.props "$away/view/c.props" && ln -s "$away/view" src/cfg && ln -s cfg/c.props src/two.props
  imports ../two.props
  green
  strict 'true ' "$away/real/c.props"
  want 3 'build failed' .
}

linked_code() {
  no_links "${FUNCNAME[0]}" && return 0
  local away="$work/${FUNCNAME[0]}.out"
  mkdir -p "$away/real" "$away/view" && ln -s "$away/view" src/Lib/linked && lib 'linked.L.X()'
  printf 'namespace Lib.linked;\n\npublic static class L\n{\n    public static int X() => 1;\n}\n' >"$away/real/L.cs"
  printf '[*.cs]\ndotnet_diagnostic.CA2211.severity = none\n' >"$away/real/.editorconfig"
  ln -s ../real/L.cs "$away/view/L.cs" && ln -s ../real/.editorconfig "$away/view/.editorconfig"
  green
  green
  echo broken >>"$away/real/L.cs"
  want 3 'build failed' .
}

# Editors leave such links as a mark: C# to every pattern, and no file behind them.
link_to_nothing() {
  no_links "${FUNCNAME[0]}" && return 0
  green
  ln -s someone@nowhere src/Lib/.#Calc.cs
  want 3 'Calc.cs' .
  want 3 'Calc.cs' .
  rm src/Lib/.#Calc.cs
  green
  ln -s someone@nowhere src/Lib/.#Calc.cs
  want 3 'Calc.cs' .
  echo '// here' >src/Lib/someone@nowhere
  green
}

package_files() {
  export NUGET_PACKAGES="$work/${FUNCNAME[0]}.packages"
  local file="$NUGET_PACKAGES/team/team.props"
  mkdir -p "$NUGET_PACKAGES/team" && strict false "$file" && warned && imports "$(native "$file")"
  green
  touch -r "$file" "$work/${FUNCNAME[0]}.date" && strict 'true ' "$file" && touch -r "$work/${FUNCNAME[0]}.date" "$file"
  want 3 'build failed' .
  strict false "$file"
  green
  # The same name leads to another file, just as old and as long.
  if ! no_links "${FUNCNAME[0]}"; then
    mv "$file" "$work/${FUNCNAME[0]}.a" && strict 'true ' "$work/${FUNCNAME[0]}.b" && old "$work/${FUNCNAME[0]}".[ab]
    ln -s "$work/${FUNCNAME[0]}.a" "$file"
    green
    ln -sfn "$work/${FUNCNAME[0]}.b" "$file"
    want 3 'build failed' .
    rm "$file" && strict false "$file"
    green
  fi
  # The build itself changes it, after it was read.
  strict 'true ' "$work/${FUNCNAME[0]}.next"
  project src/App/App.csproj '<OutputType>Exe</OutputType>' '<ProjectReference Include="../Lib/Lib.csproj" /></ItemGroup><Target Name="Swap" BeforeTargets="CoreCompile"><Exec Command="cp &quot;'"$(native "$work/${FUNCNAME[0]}.next")"'&quot; &quot;'"$(native "$file")"'&quot;" /></Target><ItemGroup>'
  want 3 'build failed' .
  strict false "$file" && project src/App/App.csproj '<OutputType>Exe</OutputType>' '<ProjectReference Include="../Lib/Lib.csproj" />'
  green
  no_locks "${FUNCNAME[0]}" && return 0
  chmod 000 "$file"
  want 3 'build failed' .
  chmod 644 "$file"
  green
}

# On a new machine the packages are unpacked while this runs, and that is no reason to start over.
new_packages() {
  mkdir -p feed && (cd feed && printf '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>%s</TargetFramework><PackageId>Team.Pack</PackageId></PropertyGroup></Project>' "$net" >Team.Pack.csproj && echo 'namespace Team; public static class Pack { public static int One() => 1; }' >Pack.cs && dotnet pack -c Release -o . -v quiet) >/dev/null
  mkdir -p "$work/${FUNCNAME[0]}.feed" && mv feed/*.nupkg "$work/${FUNCNAME[0]}.feed/" && rm -rf feed
  printf '<configuration><packageSources><clear /><add key="here" value="%s" /></packageSources></configuration>' "$(native "$work/${FUNCNAME[0]}.feed")" >nuget.config
  project src/Lib/Lib.csproj '' '<PackageReference Include="Team.Pack" Version="1.0.0" />' && lib 'Team.Pack.One()'
  export NUGET_PACKAGES="$work/${FUNCNAME[0]}.packages"
  green
  [ -d "$NUGET_PACKAGES/team.pack" ] || fail 'nothing was unpacked'
  green
}

# A step may read what dncheck cannot list, or what lies behind a link, even when it hides behind other names.
steps_by_other_names() {
  no_links "${FUNCNAME[0]}" && return 0
  mkdir "$work/${FUNCNAME[0]}.out" && echo 0 >"$work/${FUNCNAME[0]}.out/a.txt" && ln -s "$work/${FUNCNAME[0]}.out" gate
  # shellcheck disable=SC2016 # MSBuild reads the variables
  project src/Lib/Lib.csproj '<HostToRun>_CreateAppHost</HostToRun>' '</ItemGroup><Target Name="_CreateAppHost" /><Target Name="Early" BeforeTargets="CoreCompile" DependsOnTargets="$(HostToRun)" /><Target Name="Look" BeforeTargets="_CreateAppHost"><Copy SourceFiles="../../gate/a.txt" DestinationFolder="$(IntermediateOutputPath)" /></Target><ItemGroup>'
  green
  rm "$work/${FUNCNAME[0]}.out/a.txt"
  want 3 'build failed' .
}

folders_for_a_step() {
  mkdir docs "$work/${FUNCNAME[0]}.out" && echo 0 >docs/a.txt
  # shellcheck disable=SC2016 # MSBuild reads the variables
  echo '<Project><Target Name="Look" BeforeTargets="CoreCompile"><Error Text="told to stop" Condition="'"\$([System.IO.File]::ReadAllText('\$(MSBuildThisFileDirectory)docs/a.txt').Trim()) == 5"'" /></Target></Project>' >Directory.Build.targets
  if ! no_locks "${FUNCNAME[0]}"; then
    chmod 311 docs
    green
    echo 5 >docs/a.txt
    want 3 'told to stop' .
    chmod 755 docs
    # Nobody can enter this one, and everybody can see its date.
    # shellcheck disable=SC2016 # MSBuild reads the variables
    echo '<Project><Target Name="Look" BeforeTargets="CoreCompile"><Error Text="told to stop" Condition="'"\$([System.IO.Directory]::GetLastWriteTime('\$(MSBuildThisFileDirectory)closed').Year) == 2000"'" /><Exec Command="exit 0" /></Target></Project>' >"$work/${FUNCNAME[0]}.targets"
    mkdir closed && touch -t 200101010000 closed && chmod 000 closed && cp Directory.Build.targets "$work/${FUNCNAME[0]}.first" && cat "$work/${FUNCNAME[0]}.targets" >Directory.Build.targets
    green
    touch -t 200006010000 closed
    want 3 'told to stop' .
    rmdir closed && cat "$work/${FUNCNAME[0]}.first" >Directory.Build.targets
  fi
  no_links "${FUNCNAME[0]}" && return 0
  rm -r docs && ln -s "$work/${FUNCNAME[0]}.out" docs && echo 0 >docs/a.txt
  green
  echo 5 >docs/a.txt
  want 3 'told to stop' .
}

gone_while_it_builds() {
  local file
  file="$(native "$work/${FUNCNAME[0]}.props")"
  strict false "$file" && warned
  imports "$file" "<Target Name=\"Gone\" BeforeTargets=\"CoreCompile\"><Delete Files=\"$file\" /></Target>"
  want 3 'build failed' .
  want 3 'build failed' .
}

sources_of_the_user() {
  case "$(uname -s)" in MINGW* | MSYS*) return 0 ;; esac
  export HOME="$work/${FUNCNAME[0]}.home" DOTNET_CLI_HOME="$work/${FUNCNAME[0]}.home"
  mkdir -p "$HOME"
  green
  local file
  file="$(find "$HOME" -iname nuget.config | head -n 1)"
  [ -n "$file" ] || fail 'NuGet wrote no settings of its own'
  # MSBuild has a folder there too. A Mac asks the system for it, and not HOME.
  export MSBuildUserExtensionsPath="$HOME/MSBuild"
  local settings="$MSBuildUserExtensionsPath/Current/Imports/Microsoft.Common.props/ImportBefore" && warned
  green
  mkdir -p "$settings" && strict true "$settings/mine.props"
  want 3 'build failed' .
  rm "$settings/mine.props"
  green
  echo '<configuration><broken' >"$file"
  want 3 'build failed' .
}

response_file_in_another() {
  local away="$work/${FUNCNAME[0]}.out"
  mkdir "$away" && warned && away="$(native "$away")"
  echo "@$away/a.rsp" >Directory.Build.rsp && echo "@$away/b.rsp" >"$away/a.rsp" && echo '-p:Other=1' >"$away/b.rsp"
  green
  echo '-p:TreatWarningsAsErrors=true' >"$away/b.rsp"
  want 3 'build failed' .
}

# Both files are older than anything that was built.
environment_names_another_file() {
  warned && strict false one.props && strict true two.props && old one.props two.props
  # shellcheck disable=SC2016 # MSBuild reads the variable
  imports '$(TEAM_PROPS)'
  TEAM_PROPS="$(native "$PWD/one.props")" want 0 'no issues' .
  TEAM_PROPS="$(native "$PWD/two.props")" want 3 'build failed' .
  TEAM_PROPS="$(native "$PWD/one.props")" want 0 'no issues' .
}

# Nobody can read this one, and the build only asks whether it is there.
unreadable_files() {
  no_locks "${FUNCNAME[0]}" && return 0
  mkfifo src/Lib/pipe.zzz run && echo x >src/Lib/secret.zzz && cp src/Lib/secret.zzz src/Lib/id_rsa && chmod 000 src/Lib/secret.zzz src/Lib/id_rsa
  mkdir -m 711 data && mkdir -m 000 locked && ln -s loop loop
  green
  project src/Lib/Lib.csproj "</PropertyGroup><PropertyGroup Condition=\"Exists('secret.zzz')\"><Mine>1</Mine>"
  green
  chmod 644 src/Lib/secret.zzz
  green
}

# As a full disk or a crash leaves it. The file whose line is lost would be dead code.
damaged_facts() {
  local kind file found
  for kind in line empty half facts none_facts zero_facts; do
    rm -f src/Lib/Zed.cs && lib 1
    green
    dead src/Lib/Zed.cs Lib Zed
    want 1 "'Zed' is never used" .
    found=""
    while read -r file; do
      case "$kind:$file" in
      line:*.given) grep -v '^reference=' "$file" >"$work/$kind.damaged" ;;
      empty:*.given) : >"$work/$kind.damaged" ;;
      half:*.given | facts:*.dncheck) head -c $(($(wc -c <"$file") / 2)) "$file" >"$work/$kind.damaged" ;;
      none_facts:*.dncheck) : >"$work/$kind.damaged" ;;
      zero_facts:*.dncheck) head -c "$(wc -c <"$file")" /dev/zero >"$work/$kind.damaged" ;;
      *) continue ;;
      esac
      touch -r "$file" "$work/$kind.damaged" && cat "$work/$kind.damaged" >"$file" && touch -r "$work/$kind.damaged" "$file" && found=yes
    done < <(find src -name '*.dncheck*' -type f)
    [ -n "$found" ] || fail "found nothing to damage: $kind"
    # It notices, and makes them again.
    want 1 "'Zed' is never used" .
  done
}

# The next one is for another configuration, and the build that the killed one left behind goes on beside it.
killed_with_another_configuration() {
  local log="$work/${FUNCNAME[0]}.txt"
  : >"$log"
  # shellcheck disable=SC2016 # MSBuild reads the variables
  project src/Lib/Lib.csproj '' '</ItemGroup><Target Name="Slow" BeforeTargets="CoreCompile"><WriteLinesToFile File="'"$(native "$log")"'" Lines="start" /><Exec Command="sleep 6" /><WriteLinesToFile File="'"$(native "$log")"'" Lines="end" /></Target><ItemGroup>'
  "${dncheck[@]}" . -c Release >"$out.killed" 2>&1 &
  local left=300
  until [ -s "$log" ] || [ "$((left -= 1))" -eq 0 ]; do sleep 0.1; done
  kill -9 $! && ! wait $!
  want 0 'no issues' . -c Debug
  dead src/Lib/Dead.cs Lib Dead
  want 1 "'Dead' is never used" . -c Debug
}

killed_and_again() {
  green
  local time number=0
  for time in 0.3 0.45 0.6 0.8 1.1; do
    number=$((number + 1)) && echo "<Project><!-- $number --></Project>" >Directory.Build.targets
    "${dncheck[@]}" . >"$out.killed" 2>&1 &
    sleep "$time" && { kill -9 $! 2>/dev/null || true; }
    wait $! || true
    green
  done
}

# What nixpkgs adds to its SDKs on a Mac. It signs what was built, so no code comes from it.
host_is_signed() {
  cat >"$work/${FUNCNAME[0]}.proj" <<'XML'
<Project>
  <Target Name="SignAppHost" AfterTargets="_CreateAppHost"
          Condition="'$(AppHostIntermediatePath)' != ''
                     and ($(RuntimeIdentifier.StartsWith('osx')) or $(AppHostRuntimeIdentifier.StartsWith('osx')))">
    <Exec Command='/nix/store/7z1a-sigtool-0.1.3/bin/codesign -f -s - "$(AppHostIntermediatePath)" 2>&amp;1'/>
  </Target>
  <Target Name="UnsignBundle" BeforeTargets="GenerateSingleFileBundle"
          Condition="'$(PublishedSingleFileName)' != ''
                     and ($(RuntimeIdentifier.StartsWith('osx')) or $(AppHostRuntimeIdentifier.StartsWith('osx')))">
    <Exec Command='/nix/store/7z1a-sigtool-0.1.3/bin/codesign --remove-signature "@(FilesToBundle)" 2>&amp;1' Condition="'%(FilesToBundle.RelativePath)' == '$(PublishedSingleFileName)'"/>
  </Target>
  <Target Name="SignBundle" AfterTargets="GenerateSingleFileBundle"
          Condition="'$(PublishedSingleFilePath)' != ''
                     and ($(RuntimeIdentifier.StartsWith('osx')) or $(AppHostRuntimeIdentifier.StartsWith('osx')))">
    <Exec Command='/nix/store/7z1a-sigtool-0.1.3/bin/codesign -f -s - "$(PublishedSingleFilePath)" 2>&amp;1'/>
  </Target>
</Project>
XML
  settings '' "<Import Project=\"$(native "$work/${FUNCNAME[0]}.proj")\" />"
  green
  lib 2
  green
}

# A project file from outside may never change, as in the Nix store, and still ask for files of this repository.
outside_project_file() {
  local away="$work/${FUNCNAME[0]}.out" kind text file content
  mkdir "$away" src/shared && warned
  while IFS='~' read -r kind text file content; do
    echo "== $kind"
    rm -rf src/shared/* && echo 0 >src/level.txt && echo "<Project>$text</Project>" >"$away/$kind.targets"
    echo "<Project><Import Project=\"$(native "$away/$kind.targets")\" /></Project>" >Directory.Build.targets
    green
    echo "$content" >"$file"
    want 3 'build failed' .
  done < <(
    sed -e "s#READ#<Error Text=\"told to stop\" Condition=\"\$([System.IO.File]::ReadAllText('HERE/level.txt').Trim()) == 5\" />#; s#HERE#\$(MSBuildProjectDirectory)/..#g; s#STRICT#<TreatWarningsAsErrors>true</TreatWarningsAsErrors>#" <<'LIST'
wildcard~<ItemGroup><Compile Include="HERE/shared/**/*.cs" /></ItemGroup>~src/shared/New.cs~broken
flag~<PropertyGroup Condition="Exists('HERE/shared/strict.flag')">STRICT</PropertyGroup>~src/shared/strict.flag~
import~<Import Project="HERE/shared/local.props" Condition="Exists('HERE/shared/local.props')" />~src/shared/local.props~<Project><PropertyGroup>STRICT</PropertyGroup></Project>
imports~<Import Project="HERE/shared/*.props" />~src/shared/b.props~<Project><PropertyGroup>STRICT</PropertyGroup></Project>
step~<Target Name="Look" BeforeTargets="CoreCompile">READ</Target>~src/level.txt~5
two~<Target Name="Look" BeforeTargets="GenerateSingleFileBundle;CoreCompile">READ</Target>~src/level.txt~5
wanted~<PropertyGroup><CoreCompileDependsOn>Look;$(CoreCompileDependsOn)</CoreCompileDependsOn></PropertyGroup><Target Name="Look">READ</Target>~src/level.txt~5
LIST
  )
}

# What a review of the first version planted: each was called clean there, and a fresh build or a full look says no.
old_rule_set() {
  # shellcheck disable=SC2016 # MSBuild reads the variable
  settings '<CodeAnalysisRuleSet>$(MSBuildThisFileDirectory)my.ruleset</CodeAnalysisRuleSet>' && warned
  rules() { echo "<RuleSet Name=\"r\" ToolsVersion=\"15.0\"><Rules AnalyzerId=\"c\" RuleNamespace=\"c\"><Rule Id=\"CS1030\" Action=\"$1\" /></Rules></RuleSet>" >my.ruleset; }
  rules Warning
  green
  rules Error && old my.ruleset
  want 3 CS1030 .
}

new_response_file() {
  # shellcheck disable=SC2016 # MSBuild reads the variable
  settings '<CompilerResponseFile>$(MSBuildThisFileDirectory)extra.rsp</CompilerResponseFile>' && warned
  echo '-nowarn:9999' >extra.rsp
  green
  echo '-warnaserror+' >extra.rsp
  want 3 CS1030 .
}

old_key_file() {
  bytes "$key" >key.snk
  # shellcheck disable=SC2016 # MSBuild reads the variable
  settings '<SignAssembly>true</SignAssembly><PublicSign>true</PublicSign><AssemblyOriginatorKeyFile>$(MSBuildThisFileDirectory)key.snk</AssemblyOriginatorKeyFile>'
  green
  echo broken >key.snk && old key.snk
  want 3 CS7027 .
}

old_alias() {
  project src/App/App.csproj '<OutputType>Exe</OutputType>' '<ProjectReference Include="../Lib/Lib.csproj" Aliases="global" />'
  green
  project src/App/App.csproj '<OutputType>Exe</OutputType>' '<ProjectReference Include="../Lib/Lib.csproj" Aliases="other" />' && old src/App/App.csproj
  want 3 'error CS' .
}

old_file_from_a_late_step() {
  mkdir gen && printf 'namespace Lib;\n\ninternal static class Made\n{\n    public static int A() => 1;\n}\n' >gen/x.cs && old gen/x.cs && lib 'Made.A()'
  # shellcheck disable=SC2016 # MSBuild reads the variables
  echo '<Project><Target Name="Own" BeforeTargets="CoreCompile" Condition="'"'"'$(MSBuildProjectName)'"'"' == '"'"'Lib'"'"'"><ItemGroup><Compile Include="$(MSBuildThisFileDirectory)gen/*.cs" /></ItemGroup></Target></Project>' >Directory.Build.targets
  green
  echo broken >>gen/x.cs && old gen/x.cs
  want 3 'build failed' .
}

# A setting that is no file and that no list here knows.
old_setting() {
  settings '<FileAlignment>512</FileAlignment>'
  green
  settings '<FileAlignment>3</FileAlignment>' && old Directory.Build.props
  want 3 CS2024 .
}

# A compiler that goes on running knows a library by its path and date.
library_with_the_same_date() {
  local version
  mkdir dep
  for version in One Two; do
    project dep/Dep.csproj '<Deterministic>true</Deterministic>' && printf 'namespace Dep;\n\npublic static class D\n{\n    public static int %s() => 1;\n}\n' $version >dep/D.cs
    dotnet build dep -c Release -o "$work/${FUNCNAME[0]}.$version" -v quiet && old "$work/${FUNCNAME[0]}.$version/Dep.dll"
  done
  rm -r dep && cp -p "$work/${FUNCNAME[0]}.One/Dep.dll" Dep.dll
  project src/Lib/Lib.csproj '' '<Reference Include="Dep" HintPath="../../Dep.dll" />' && lib 'Dep.D.One()'
  green
  cp -p "$work/${FUNCNAME[0]}.Two/Dep.dll" Dep.dll
  echo '// edit' >>src/Lib/Calc.cs
  want 3 'build failed' .
}

one_folder_for_both() {
  settings '<IntermediateOutputPath>obj/one/</IntermediateOutputPath>'
  printf '#if !DEBUG\nnamespace Lib;\n\npublic static class OnlyRelease;\n#endif\n' >src/Lib/R.cs
  want 1 "'OnlyRelease' is never used" .
  want 1 "'OnlyRelease' is never used" .
}

one_folder_for_two_frameworks() {
  project src/Lib/Lib.csproj '<TargetFramework></TargetFramework><TargetFrameworks>'"$net;$net"'-windows</TargetFrameworks><EnableWindowsTargeting>true</EnableWindowsTargeting><DisableTransitiveFrameworkReferenceDownloads>true</DisableTransitiveFrameworkReferenceDownloads><AppendTargetFrameworkToOutputPath>false</AppendTargetFrameworkToOutputPath><AppendTargetFrameworkToIntermediateOutputPath>false</AppendTargetFrameworkToIntermediateOutputPath>'
  printf '#if WINDOWS\nnamespace Lib;\n\npublic static class OnlyThere;\n#endif\n' >src/Lib/R.cs
  want 2 'more than one way into the same folder' .
}

folder_with_fsharp() {
  mkdir src/F && project src/F/F.fsproj '' '<Compile Include="F.fs" />' && printf 'module F\n\nlet two () = 2\n' >src/F/F.fs
  solution all src/App/App.csproj src/Lib/Lib.csproj src/F/F.fsproj
  want 2 'F.fsproj' .
  want 2 'F.fsproj' "all.$sln"
}

test_project_in_capitals() {
  mkdir src/Tests && project src/Tests/Tests.csproj '<IsTestProject>True</IsTestProject><OutputType>Exe</OutputType>' '<ProjectReference Include="../Lib/Lib.csproj" />'
  solution all src/App/App.csproj src/Lib/Lib.csproj src/Tests/Tests.csproj
  dead src/Lib/OnlyTests.cs Lib OnlyTests && echo 'Console.WriteLine(new Lib.OnlyTests());' >src/Tests/P.cs
  want 1 "\[dead-code/production\] UnusedType.Global: Type 'OnlyTests'" .
}

# Its own build is green, so nobody may be told that it failed.
analyzers_off_and_rules_as_errors() {
  settings '<RunAnalyzers>false</RunAnalyzers><AnalysisLevel>latest-all</AnalysisLevel><CodeAnalysisTreatWarningsAsErrors>true</CodeAnalysisTreatWarningsAsErrors>'
  want 2 'switches analyzers off' .
}

# A step of the project builds something else by itself. That build is not ours.
step_that_builds() {
  mkdir tool && project tool/Tool.csproj '' && dead tool/T.cs Tool T
  project src/Lib/Lib.csproj '' '</ItemGroup><Target Name="Own" BeforeTargets="CoreCompile"><Exec Command="dotnet build &quot;'"$(native "$PWD/tool/Tool.csproj")"'&quot; -c Release -v quiet" /></Target><ItemGroup>'
  green
  green
  [ ! -e tool/obj/Release/"$net"/Tool.dncheck ] || fail 'the other build wrote facts'
}

# In a response file, a library can be named without its folder.
library_in_a_response_file() {
  local version
  mkdir dep libs
  for version in One Two; do
    project dep/Dep.csproj '' && printf 'namespace Dep;\n\npublic static class D\n{\n    public static int %s() => 1;\n}\n' $version >dep/D.cs
    dotnet build dep -c Release -o "$work/${FUNCNAME[0]}.$version" -v quiet && old "$work/${FUNCNAME[0]}.$version/Dep.dll"
  done
  rm -r dep && cp -p "$work/${FUNCNAME[0]}.One/Dep.dll" libs/ && lib 'Dep.D.One()'
  # shellcheck disable=SC2016 # MSBuild reads the variable
  printf '%s\n' '-r:Dep.dll' "-lib:$(native "$PWD/libs")" >extra.rsp && project src/Lib/Lib.csproj '<CompilerResponseFile>$(MSBuildProjectDirectory)/../../extra.rsp</CompilerResponseFile>'
  green
  cp -p "$work/${FUNCNAME[0]}.Two/Dep.dll" libs/
  want 3 'build failed' .
}

# The compile passes, and only then MSBuild makes an error of its warning. Nothing is compiled when one asks again, so nothing warns again.
warning_that_msbuild_makes_an_error() {
  local each
  warned
  for each in '<MSBuildTreatWarningsAsErrors>true</MSBuildTreatWarningsAsErrors>' '<MSBuildWarningsAsErrors>CS1030</MSBuildWarningsAsErrors>'; do
    settings "$each"
    want 3 'build failed' . -c Debug
    want 3 'build failed' . -c Debug
    want 3 'build failed' .
  done
  settings
  green
}

# The same from settings that are no reason for MSBuild to compile again.
old_setting_that_makes_an_error() {
  warned
  green . -c Debug
  settings '<MSBuildTreatWarningsAsErrors>true</MSBuildTreatWarningsAsErrors>'
  old Directory.Build.props
  want 3 'build failed' . -c Debug
  settings
  green . -c Debug
  echo '-warnaserror' >Directory.Build.rsp
  want 3 'build failed' . -c Debug
  want 3 'build failed' . -c Debug
  rm Directory.Build.rsp
  green . -c Debug
  echo "@$(native "$PWD/more.rsp")" >Directory.Build.rsp && echo '-nologo' >more.rsp
  green . -c Debug
  echo '-warnaserror:CS1030' >more.rsp
  old more.rsp
  want 3 'build failed' . -c Debug
}

# dncheck is killed when the facts are there, and the build has not failed yet.
killed_before_the_build_failed() {
  # shellcheck disable=SC2016 # MSBuild reads the variable
  project src/Lib/Lib.csproj '' '</ItemGroup><Target Name="Slow" AfterTargets="CoreCompile"><Exec Command="sleep 5" /></Target><ItemGroup>'
  warned
  green . -c Debug
  settings '<MSBuildTreatWarningsAsErrors>true</MSBuildTreatWarningsAsErrors>'
  since
  "${dncheck[@]}" . -c Debug >"$out.killed" 2>&1 &
  local left=600
  until [ -n "$(find src/Lib/obj -name Lib.dncheck -newer "$out.since")" ] || [ "$((left -= 1))" -eq 0 ]; do sleep 0.1; done
  kill -9 $! && ! wait $!
  sleep 8
  want 3 'build failed' . -c Debug
}

# Nobody can tell whose code is in that file, so what it uses would be called unused.
library_of_another_project() {
  dotnet build src/Lib -c Release -v quiet && dotnet build src/Lib -c Debug -v quiet
  # shellcheck disable=SC2016 # MSBuild reads the variable
  project src/App/App.csproj '<OutputType>Exe</OutputType>' '<Reference Include="Lib"><HintPath>../Lib/bin/$(Configuration)/'"$net"'/Lib.dll</HintPath></Reference><ProjectReference Include="../Lib/Lib.csproj" ReferenceOutputAssembly="false" />'
  want 2 'src/App/App.csproj .*Lib.dll' .
  green . --lint
}

# A solution file is XML, or it is not.
name_with_an_ampersand() {
  mv src/Lib 'src/Li&b' && project src/App/App.csproj '<OutputType>Exe</OutputType>' '<ProjectReference Include="../Li&amp;b/Lib.csproj" />'
  if [ "$sln" = slnx ]; then solution all src/App/App.csproj 'src/Li&amp;b/Lib.csproj'; else solution all src/App/App.csproj 'src/Li&b/Lib.csproj'; fi
  green
  dead 'src/Li&b/Dead.cs' Lib Dead
  want 1 "'Dead' is never used" .
}

# A step of the SDK warns when it runs, and it runs only when its file is new. MSBuild can make an error of that, from the start or from now on.
sdk_step_that_warns_once() {
  resx A >src/Lib/R.resx
  green . -c Debug
  echo '-warnaserror' >Directory.Build.rsp
  want 3 MSB3568 . -c Debug
  want 3 MSB3568 . -c Debug
  rm Directory.Build.rsp && settings '<MSBuildTreatWarningsAsErrors>true</MSBuildTreatWarningsAsErrors>'
  want 3 MSB3568 . -c Debug
  ! dotnet build "all.$sln" -c Debug -t:Rebuild -v quiet || fail 'a build must be red too'
  want 3 MSB3568 . -c Debug
  resx B >src/Lib/R.resx
  green . -c Debug
  green . -c Debug
  resx A >src/Lib/R.resx
  want 3 MSB3568 . -c Debug
  want 3 MSB3568 . -c Debug
  # The usual setting. The SDK hands it on to MSBuild.
  settings
  green . -c Debug
  # shellcheck disable=SC2016 # MSBuild reads the variable
  settings '<WarningsAsErrors>$(WarningsAsErrors);MSB3568</WarningsAsErrors>'
  want 3 MSB3568 . -c Debug
  want 3 MSB3568 . -c Debug
  # A project that the solution does not name, and the settings beside the solution.
  settings
  mkdir part && solution part/one ../src/App/App.csproj && green "part/one.$sln" -c Debug
  echo '-warnaserror' >part/Directory.Build.rsp
  want 3 MSB3568 "part/one.$sln" -c Debug
  want 3 MSB3568 "part/one.$sln" -c Debug
}

# These say it for the compiler and for NuGet, and both of them are asked again anyway. So nothing is built twice.
usual_strict_settings_cost_nothing() {
  # shellcheck disable=SC2016 # MSBuild reads the variable
  settings '<TreatWarningsAsErrors>true</TreatWarningsAsErrors><WarningsAsErrors>$(WarningsAsErrors);nullable;CS0168;CA1822</WarningsAsErrors>'
  green
  since
  green
  compiled
}

project_commented_out() {
  [ "$sln" = slnx ] || return 0
  sed -i.bak 's|</Solution>|<!-- <Project Path="src/Old/Old.csproj" /> --></Solution>|' all.slnx && rm all.slnx.bak
  green
}

# MSBuild only warns about it, and there is no code that could be missed.
reference_to_nothing() {
  project src/App/App.csproj '<OutputType>Exe</OutputType>' '<ProjectReference Include="../Lib/Lib.csproj" /><ProjectReference Include="../Gone/Gone.csproj" />'
  green
  dead src/Lib/Dead.cs Lib Dead
  want 1 "'Dead' is never used" .
}

# The compiler reads only the code that Razor makes of a page. Who uses the page's project counts for the page as well.
filter_and_pages() {
  mkdir -p src/Pages src/Far
  printf '<Project Sdk="Microsoft.NET.Sdk.Razor"><ItemGroup><FrameworkReference Include="Microsoft.AspNetCore.App" /></ItemGroup></Project>\n' >src/Pages/Pages.csproj
  printf '<b>@this.shown</b>\n@code {\n    private int shown = 1;\n\n    private int hidden;\n\n    public int Open() => 1;\n}\n' >src/Pages/Box.razor
  project src/Far/Far.csproj '' '<ProjectReference Include="../Pages/Pages.csproj" /><FrameworkReference Include="Microsoft.AspNetCore.App" />'
  printf 'namespace Far;\n\npublic class Child : Pages.Box\n{\n    public int Use() => this.Open();\n}\n' >src/Far/Child.cs
  solution all src/App/App.csproj src/Lib/Lib.csproj src/Pages/Pages.csproj src/Far/Far.csproj
  printf '{ "solution": { "path": "all.%s", "projects": [ "src/App/App.csproj", "src/Lib/Lib.csproj", "src/Pages/Pages.csproj" ] } }\n' "$sln" >some.slnf
  want 1 "Box.razor:5: .*'hidden' is never used" some.slnf --dead-code
  ! grep "'Open'" "$out" || fail 'somebody outside uses it'
  printf '{ "solution": { "path": "all.%s", "projects": [ "src/Far/Far.csproj", "src/Lib/Lib.csproj" ] } }\n' "$sln" >other.slnf
  want 1 "'Child' is never used" other.slnf --dead-code
  ! grep 'Box.razor' "$out" || fail 'the filter does not name its project'
}

# Every page gets what an import file injects. One that uses it is enough.
injected_by_an_import_file() {
  mkdir -p src/Pages/Views
  printf '<Project Sdk="Microsoft.NET.Sdk.Razor"><PropertyGroup><AddRazorSupportForMvc>true</AddRazorSupportForMvc></PropertyGroup><ItemGroup><FrameworkReference Include="Microsoft.AspNetCore.App" /></ItemGroup></Project>\n' >src/Pages/Pages.csproj
  printf '@inject TimeProvider Clock\n@inject IServiceProvider DeadInImports\n' >src/Pages/_Imports.razor
  printf '<b>@this.Clock.GetUtcNow()</b>\n' >src/Pages/One.razor && printf '<b>two</b>\n' >src/Pages/Two.razor
  printf '@inject TimeProvider Watch\n@inject IServiceProvider DeadInViews\n' >src/Pages/Views/_ViewImports.cshtml
  printf '<b>@this.Watch.GetUtcNow()</b>\n' >src/Pages/Views/Three.cshtml && printf '<b>four</b>\n' >src/Pages/Views/Four.cshtml
  solution all src/App/App.csproj src/Lib/Lib.csproj src/Pages/Pages.csproj
  want 1 "_Imports.razor:2: .*'DeadInImports'" . --dead-code
  grep -q "_ViewImports.cshtml:2: .*'DeadInViews'" "$out" || fail 'nobody uses these'
  ! grep "'Clock'\|'Watch'" "$out" || fail 'one page uses it'
  [ "$(grep -c 'dead-code/all' "$out")" -eq 2 ] || fail 'each of them once'
}

filter_in_another_folder() {
  mkdir filters && printf '{ "solution": { "path": "..\\\\all.%s", "projects": [ "src\\\\App\\\\App.csproj", "src\\\\Lib\\\\Lib.csproj" ] } }\n' "$sln" >filters/some.slnf
  green filters/some.slnf
  dead src/Lib/Dead.cs Lib Dead
  want 1 "'Dead' is never used" filters/some.slnf
}

# What a filter leaves out may use what nobody inside uses. Each way to use a project has its turn here.
# shellcheck disable=SC2016 # MSBuild reads the variables
users_outside_a_filter() {
  mkdir -p src/Far src/Mid build && filter() { printf '{ "solution": { "path": "all.%s", "projects": [ %s ] } }\n' "$sln" "$1" >some.slnf; }
  printf 'namespace Lib;\n\npublic static class Shared\n{\n    public static int Two() => 2;\n}\n' >src/Lib/Shared.cs
  project src/Far/Far.csproj '' '<ProjectReference Include="../Lib/Lib.csproj" />'
  printf 'namespace Far;\n\npublic static class Away\n{\n    public static int Three() => Lib.Shared.Two();\n}\n' >src/Far/Away.cs
  solution all src/App/App.csproj src/Lib/Lib.csproj src/Far/Far.csproj
  filter '"src/App/App.csproj", "src/Lib/Lib.csproj"'
  silent() { green some.slnf --dead-code && { grep -q 'outside the filter use.*src/Lib/Lib.csproj' "$out" || fail "did not say who is used outside"; }; }
  unclear() { want 2 "cannot tell. .*$1" some.slnf && want 0 'no issues' some.slnf --lint; }
  silent
  filter '"src/App/App.csproj"' && green some.slnf && grep -q 'does not name.*src/Lib/Lib.csproj' "$out"
  # Of a project without a name here maybe not all is built.
  project src/Far/Far.csproj '' && printf 'namespace Far;\n\npublic static class Away;\n' >src/Far/Away.cs
  project src/Lib/Lib.csproj "<TargetFramework></TargetFramework><TargetFrameworks>$net;$net-windows</TargetFrameworks><EnableWindowsTargeting>true</EnableWindowsTargeting><DisableTransitiveFrameworkReferenceDownloads>true</DisableTransitiveFrameworkReferenceDownloads>"
  printf 'namespace Lib;\n\npublic static class Calc\n{\n    public static int One() => 1;\n#if WINDOWS\n    public static int Two() => Shared.Two() + Hidden();\n#endif\n\n    private static int Hidden() => 1;\n}\n' >src/Lib/Calc.cs
  green some.slnf --dead-code && lib 1 && project src/Lib/Lib.csproj ''
  printf 'namespace Far;\n\npublic static class Away\n{\n    public static int Three() => Lib.Shared.Two();\n}\n' >src/Far/Away.cs
  project src/Far/Far.csproj '' '<ProjectReference Include="../Lib/Lib.csproj" />'
  filter '"src/App/App.csproj", "src/Lib/Lib.csproj"'
  want 1 "'Away' is never used" .
  ! grep -q "'Shared'" "$out" || fail 'the whole solution sees the use'
  # What nobody outside uses is judged as ever, and lint asks nobody.
  dead src/App/Dead.cs App Dead && want 1 "App/Dead.cs:3.*'Dead' is never used" some.slnf && rm src/App/Dead.cs
  style && want 1 'Calc.cs:5: \[lint\] IDE0044' some.slnf && lib 1
  # Nobody outside sees what is private, except a library that takes a constructor.
  printf 'namespace Lib;\n\npublic class Row\n{\n    private Row() { }\n\n    public Row(int one) => this.One = one;\n\n    public int One { get; }\n\n    private static int Hidden() => 1;\n\n    private class Inner;\n}\n' >src/Lib/Row.cs
  want 1 "'Hidden' is never used" some.slnf && grep -q "'Inner'" "$out"
  ! grep "'Row'\|'One'" "$out" || fail 'a library outside can use these'
  rm src/Lib/Row.cs
  # Through one that is inside.
  project src/Mid/Mid.csproj '' '<ProjectReference Include="../Lib/Lib.csproj" />' && project src/Far/Far.csproj '' '<ProjectReference Include="../Mid/Mid.csproj" />'
  project src/App/App.csproj '<OutputType>Exe</OutputType>' '<ProjectReference Include="../Mid/Mid.csproj" />'
  solution all src/App/App.csproj src/Lib/Lib.csproj src/Mid/Mid.csproj src/Far/Far.csproj && silent
  filter '"src/App/App.csproj", "src/Lib/Lib.csproj", "src/Mid/Mid.csproj"' && silent && filter '"src/App/App.csproj", "src/Lib/Lib.csproj"'
  project src/App/App.csproj '<OutputType>Exe</OutputType>' '<ProjectReference Include="../Lib/Lib.csproj" />'
  solution all src/App/App.csproj src/Lib/Lib.csproj src/Far/Far.csproj
  # By a file that it imports, by one above it, by a name in a property, by its assembly.
  echo '<Project><ItemGroup><ProjectReference Include="$(MSBuildThisFileDirectory)../src/Lib/Lib.csproj" /></ItemGroup></Project>' >build/lib.props
  echo '<Project Sdk="Microsoft.NET.Sdk"><Import Project="../../build/lib.props" /></Project>' >src/Far/Far.csproj && silent
  echo '<Project Sdk="Microsoft.NET.Sdk"><Import Project="$(Somewhere)/lib.props" /></Project>' >src/Far/Far.csproj && unclear Somewhere
  echo '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><ProjectReference Include="$(Needed)" /></ItemGroup></Project>' >src/Far/Far.csproj && unclear Needed
  project src/Far/Far.csproj '' '<ProjectReference Condition="false" Include="..\LIB\$(Nothing)lib.CSPROJ" />' && unclear Nothing
  project src/Far/Far.csproj '' '<ProjectReference Condition="false" Include="$(Root)\LIB\lib.CSPROJ" />' && silent
  project src/Far/Far.csproj '' '<Reference Include="Lib, Version=1.0.0.0" />' && silent
  echo '<Project><ItemGroup><ProjectReference Include="../Lib/Lib.csproj" /></ItemGroup></Project>' >src/Far/Directory.Build.targets && project src/Far/Far.csproj '' && silent && rm src/Far/Directory.Build.targets
  project src/Far/Far.csproj '' '<Reference Include="Lib"><HintPath>..\Lib\bin\Release\Lib.dll</HintPath></Reference>' && silent
  # A name with a space, a condition with a `>`, and files above that are asked for in ways that are not followed.
  mkdir "src/My Lib" && project "src/My Lib/My Lib.csproj" '' && printf 'namespace My;\n\npublic class Spaced;\n' >"src/My Lib/Spaced.cs"
  solution all src/App/App.csproj src/Lib/Lib.csproj "src/My Lib/My Lib.csproj" src/Far/Far.csproj
  filter '"src/App/App.csproj", "src/My Lib/My Lib.csproj"'
  project src/Far/Far.csproj '' '<ProjectReference Include="../My Lib/My Lib.csproj" /><ProjectReference Include="../Lib/Lib.csproj" />' && green some.slnf --dead-code && grep -q 'outside the filter use.*src/My Lib' "$out"
  filter '"src/App/App.csproj", "src/Lib/Lib.csproj"' && solution all src/App/App.csproj src/Lib/Lib.csproj src/Far/Far.csproj
  echo '<Project Sdk="Microsoft.NET.Sdk"><Import Condition="'"'"'$(V)'"'"' > '"'"'14'"'"'" Project="../../build/lib.props" /></Project>' >src/Far/Far.csproj && silent
  echo '<Project Sdk="Microsoft.NET.Sdk"><Import Condition="&quot;$(V)&quot; != &quot;&quot;" Project="../../build/lib.props" /></Project>' >src/Far/Far.csproj && silent
  echo '<Project Sdk="Microsoft.NET.Sdk"><Import Project="$([MSBuild]::GetDirectoryNameOfFileAbove($(MSBuildThisFileDirectory), '"'"'some.slnf'"'"'))/build/lib.props" /></Project>' >src/Far/Far.csproj && unclear GetDirectoryNameOfFileAbove
  echo '<Project Sdk="Microsoft.NET.Sdk"><Import Project="$([MSBuild]::GetPathOfFileAbove($(Wanted)))" /></Project>' >src/Far/Far.csproj && unclear Wanted
  cp build/lib.props src/lib.props && sed -i.bak 's|../src/Lib|Lib|' src/lib.props && rm src/lib.props.bak
  echo '<Project Sdk="Microsoft.NET.Sdk"><Import Project="$([MSBuild]::GetPathOfFileAbove('"'"'lib.props'"'"', '"'"'$(MSBuildThisFileDirectory)../'"'"'))" /></Project>' >src/Far/Far.csproj && silent
  # Only the project outside hands the type to a library, and that one reads what is private.
  printf 'namespace Lib;\n\npublic class Kept\n{\n    [System.Text.Json.Serialization.JsonInclude]\n    private int Secret { get; set; } = 1;\n}\n' >src/Lib/Kept.cs
  printf 'namespace Far;\n\npublic static class Away\n{\n    public static string Three() => $"{System.Text.Json.JsonSerializer.Deserialize<Lib.Kept>("{}")}{Lib.Shared.Two()}";\n}\n' >src/Far/Away.cs
  project src/Far/Far.csproj '' '<ProjectReference Include="../Lib/Lib.csproj" />' && silent
  want 1 "'Away' is never used" .
  ! grep "'Secret'" "$out" || fail 'the whole solution sees that'
  rm src/Lib/Kept.cs
  # Nobody outside uses it any more. A comment is no use.
  project src/Far/Far.csproj '' '<!-- <ProjectReference Include="../Lib/Lib.csproj" /> -->' && want 1 "'Shared' is never used" some.slnf
  ! grep -q 'outside the filter' "$out" || fail 'nobody outside uses anything'
  # In another language.
  mkdir src/Fs && echo '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><ProjectReference Include="../Lib/Lib.csproj" /></ItemGroup></Project>' >src/Fs/Fs.fsproj
  solution all src/App/App.csproj src/Lib/Lib.csproj src/Far/Far.csproj src/Fs/Fs.fsproj && silent
  solution all src/App/App.csproj src/Lib/Lib.csproj src/Far/Far.csproj
  # A file of both.
  for shared in '../Lib/Shared.cs' '../Lib/**/*.cs' '$(Root)/Lib/Shared.cs'; do
    project src/Far/Far.csproj '' "<Compile Include=\"$shared\" />" && green some.slnf
  done
  dead src/Lib/Other.cs Lib Other && project src/Far/Far.csproj '' '<Compile Include="../Lib/Shared.cs" />' && want 1 "'Other' is never used" some.slnf
}

all="skipped_folder file_outside_root settings_outside_root solution_elsewhere project_left_out project_not_in_solution
no_reference_assembly generator_edit generator_gives_nothing sees_a_moved_file sees_a_deleted_file
sees_an_import two_questions failed_compile_keeps_no_log failed_build_keeps_no_log own_error_log analyzers_off links
link_cycle under_a_folder_named_obj resharper_restore resharper_stacked unused_operators abstract_again parameters_of_a_contract extension_block glob_without_match environment same_size_same_time
space_in_path docs_and_plain_build two_frameworks pack_on_build leaves_no_trace own_build_is_untouched using_order generated_code debug_only_code debug_only_in_a_project_file debug_asked_for_by_another_name debug_only_member fsharp_project old_json_is_removed the_cause_and_not_what_follows
environment_in_a_response_file after_a_delete killed_with_a_build_running no_build_to_wait_for edited_while_it_waits output_of_another_state warnings_as_errors other_rules_that_stop_a_build file_asked_for_by_an_item warnings_as_errors_in_own_obj same_project_name missing_sdk other_sdk bad_doc_comment
style_rule_as_error source_swapped_for_the_build new_file_for_an_outside_pattern new_file_that_a_condition_asks_for
pattern_that_cannot_be_followed file_added_beside_other_patterns file_added_while_running never_still large_file slow_rules second_main partial_type_per_framework
cast_after_a_check all_style_rules_off style_error_in_an_edit libraries scan_with_a_filter web_handler web_conventions compiler_files compiler_files_too rule_sets copied_files empty_files text_of_any_ending own_step_reads_a_file setting_from_a_file folder_that_a_condition_asks_for
file_that_a_comment_includes only_debug_lacks_a_file says_that_it_failed keys_of_a_dictionary used_only_by_a_test one_edit_compiles_one_project internals edited_while_running two_at_once edit_while_it_builds away_for_a_moment used_code record_of_another_project record_as_text_for_anything handed_on seen_as_something_else compared_records tuple_parts facts_of_another_dncheck inside_own_code made_through_own_code found_by_reflection found_by_a_search filter_and_pages injected_by_an_import_file
switch_of_sdk folder_under_two_names edited_beside_a_new_file warnings_are_shown warnings_that_a_package_takes_back api_controller controller_by_name made_from_settings traversal nothing_to_compile own_compile_step own_step_with_a_new_file own_step_below_obj own_step_outside_bin own_step_under_another_name own_step_beside_an_empty_one own_step_for_one_solution own_step_by_other_means com_interfaces container_scan invoke_of_somebody_else plain_words default_rules
linked_settings linked_code link_to_nothing package_files new_packages steps_by_other_names folders_for_a_step gone_while_it_builds sources_of_the_user response_file_in_another environment_names_another_file unreadable_files damaged_facts killed_with_another_configuration killed_and_again host_is_signed outside_project_file
old_rule_set new_response_file old_key_file old_alias old_file_from_a_late_step old_setting library_with_the_same_date one_folder_for_both one_folder_for_two_frameworks folder_with_fsharp test_project_in_capitals analyzers_off_and_rules_as_errors step_that_builds library_in_a_response_file
warning_that_msbuild_makes_an_error old_setting_that_makes_an_error killed_before_the_build_failed library_of_another_project name_with_an_ampersand
rules_of_jetbrains sdk_step_that_warns_once usual_strict_settings_cost_nothing project_commented_out reference_to_nothing filter_in_another_folder users_outside_a_filter"
failed=0 names=""
batch=()
finish() {
  local name
  for name in ${batch[@]+"${batch[@]}"}; do
    if [ "$(cat "$work/$name.code")" -eq 0 ]; then
      echo "✅ $name"
    else
      failed=$((failed + 1)) names="$names $name"
      echo "❌ $name: $(grep '^FAILED' "$work/$name.log" || tail -n 1 "$work/$name.log")"
      [ -n "${QUIET:-}" ] || sed 's/^/     /' "$work/$name.log"
    fi
  done
  batch=()
}
part="${PART:-1/1}" count=0
[[ $part =~ ^([1-9][0-9]*)/([1-9][0-9]*)$ ]] && [ "${part%/*}" -le "${part#*/}" ] || { echo "❌ PART=$part is no part" && exit 1; }
for name in ${ONLY:-$all}; do
  count=$((count + 1))
  [ $(((count - 1) % ${part#*/} + 1)) -eq "${part%/*}" ] || continue
  (
    # On its own line, not in a condition, so that a failing step ends the case.
    set +e
    (
      set -e
      run "$name"
    ) >"$work/$name.log" 2>&1
    echo $? >"$work/$name.code"
  ) &
  batch+=("$name")
  [ "${#batch[@]}" -lt "${JOBS:-4}" ] || { wait && finish; }
done
wait
finish
# Once more at the end: Nix shows only the last 25 lines of a build.
[ "$failed" -eq 0 ] || {
  for name in $names; do echo "--- $name" && tail -n 12 "$work/$name.log" | cut -c1-300; done
  echo "❌ dncheck: $failed case(s) failed:$names" && exit 1
}
echo "✅ dncheck: every case passed${PART:+, part $PART}"
