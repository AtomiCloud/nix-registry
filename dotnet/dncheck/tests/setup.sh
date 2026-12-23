# shellcheck shell=bash disable=SC2034
# What cases.sh and soak.sh both make their solutions with.
sdk="$(dotnet --version)"
net="net$(cut -d. -f1-2 <<<"$sdk")"
# SDK 8 knows only the old format.
case "$sdk" in 8.*) sln=sln ;; *) sln=slnx ;; esac

native() { if command -v cygpath >/dev/null; then cygpath -m "$1"; else echo "$1"; fi; }
settings() { printf '<Project><PropertyGroup><TargetFramework>%s</TargetFramework><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><UseAppHost>false</UseAppHost>%s</PropertyGroup>%s</Project>\n' "$net" "${1:-}" "${2:-}" >Directory.Build.props; }
project() { printf '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>%s</PropertyGroup><ItemGroup>%s</ItemGroup></Project>\n' "$2" "${3:-}" >"$1"; }
# solution <file without extension> <project>... A leading ! leaves that project out of the build.
solution() {
  local file="$1.$sln" project id left_out configuration projects="" builds="" number=0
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
      for configuration in Release Debug; do
        builds="$builds"$'\n'"$id.$configuration|Any CPU.ActiveCfg = $configuration|Any CPU"
        [ -n "$left_out" ] || builds="$builds"$'\n'"$id.$configuration|Any CPU.Build.0 = $configuration|Any CPU"
      done
    fi
  done
  if [ "$sln" = slnx ]; then
    echo "<Solution>$projects</Solution>" >"$file"
  else
    printf 'Microsoft Visual Studio Solution File, Format Version 12.00%s\nGlobal\nGlobalSection(SolutionConfigurationPlatforms) = preSolution\nRelease|Any CPU = Release|Any CPU\nDebug|Any CPU = Debug|Any CPU\nEndGlobalSection\nGlobalSection(ProjectConfigurationPlatforms) = postSolution%s\nEndGlobalSection\nEndGlobal\n' "$projects" "$builds" >"$file"
  fi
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
