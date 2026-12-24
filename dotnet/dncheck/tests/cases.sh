#!/usr/bin/env bash
# cases.sh <command that starts dncheck>: ways an old answer could be repeated, a problem lost, or used code reported.
# Each case is a function on its own two-project solution: App calls Lib. ONLY='name name' runs some of them.
# shellcheck disable=SC2154 # setup.sh sets sdk, net and sln
set -euo pipefail
work="$(cd "$(mktemp -d)" && pwd -P)"
export XDG_CACHE_HOME="$work/cache" MSBUILDDISABLENODEREUSE=1
# The default starts from nothing and has a case of its own. All others are about the memory.
dncheck=("$@" --memory)
plain=("$@")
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
# Green, and without the seconds that MSBuild takes.
no_msbuild() { want 0 '!msbuild:' "$@" --timing; }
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
  want 2 'S.cs changed' ws --no-build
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
  want 2 'Alone.csproj is in the solution' .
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

generator_gives_nothing() {
  generator Two 'AppDomain.CurrentDomain.FriendlyName != "dncheck"' && lib 'Made.Two()'
  want 2 "definition for 'Two'\|name 'Made'" . --dead-code
}

no_build_sees_a_moved_file() {
  dead dead.txt Lib Dead && old dead.txt
  green
  mv dead.txt src/Lib/Dead.cs
  want 2 'Dead.cs changed' . --no-build
  want 1 "'Dead' is never used" .
}

no_build_sees_a_deleted_file() {
  green . --lint
  mv src/Lib/Calc.cs calc.txt
  want 2 'Calc.cs changed' . --lint --no-build
  want 3 'build failed' . --lint
}

no_build_sees_an_import() {
  settings '' '<Import Project="common.xml" />'
  echo '<Project />' >common.xml
  green
  green . --no-build
  echo '<Project><PropertyGroup><LangVersion>nonsense</LangVersion></PropertyGroup></Project>' >common.xml
  old common.xml
  want 2 'common.xml changed' . --no-build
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
  want 1 IDE0044 . --lint
  echo '-p:RunAnalyzers=false' >Directory.Build.rsp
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
  green
  [ -z "$(find . -name bin -o -name obj)" ] || fail 'the tree has build output'
}

# What the user's own build does, before and after dncheck, down to the files it writes.
own_build_is_untouched() {
  # shellcheck disable=SC2016 # MSBuild reads the variable
  settings '<ErrorLog>$(MSBuildProjectDirectory)/mine.sarif</ErrorLog>'
  green . --lint
  [ ! -e src/Lib/mine.sarif ] || fail "dncheck wrote the project's own log"
  dotnet build -c Release -v quiet
  [ -e src/Lib/mine.sarif ] || fail 'the build after dncheck wrote no log'
  touch "$work/then" && sleep 1
  echo '// edit' >>src/Lib/Calc.cs
  green
  [ -z "$(find src -newer "$work/then" -path '*/bin/*' -o -newer "$work/then" -path '*/obj/*')" ] || fail 'dncheck touched bin or obj'
}

