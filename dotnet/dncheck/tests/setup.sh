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
# A dotnet folder with two SDKs that this dncheck works with, as `dotnet` from now on: sdks has their versions. Not where there are no links.
sdks=()
two_sdks() { # <folder for it, if there is only one>
  local home one
  home="$(dirname "$(dirname "$(dotnet --list-sdks | grep "^$sdk " | sed 's/.*\[\(.*\)\]/\1/' || true)/$sdk")")"
  while read -r one; do
    case "$one" in "$sdk" | 8.0.[123]*) ;; "${sdk%%.*}".*) sdks=("$sdk" "$one") ;; esac
  done < <(dotnet --list-sdks | cut -d' ' -f1)
  [ "${#sdks[@]}" -eq 0 ] || return 0
  mkdir "$1" && cp "$home/dotnet" "$1/" 2>/dev/null || return 0
  for one in "$home"/*; do
    case "$(basename "$one")" in dotnet | sdk) ;; *) ln -s "$one" "$1/" && [ -L "$1/$(basename "$one")" ] || return 0 ;; esac
  done
  # The second is the first by another name. `dotnet` follows a link to the folder or to its own files, so these are copies.
  mkdir -p "$1/sdk/${sdk%??}98" && ln -s "$home/sdk/$sdk" "$1/sdk/$sdk"
  for one in "$home/sdk/$sdk"/* "$home/sdk/$sdk/.version"; do
    if [ -d "$one" ]; then ln -s "$one" "$1/sdk/${sdk%??}98/"; else cp "$one" "$1/sdk/${sdk%??}98/"; fi
  done
  sdks=("$sdk" "${sdk%??}98")
  export PATH="$1:$PATH" DOTNET_ROOT="$1"
}
pin() { echo "{ \"sdk\": { \"version\": \"$1\", \"rollForward\": \"disable\" } }" >global.json; }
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

# Files that the compiler is given besides code. Only a public key: nothing here is secret.
key=0024000004800000940000000602000000240000525341310004000001000100f561df277c6c0b497d629032b410cdcf286e537c054724f7ffa0164345f62b3e642029d7a80cc351918955328c4adc8a048823ef90b0cf38ea7db0d729caf2b633c3babe08b0310198c1081995c19029bc675193744eab9d7345b8a67258ec17d112cebdbbb2a281487dceeafb9d83aa930f32103fbe1d2911425bc5744002c7
bytes() { while read -r -n 2 one && [ -n "$one" ]; do printf '%b' "\\x$one"; done <<<"$1"; }
icon=0000010001000101000001002000300000001600000028000000010000000200000001002000000000000400000000000000000000000000000000000000ffffffff00000000
ruleset() { printf '<RuleSet Name="r" ToolsVersion="17.0">%s<Rules AnalyzerId="Microsoft.CodeQuality.Analyzers" RuleNamespace="Microsoft.CodeQuality.Analyzers"><Rule Id="CA2200" Action="%s" /></Rules></RuleSet>' "${2:-}" "$1"; }
# A file of texts, one with the name A and one with this name. Twice A is a warning of an SDK step, and it comes only when the step has something to do.
resx() { echo "<root><resheader name=\"resmimetype\"><value>text/microsoft-resx</value></resheader><resheader name=\"version\"><value>2.0</value></resheader><resheader name=\"reader\"><value>System.Resources.ResXResourceReader, System.Windows.Forms</value></resheader><resheader name=\"writer\"><value>System.Resources.ResXResourceWriter, System.Windows.Forms</value></resheader><data name=\"A\"><value>1</value></data><data name=\"$1\"><value>2</value></data></root>"; }
other_files() { # into this folder
  mkdir -p "$1/docs" && echo text | tee "$1/data.txt" "$1/link.txt" "$1/embed.txt" "$1/beside.json" "$1/docs/a.md" >/dev/null
  echo '/resource:response.txt' >"$1/more.rsp" && echo text >"$1/response.txt" && echo '{}' >"$1/source.json"
  bytes "$key" >"$1/key.snk" && bytes "$icon" >"$1/app.ico"
  echo '<assembly manifestVersion="1.0" xmlns="urn:schemas-microsoft-com:asm.v1"></assembly>' >"$1/app.manifest"
  ruleset None >"$1/inner.ruleset" && ruleset None '<Include Path="inner.ruleset" Action="Default" />' >"$1/outer.ruleset"
}
# shellcheck disable=SC2016 # MSBuild reads the variable
other_settings='<SignAssembly>true</SignAssembly><PublicSign>true</PublicSign><AssemblyOriginatorKeyFile>key.snk</AssemblyOriginatorKeyFile><ApplicationIcon>app.ico</ApplicationIcon><ApplicationManifest>app.manifest</ApplicationManifest><EnableSourceLink>false</EnableSourceLink><SourceLink>$(MSBuildProjectDirectory)/source.json</SourceLink><CompilerResponseFile>more.rsp</CompilerResponseFile><CodeAnalysisRuleSet>outer.ruleset</CodeAnalysisRuleSet>'
other_items='<EmbeddedResource Include="data.txt" /><LinkResource Include="link.txt" /><EmbeddedFiles Include="embed.txt" /><None Include="beside.json" CopyToOutputDirectory="PreserveNewest" /><AdditionalFiles Include="docs/**/*.md" />'
