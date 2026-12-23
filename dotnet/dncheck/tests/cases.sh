#!/usr/bin/env bash
# cases.sh <command that starts dncheck>: ways an old answer could be repeated, a problem lost, or used code reported.
# Each case is a function on its own two-project solution: App calls Lib. ONLY='name name' runs some of them.
set -euo pipefail
work="$(cd "$(mktemp -d)" && pwd -P)"
export XDG_CACHE_HOME="$work/cache" MSBUILDDISABLENODEREUSE=1
dncheck=("$@")
sdk="$(dotnet --version)"
net="net$(cut -d. -f1-2 <<<"$sdk")"
# SDK 8 knows only the old format.
case "$sdk" in 8.*) sln=sln ;; *) sln=slnx ;; esac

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
green() { want 0 "no issues found" "${@:-.}"; }

lib() { printf 'namespace Lib;\n\npublic static class Calc\n{\n    public static int One() => %s;\n}\n' "$1" >src/Lib/Calc.cs; }
settings() { printf '<Project><PropertyGroup><TargetFramework>%s</TargetFramework><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><UseAppHost>false</UseAppHost>%s</PropertyGroup>%s</Project>\n' "$net" "${1:-}" "${2:-}" >Directory.Build.props; }
project() { printf '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>%s</PropertyGroup><ItemGroup>%s</ItemGroup></Project>\n' "$2" "${3:-}" >"$1"; }
# solution <file without extension> <project>... A leading ! leaves that project out of the build.
solution() {
  local file="$1.$sln" project id left_out projects="" builds="" number=0
  shift
  for project in "$@"; do
    left_out=""
    [ "${project#!}" = "$project" ] || left_out='<Build Project="false" />'
    project="${project#!}" number=$((number + 1))
    if [ "$sln" = slnx ]; then
      projects="$projects<Project Path=\"$project\">$left_out</Project>"
    else
      id="{00000000-0000-0000-0000-00000000000$number}"
      projects="$projects"$'\n'"Project(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \"P$number\", \"$project\", \"$id\""$'\n'EndProject
      builds="$builds"$'\n'"$id.Release|Any CPU.ActiveCfg = Release|Any CPU"
      [ -n "$left_out" ] || builds="$builds"$'\n'"$id.Release|Any CPU.Build.0 = Release|Any CPU"
    fi
  done
  if [ "$sln" = slnx ]; then
    echo "<Solution>$projects</Solution>" >"$file"
  else
    printf 'Microsoft Visual Studio Solution File, Format Version 12.00%s\nGlobal\nGlobalSection(SolutionConfigurationPlatforms) = preSolution\nRelease|Any CPU = Release|Any CPU\nEndGlobalSection\nGlobalSection(ProjectConfigurationPlatforms) = postSolution%s\nEndGlobalSection\nEndGlobal\n' "$projects" "$builds" >"$file"
  fi
}
dead() { printf 'namespace %s;\n\npublic class %s;\n' "$2" "$3" >"$1"; }
style() { printf 'namespace Lib;\n\npublic static class Calc\n{\n    private static int counter = 1;\n    public static int One() => counter;\n}\n' >src/Lib/Calc.cs; }
# Git Bash copies instead of linking, unless Windows lets it.
no_links() { ! ln -s . "$work/link.$1" 2>/dev/null || [ ! -L "$work/link.$1" ]; }
native() { if command -v cygpath >/dev/null; then cygpath -m "$1"; else echo "$1"; fi; }
old() { touch -t 202001010000 "$@"; }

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

generator() { # what it writes, and when
  mkdir -p src/Gen
  # shellcheck disable=SC2016 # MSBuild reads the variable
  project src/Gen/Gen.csproj '' '<Reference Include="Microsoft.CodeAnalysis" HintPath="$(MSBuildToolsPath)/Roslyn/bincore/Microsoft.CodeAnalysis.dll" Private="false" />'
  cat >src/Gen/G.cs <<EOF
using Microsoft.CodeAnalysis;

namespace Gen;

[Generator]
public class G : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        if ($2) context.RegisterPostInitializationOutput(c => c.AddSource("X.cs", "namespace Lib; public static class Made { public static int $1() => 2; }"));
    }
}
EOF
  solution all src/App/App.csproj src/Lib/Lib.csproj src/Gen/Gen.csproj
  project src/Lib/Lib.csproj '' '<ProjectReference Include="../Gen/Gen.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />'
}

generator_edit() {
  generator Two true && lib 'Made.Two()'
  green
  sed 's/Two()/Three()/' src/Gen/G.cs >"$work/g.txt" && cat "$work/g.txt" >src/Gen/G.cs
  want 3 "definition for 'Two'" .
}

generator_gives_nothing() {
  generator Two 'AppDomain.CurrentDomain.FriendlyName != "dncheck"' && lib 'Made.Two()'
  want 2 'could not be read' . --dead-code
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
  want 2 'without the style analyzers' . --lint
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

warnings_as_errors() {
  settings "<TreatWarningsAsErrors>true</TreatWarningsAsErrors><EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>${1:-}"
  style
  printf '[*.cs]\ndotnet_diagnostic.IDE0044.severity = warning\n' >.editorconfig
  want 1 IDE0044 . --lint
  ! dotnet build -c Release -v quiet || fail 'a normal build passed because dncheck ran before it'
}

# shellcheck disable=SC2016 # MSBuild reads the variable
warnings_as_errors_in_own_obj() { warnings_as_errors '<BaseIntermediateOutputPath>$(MSBuildProjectDirectory)/made/</BaseIntermediateOutputPath>'; }

same_project_name() {
  mkdir -p other/Lib && project other/Lib/Lib.csproj '<AssemblyName>Other</AssemblyName>' && dead other/Lib/Dead.cs Lib Dead
  project src/App/App.csproj '<OutputType>Exe</OutputType>' '<ProjectReference Include="../Lib/Lib.csproj" /><ProjectReference Include="../../other/Lib/Lib.csproj" />'
  want 1 "'Dead' is never used" .
  grep -q '3 projects' "$out" || fail 'a project was lost'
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
  want 0 "!Elapsed" .
  want 0 "!Elapsed" . --lint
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
  touch once && echo '// new' >src/Lib/New.cs
  want 2 'changed while this ran' . --lint
  want 3 'build failed' . --lint
}

two_at_once() {
  dead src/Lib/Dead.cs Lib Dead
  "${dncheck[@]}" . >"$out.2" 2>&1 &
  want 1 "'Dead' is never used" .
  ! wait $! || fail 'the other run found nothing'
  grep -q "'Dead' is never used" "$out.2"
}

used_code() {
  cp "$here/used/Lib.cs" src/Lib/Used.cs
  lib 'Used.Run()'
  green . --dead-code
}

here="$(cd "$(dirname "$0")" && pwd)"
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

all="skipped_folder file_outside_root settings_outside_root solution_elsewhere project_left_out project_not_in_solution
no_reference_assembly generator_edit generator_gives_nothing no_build_sees_a_moved_file no_build_sees_a_deleted_file
no_build_sees_an_import two_questions failed_compile_keeps_no_log failed_build_keeps_no_log own_error_log analyzers_off links
link_cycle under_a_folder_named_obj resharper_restore extension_block glob_without_match environment same_size_same_time
space_in_path docs_and_plain_build two_frameworks pack_on_build leaves_no_trace warnings_as_errors warnings_as_errors_in_own_obj same_project_name missing_sdk other_sdk bad_doc_comment
style_rule_as_error one_edit_needs_no_build internals edited_while_running two_at_once used_code"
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