warnings_as_errors() {
  settings "<TreatWarningsAsErrors>true</TreatWarningsAsErrors><EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>${1:-}"
  style
  printf '[*.cs]\ndotnet_diagnostic.IDE0044.severity = warning\n' >.editorconfig
  want 1 IDE0044 . --lint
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
  want 0 '!cannot tell' .
  no_msbuild .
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
  for condition in '$(ConfigurationName.StartsWith(`Deb`))' '$(OutputPath.Contains(`debug`))' '$(OutputPath.Contains(debug))' '!$(OutputPath.EndsWith(&quot;release/&quot;))'; do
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
  want 2 'F.fsproj is not C#' .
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

no_build_after_a_delete() {
  dead src/Lib/Dead.cs Lib Dead
  want 1 "'Dead' is never used" .
  rm src/Lib/Dead.cs
  want 0 '!changed while' .
  green . --no-build
}

# Only dncheck dies; the build it started goes on.
killed_with_a_build_running() {
  project src/Lib/Lib.csproj '' '</ItemGroup><Target Name="Slow" BeforeTargets="CoreCompile"><Exec Command="sleep 4" /></Target><ItemGroup>'
  "${dncheck[@]}" . >"$out.killed" 2>&1 &
  sleep 3 && kill -9 $! && ! wait $!
  dead src/Lib/Dead.cs Lib Dead
  want 1 "'Dead' is never used" .
}

# Another commit's output, newer than the template it should be made from.
output_of_another_state() {
  # shellcheck disable=SC2016 # MSBuild reads the variable
  project src/Lib/Lib.csproj '' '</ItemGroup><Target Name="Make" BeforeTargets="CoreCompile" Inputs="made.txt" Outputs="$(IntermediateOutputPath)Made.cs"><Copy SourceFiles="made.txt" DestinationFiles="$(IntermediateOutputPath)Made.cs" /></Target><Target Name="Add" BeforeTargets="CoreCompile"><ItemGroup><Compile Include="$(IntermediateOutputPath)Made.cs" /></ItemGroup></Target><ItemGroup>'
  lib 'Made.A()'
  printf 'namespace Lib;\n\npublic static class Made\n{\n    public static int A() => 1;\n}\n' >src/Lib/made.txt
  old src/Lib/made.txt
  dotnet build -c Release -v quiet
  green
  sed 's/A()/B()/' src/Lib/made.txt >"$work/made" && cat "$work/made" >src/Lib/made.txt && old src/Lib/made.txt
  want 3 'build failed' .
  XDG_CACHE_HOME="$work/${FUNCNAME[0]}.cache" want 3 'build failed' .
}

missing_sdk() {
  echo '{ "sdk": { "version": "1.0.0", "rollForward": "disable" } }' >global.json
  want 2 'no SDK that fits' .
  rm global.json
  green
}

other_sdk() {
  # Windows only starts a real program under that name.
  [ -z "$(command -v cygpath)" ] || return 0
  mkdir "$work/fake"
  # shellcheck disable=SC2016 # for the script
  printf '#!/bin/sh\nif [ "$1" = --version ]; then echo "$FAKE"; else exec "%s" "$@"; fi\n' "$(command -v dotnet)" >"$work/fake/dotnet"
  chmod +x "$work/fake/dotnet"
  FAKE=7.0.410 PATH="$work/fake:$PATH" want 2 'needs 8.0.400 or newer' .
  FAKE=99.0.100 PATH="$work/fake:$PATH" want 2 'builds with .NET SDK 99.0.100' .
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

one_edit_needs_no_build() {
  green
  echo "// edit" >>src/Lib/Calc.cs
  no_msbuild .
  no_msbuild . --lint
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

# Tidying up after other solutions must not cost this one its answer.
another_is_writing() {
  local file="$XDG_CACHE_HOME/dncheck/another_is_writing/owner" waited=0
  mkdir -p "$(dirname "$file")" && : >"$file"
  if command -v flock >/dev/null; then
    flock -x "$file" sh -c "echo held >held.txt; sleep 60" &
  elif command -v powershell >/dev/null; then
    powershell -NoProfile -Command "\$f = [IO.File]::Open('$(native "$file")', 'Open', 'ReadWrite', 'None'); 'held' | Out-File held.txt; Start-Sleep 60" &
  else
    return 0
  fi
  while [ ! -e held.txt ] && [ "$waited" -lt 60 ]; do sleep 1 && waited=$((waited + 1)); done
  green
  kill $! 2>/dev/null || true
}

# building <what to do>...: does that when MSBuild has begun, and goes on. The exit code is in $code, the text in $out.
building() {
  local running waited=0
  code=0
  "${dncheck[@]}" . >"$out" 2>&1 &
  running=$!
  until [ -n "$(find "$XDG_CACHE_HOME/dncheck" -name unfinished 2>/dev/null)" ] || [ "$waited" -gt 600 ]; do sleep 0.05 && waited=$((waited + 1)); done
  "$@"
  wait "$running" || code=$?
  sed 's/^/     /' "$out"
}

# bun and pnpm link the files of a package from one folder for the whole machine. A link that comes or goes elsewhere changes no file here.
other_name_comes_and_goes() {
  export XDG_CACHE_HOME="$work/${FUNCNAME[0]}.cache"
  mkdir -p src/App/node_modules/a "$work/other/kept" && echo text | tee src/App/node_modules/a/LICENSE >src/App/node_modules/a/index.json
  echo 'root = true' >src/App/node_modules/a/.editorconfig
  ln src/App/node_modules/a/{LICENSE,index.json,.editorconfig} "$work/other/kept/" 2>/dev/null || return 0
  # shellcheck disable=SC2329 # Called by its name.
  links() {
    for file in LICENSE index.json .editorconfig; do ln "src/App/node_modules/a/$file" "$work/other/$file" && rm "$work/other/$file"; done
  }
  # Links into them, as in .bin.
  no_links "${FUNCNAME[0]}" || { mkdir src/App/node_modules/.bin && ln -s ../a/index.json src/App/node_modules/.bin/a; }
  sleep 1
  building links
  [ "$code" -eq 0 ] || fail "wanted exit 0, got $code"
  ! grep -q 'changed while' "$out" || fail 'a name elsewhere is no change'
  # A file with one name was perhaps another one for a moment, put back with its old date.
  rm -r "$work/other/kept" && touch -r src/App/App.csproj src/App/node_modules/a && sleep 1
  echo '<!-- edited -->' >>src/App/App.csproj
  # shellcheck disable=SC2329 # Called by its name.
  back() { cp -p src/App/node_modules/a/LICENSE "$work/keep" && echo other >src/App/node_modules/a/LICENSE && cat "$work/keep" >src/App/node_modules/a/LICENSE && touch -r "$work/keep" src/App/node_modules/a/LICENSE; }
  building back
  [ "$code" -eq 0 ] || fail "put back: wanted exit 0, got $code"
  grep -q 'LICENSE changed while' "$out" || fail 'a step may have read the other one'
  # An edit is one, with an old date too.
  # shellcheck disable=SC2329 # Called by its name.
  edit() { dead src/Lib/Dead.cs Lib Dead && old src/Lib/Dead.cs; }
  echo '<!-- edited -->' >>src/App/App.csproj
  building edit
  [ "$code" -eq 1 ] || fail "wanted exit 1, got $code"
}

# While MSBuild looks for sources one is not there, and then it is back as it was.
away_for_a_moment() {
  export XDG_CACHE_HOME="$work/${FUNCNAME[0]}.cache"
  mkdir src/Lib/Models && dead src/Lib/Models/Dead.cs Lib.Models Dead && old src/Lib/Models/Dead.cs src/Lib/Models && sleep 1
  # Until MSBuild has written down the first project.
  # shellcheck disable=SC2329 # Called by its name.
  away() {
    local waited=0
    mv "$1" "$work/${1##*/}.away"
    until [ -n "$(find "$XDG_CACHE_HOME/dncheck" -name '*.project' 2>/dev/null)" ] || [ "$waited" -gt 600 ]; do sleep 0.05 && waited=$((waited + 1)); done
    mv "$work/${1##*/}.away" "$1"
  }
  building away src/Lib/Models/Dead.cs
  [ "$code" -eq 1 ] || fail "a file: wanted exit 1, got $code"
  rm -rf "${XDG_CACHE_HOME:?}"
  building away src/Lib/Models
  [ "$code" -eq 1 ] || fail "a folder: wanted exit 1, got $code"
  mkdir -p src/Lib/Only && mv src/Lib/Models src/Lib/Only/ && rm -rf "${XDG_CACHE_HOME:?}" && sleep 1
  building away src/Lib/Only
  [ "$code" -eq 1 ] || fail "a folder of folders: wanted exit 1, got $code"
}

# A step of the build swaps the source for a clean one while the compiler reads it, and puts it back.
source_swapped_for_the_build() {
  local here
  here="$(native "$PWD")"
  style && cp src/Lib/Calc.cs dirty.txt && lib 1 && cp src/Lib/Calc.cs clean.txt && style
  project src/Lib/Lib.csproj '' '</ItemGroup><Target Name="Swap" BeforeTargets="CoreCompile"><Copy SourceFiles="'"$here/clean.txt"'" DestinationFiles="'"$here/src/Lib/Calc.cs"'" /></Target><Target Name="Back" AfterTargets="CoreCompile"><Copy SourceFiles="'"$here/dirty.txt"'" DestinationFiles="'"$here/src/Lib/Calc.cs"'" /></Target><ItemGroup>'
  want 1 IDE0044 . --lint
  want 1 IDE0044 . --lint
}

new_file_for_an_outside_pattern() {
  mkdir ws shared && mv src "all.$sln" ws/
  # shellcheck disable=SC2016 # MSBuild reads the variable
  (cd ws && project src/Lib/Lib.csproj '<Outside>../../../shared</Outside>' '<Compile Include="$(Outside)/**/*.cs" />')
  green ws
  mkdir shared/deep && dead shared/deep/Dead.cs Lib Dead && old shared/deep/Dead.cs shared/deep
  want 2 'Dead.cs changed' ws --no-build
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
  want 0 'cannot tell where that is' .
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
  want 1 '!msbuild:' . --timing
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

never_still() {
  local here
  here="$(native "$PWD")"
  # shellcheck disable=SC2016 # MSBuild reads the expression
  settings '' '<Target Name="Race" AfterTargets="CoreCompile"><WriteLinesToFile File="'"$here/src/App/more.props"'" Lines="&lt;Project&gt;&lt;!-- $([System.Guid]::NewGuid()) --&gt;&lt;/Project&gt;" Overwrite="true" /></Target>'
  want 2 'keeps changing' .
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
  want 1 'Calc.cs:5: \[lint\] IDE0044' . --lint
  cp "$out" "$out.warm"
  XDG_CACHE_HOME="$work/${FUNCNAME[0]}.cache" want 1 'Calc.cs:5: \[lint\] IDE0044' . --lint
  ! dotnet build -c Release -v quiet || fail 'a normal build passed because dncheck ran before it'
}

# What a library does with a type counts only when a call provably hands it over.
libraries() {
  mkdir library && project library/Library.csproj '' && cp "$here/library/Library.cs" library/
  dotnet build library -c Release -o library/out -v quiet
  mkdir handlers && project handlers/Handlers.csproj '' && cp "$here/library/Handlers.cs" handlers/
  dotnet build handlers -c Release -o library/out -v quiet
  project src/Lib/Lib.csproj '' '<Reference Include="Library" HintPath="../../library/out/Library.dll" /><Reference Include="Handlers" HintPath="../../library/out/Handlers.dll" />'
  cp "$here/library/User.cs" src/Lib/ && lib 'Used.Run()'
  want 1 'DeadHidden' "all.$sln" --dead-code
  grep '\[dead-code/all\]' "$out" | sed "s/.*'\(.*\)'.*/\1/" | sort >"$out.found"
  grep -o 'Dead[A-Z][A-Za-z]*' "$here/library/User.cs" | sort -u | diff - "$out.found" || fail 'the names that start with Dead, and no others, must be reported'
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
  printf 'using Microsoft.AspNetCore.Http.HttpResults;\n\nnamespace App;\n\npublic record Payload(string Name);\n\npublic record Reply(string Message);\n\npublic record Other(string DeadText);\n\npublic static class Program\n{\n    public static async Task Main()\n    {\n        var app = WebApplication.CreateBuilder().Build();\n        app.MapPost("/", (Payload p) => new Reply(p.Name));\n        app.MapGet("/", Results<Ok<Reply>, NotFound> () => TypedResults.Ok(new Reply("a")));\n        Console.WriteLine(new Other("a").GetHashCode() + Lib.Calc.One());\n        await app.RunAsync();\n    }\n}\n' >src/App/Program.cs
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

# dncheck copies nothing, but a build does.
copied_files() {
  mkdir "$work/outside.$$" && echo x | tee "$work/outside.$$/far.txt" src/Lib/note.md app.config >/dev/null
  echo '<configuration />' >src/App/app.config
  project src/Lib/Lib.csproj '' '<None Include="note.md" CopyToOutputDirectory="PreserveNewest" /><Content Include="'"$(native "$work/outside.$$")"'/far.txt" CopyToOutputDirectory="Always" />'
  green
  mv src/Lib/note.md kept && want 3 MSB3030 . && mv kept src/Lib/note.md
  green
  mv "$work/outside.$$/far.txt" kept && want 3 MSB3030 . && mv kept "$work/outside.$$/far.txt"
  green
  # There, but nothing that a build could copy. Without a memory too.
  if ! no_locks "${FUNCNAME[0]}"; then
    chmod 000 src/Lib/note.md && want 3 MSB3021 . && want 3 MSB3021 . --no-memory && chmod 644 src/Lib/note.md
    green
  fi
  mv src/Lib/note.md kept && mkdir src/Lib/note.md && want 3 MSB3025 . --no-memory && rmdir src/Lib/note.md && mv kept src/Lib/note.md
  green
  project src/App/App.csproj '<OutputType>Exe</OutputType>' '<ProjectReference Include="../Lib/Lib.csproj" /><None Include="../Lib/bin/Release/made.txt" CopyToOutputDirectory="Always" />'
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

# Its own output, or the log of something else, is no reason to doubt the answer.
log_beside_the_code() {
  "${dncheck[@]}" . >run.log 2>&1
  (for _ in $(seq 600); do echo line >>other.log && sleep 0.1; done) &
  local writer=$!
  dead src/Lib/Dead.cs Lib Dead
  want 1 "!Checking again" . --dead-code
  kill $writer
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
  # Also when the compiler is given the same file, and an edit of such a file alone needs no MSBuild.
  echo false >strict.txt
  project src/Lib/Lib.csproj '' '<AdditionalFiles Include="../../strict.txt" />'
  green
  lib 2 && no_msbuild .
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
  grep -rhoE '\b[A-Za-z]*Dead[A-Za-z]*' src/App --include='*.cs' | sort -u >names
  while read -r name; do grep -q "'$name'" "$out" || fail "$name is dead"; done <names
}

# A test that writes a type out says nothing about production.
used_only_by_a_test() {
  mkdir src/Tests && project src/Tests/Tests.csproj '<IsTestProject>true</IsTestProject>' '<ProjectReference Include="../Lib/Lib.csproj" />'
  solution all src/App/App.csproj src/Lib/Lib.csproj src/Tests/Tests.csproj
  printf 'namespace Lib;\n\npublic record Answer(string Text);\n\npublic static class Calc\n{\n    public static int One() => new Answer("a").GetHashCode();\n}\n' >src/Lib/Calc.cs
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
  want 0 "compiler: .*${sdks[1]}" . --timing
  grep -q "SDK ${sdks[1]}, " "$out" || fail 'the other SDK was not named'
  no_msbuild
  pin "${sdks[0]}" && lib 2
  want 0 "compiler: .*${sdks[0]}" . --timing
}

# What dncheck remembers must never be what stops it.
# Without --memory an old answer counts for nothing, not even one that looks whole.
no_memory_by_default() {
  export XDG_CACHE_HOME="$work/${FUNCNAME[0]}.cache"
  dead src/Lib/Zed.cs Lib Zed
  want 1 "'Zed' is never used" .
  # Never written by dncheck: the answer is taken out, and the sum fits again.
  local file sum
  file="$(echo "$XDG_CACHE_HOME"/dncheck/*/memory.json)"
  tail -n +2 "$file" | sed 's/"Answers":{\("[^"]*"\):\[[^]]*\]}/"Answers":{\1:[]}/' >"$work/${FUNCNAME[0]}.lie"
  sum="$( (sha256sum "$work/${FUNCNAME[0]}.lie" 2>/dev/null || shasum -a 256 "$work/${FUNCNAME[0]}.lie") | cut -c1-24 | tr a-f A-F)"
  { echo "$sum" && cat "$work/${FUNCNAME[0]}.lie"; } >"$file"
  green
  dncheck=("${plain[@]}")
  want 1 "'Zed' is never used" .
  want 1 'msbuild:' . --timing
  # What it leaves behind is there for whoever asks for it.
  want 1 '!msbuild:' . --timing --memory
  rm src/Lib/Zed.cs
  green
  want 2 'does not go with' . --no-build --no-memory
}

unusable_memory() {
  # With a generator, which Windows does not let go of while it is loaded.
  generator Two true && lib 'Made.Two()'
  export XDG_CACHE_HOME="$work/${FUNCNAME[0]}.cache"
  green
  local sheet damaged=""
  for sheet in "$XDG_CACHE_HOME"/dncheck/*/sheets/*.sheet; do
    if grep -qa 'App\.csproj' "$sheet"; then : >"$sheet" && damaged="$sheet"; fi
  done
  [ -n "$damaged" ] || fail 'found nothing to damage'
  # The generator runs again for this one, and then the sheet of App is asked for. It is made again, and nothing else is forgotten.
  echo '// edited' >>src/Lib/Calc.cs
  no_msbuild .
  [ -s "$damaged" ] || fail 'the sheet is still empty'
  # Now it cannot even be written. Windows calls that a matter of rights, and there dncheck says so and stops.
  case "$(uname -s)" in MINGW* | MSYS*) return 0 ;; esac
  rm "$damaged" && mkdir "$damaged"
  echo '// edited' >>src/Lib/Calc.cs
  want 0 'starts again' .
  want 0 '!starts again' .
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
    want 0 '!starts again' .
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
    no_msbuild .
    cat "$work/line.txt" >>"$file" && rm "src/Lib/New$n.cs"
    no_msbuild .
  done
}

warnings_are_shown() {
  printf 'namespace Lib;\n\npublic static class Calc\n{\n    public static int One() => Environment.GetEnvironmentVariable("x").Length;\n}\n' >src/Lib/Calc.cs
  want 0 'src/Lib/Calc.cs(5,32): warning CS8602: ' .
  want 0 'no issues found, 1 compiler warning' . --no-build
  want 0 'warning CS8602' . --lint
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

# Options and JSON: the program names the type once, and a library makes it, with all that it holds.
made_from_settings() {
  web 'Console.WriteLine(builder.Configuration.GetSection("a").Get<Mail>()?.Hosts.Count);\nbuilder.Services.Configure<Shop>(builder.Configuration.GetSection("b"));\nbuilder.Services.AddOptions<Bank>().Bind(builder.Configuration.GetSection("c"));\nvar bound = new Bound();\nbuilder.Configuration.Bind(bound);\nConsole.WriteLine(builder.Configuration.GetSection("d").Get(typeof(ByType)));'
  printf 'namespace App;\n\npublic class Mail\n{\n    public List<Server> Hosts { get; set; } = [];\n}\n\npublic class Server\n{\n    public string? Name { get; set; }\n\n    public int DeadMethod() => 1;\n}\n\npublic class Shop\n{\n    public int Size { get; set; }\n}\n\npublic class Bank\n{\n    public int Rate { get; set; }\n}\n\npublic class Bound\n{\n    public int Value { get; set; }\n}\n\npublic class ByType\n{\n    public int Number { get; set; }\n}\n' >src/App/Options.cs
  want 1 DeadMethod . --dead-code
  [ "$(grep -c 'dead-code/all' "$out")" -eq 1 ] || fail 'only DeadMethod is dead'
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
  no_msbuild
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
  want 2 'Calc.cs' .
  ! grep -q '   at ' "$out" || fail 'a stack trace says nothing to a reader'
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
  no_msbuild .
  echo broken >>"$away/real/L.cs"
  want 3 'build failed' .
}

# Editors leave such links as a mark: C# to every pattern, and no file behind them.
link_to_nothing() {
  no_links "${FUNCNAME[0]}" && return 0
  green
  ln -s kirin@nowhere src/Lib/.#Calc.cs
  want 2 'Calc.cs' .
  want 2 'Calc.cs' .
  rm src/Lib/.#Calc.cs
  green
  ln -s kirin@nowhere src/Lib/.#Calc.cs
  want 2 'Calc.cs' .
  echo '// here' >src/Lib/kirin@nowhere
  green
}

package_files() {
  export NUGET_PACKAGES="$work/${FUNCNAME[0]}.packages" XDG_CACHE_HOME="$work/${FUNCNAME[0]}.cache"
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
  rm -rf "$XDG_CACHE_HOME"
  want 3 'team.props changed while this ran' .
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
  want 0 '!Checking again' .
  [ -d "$NUGET_PACKAGES/team.pack" ] || fail 'nothing was unpacked'
  no_msbuild .
}

# A step may read what dncheck cannot list, or what lies behind a link, even when it hides behind other names.
steps_by_other_names() {
  no_links "${FUNCNAME[0]}" && return 0
  mkdir "$work/${FUNCNAME[0]}.out" && echo 0 >"$work/${FUNCNAME[0]}.out/a.txt" && ln -s "$work/${FUNCNAME[0]}.out" gate
  # shellcheck disable=SC2016 # MSBuild reads the variables
  project src/Lib/Lib.csproj '<HostToRun>_CreateAppHost</HostToRun>' '</ItemGroup><Target Name="_CreateAppHost" /><Target Name="Early" BeforeTargets="CoreCompile" DependsOnTargets="$(HostToRun)" /><Target Name="Look" BeforeTargets="_CreateAppHost"><Copy SourceFiles="../../gate/a.txt" DestinationFolder="$(IntermediateOutputPath)" /></Target><ItemGroup>'
  want 0 'cannot tell what is in gate, so every run starts MSBuild' .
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
  # NuGet writes its settings while this runs, and that is no reason to start over.
  want 0 '!Checking again' .
  local file
  file="$(find "$HOME" -iname nuget.config | head -n 1)"
  [ -n "$file" ] || fail 'NuGet wrote no settings of its own'
  # MSBuild has a folder there too.
  local settings="$HOME/.local/share"
  [ "$(uname -s)" != Darwin ] || settings="$HOME/Library/Application Support"
  settings+=/Microsoft/MSBuild/Current/Imports/Microsoft.Common.props/ImportBefore && warned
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

# Nobody can read this one, and the build only asks whether it is there. dncheck says so, for that costs time. What no build asks for costs none.
unreadable_files() {
  no_locks "${FUNCNAME[0]}" && return 0
  mkfifo src/Lib/pipe.zzz run && echo x >src/Lib/secret.zzz && cp src/Lib/secret.zzz src/Lib/id_rsa && chmod 000 src/Lib/secret.zzz src/Lib/id_rsa
  mkdir -m 711 data && mkdir -m 000 locked && ln -s loop loop
  want 0 '!cannot tell' .
  no_msbuild .
  project src/Lib/Lib.csproj "</PropertyGroup><PropertyGroup Condition=\"Exists('secret.zzz')\"><Mine>1</Mine>"
  want 0 'cannot tell what is in .*secret.zzz, so every run starts MSBuild' .
  want 0 'cannot tell what is in .*secret.zzz, so every run starts MSBuild' . --timing
  [ "$(grep -c 'cannot tell' "$out")" -eq 1 ] || fail 'wanted it once'
  grep -q 'msbuild:' "$out" || fail 'wanted MSBuild'
  chmod 644 src/Lib/secret.zzz
  green
  no_msbuild .
}

# As a full disk or a crash leaves it. The file whose line is lost would be dead code.
damaged_memory() {
  export XDG_CACHE_HOME="$work/${FUNCNAME[0]}.cache"
  local kind file found
  for kind in line empty half project assembly sheet; do
    rm -rf "$XDG_CACHE_HOME" src/Lib/Zed.cs && lib 1
    green
    dead src/Lib/Zed.cs Lib Zed
    want 1 "'Zed' is never used" .
    found=""
    while read -r file; do
      case "$kind:$file" in
      line:*.args) grep -v 'Zed\.cs' "$file" >"$work/$kind.damaged" ;;
      empty:*.args) : >"$work/$kind.damaged" ;;
      half:*.args | project:*.project | assembly:*.dll | sheet:*.sheet) head -c $(($(wc -c <"$file") / 2)) "$file" >"$work/$kind.damaged" ;;
      *) continue ;;
      esac
      cat "$work/$kind.damaged" >"$file" && found=yes
    done < <(find "$XDG_CACHE_HOME" -type f)
    [ -n "$found" ] || fail "found nothing to damage: $kind"
    lib 2
    want 1 "'Zed' is never used" .
    case "$kind" in assembly | sheet) ;; *) grep -q 'damaged, so it starts from nothing' "$out" || fail "said nothing: $kind" ;; esac
    want 1 '!damaged' .
  done
  # Reading a pipe would wait forever.
  case "$(uname -s)" in MINGW* | MSYS*) return 0 ;; esac
  file="$(echo "$XDG_CACHE_HOME"/dncheck/*/memory.json)" && rm "$file" && mkfifo "$file"
  want 1 'damaged, so it starts from nothing' .
}

# The next one is for another configuration, and still waits for what the killed one left behind.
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
  [ "$(wc -l <"$log")" -ge 4 ] || fail 'wanted two builds'
  [ -z "$(uniq -d "$log")" ] || fail 'two builds at once'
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
  no_msbuild .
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

all="skipped_folder file_outside_root settings_outside_root solution_elsewhere project_left_out project_not_in_solution
no_reference_assembly generator_edit generator_gives_nothing no_build_sees_a_moved_file no_build_sees_a_deleted_file
no_build_sees_an_import two_questions failed_compile_keeps_no_log failed_build_keeps_no_log own_error_log analyzers_off links
link_cycle under_a_folder_named_obj resharper_restore extension_block glob_without_match environment same_size_same_time
space_in_path docs_and_plain_build two_frameworks pack_on_build leaves_no_trace own_build_is_untouched using_order generated_code debug_only_code debug_only_in_a_project_file debug_asked_for_by_another_name debug_only_member fsharp_project old_json_is_removed the_cause_and_not_what_follows
environment_in_a_response_file no_build_after_a_delete killed_with_a_build_running output_of_another_state warnings_as_errors other_rules_that_stop_a_build file_asked_for_by_an_item warnings_as_errors_in_own_obj same_project_name missing_sdk other_sdk bad_doc_comment
style_rule_as_error source_swapped_for_the_build new_file_for_an_outside_pattern new_file_that_a_condition_asks_for
pattern_that_cannot_be_followed file_added_beside_other_patterns file_added_while_running never_still large_file slow_rules second_main partial_type_per_framework
all_style_rules_off style_error_in_an_edit libraries scan_with_a_filter web_handler web_conventions compiler_files compiler_files_too rule_sets copied_files empty_files text_of_any_ending log_beside_the_code own_step_reads_a_file setting_from_a_file folder_that_a_condition_asks_for
file_that_a_comment_includes only_debug_lacks_a_file used_only_by_a_test one_edit_needs_no_build internals edited_while_running two_at_once another_is_writing other_name_comes_and_goes away_for_a_moment used_code
switch_of_sdk no_memory_by_default unusable_memory folder_under_two_names edited_beside_a_new_file warnings_are_shown warnings_that_a_package_takes_back api_controller controller_by_name made_from_settings traversal plain_words default_rules
linked_settings linked_code link_to_nothing package_files new_packages steps_by_other_names folders_for_a_step gone_while_it_builds sources_of_the_user response_file_in_another environment_names_another_file unreadable_files damaged_memory killed_with_another_configuration killed_and_again host_is_signed outside_project_file"
failed=0
batch=()
finish() {
  local name
  for name in ${batch[@]+"${batch[@]}"}; do
    if [ "$(cat "$work/$name.code")" -eq 0 ]; then
      echo "✅ $name"
    else
      failed=$((failed + 1))
      echo "❌ $name: $(grep '^FAILED' "$work/$name.log" || tail -n 1 "$work/$name.log")"
      [ -n "${QUIET:-}" ] || sed 's/^/     /' "$work/$name.log"
    fi
  done
  batch=()
}
for name in ${ONLY:-$all}; do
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
[ "$failed" -eq 0 ] || { echo "❌ dncheck: $failed case(s) failed" && exit 1; }
echo "✅ dncheck: every case passed"
