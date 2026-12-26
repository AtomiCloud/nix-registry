#!/usr/bin/env bash
# soak.sh <seed> <steps> <command that starts dncheck>: changes a solution at random, and after every step wants the same
# answer, word for word, as a fresh copy of the same files gets. And a build of that copy must fail exactly when dncheck says so.
# FILTER=1 also asks about some of the projects, with a solution filter: whatever that calls unused, the whole solution must call unused too.
# KEEP=<new folder> keeps every step that went wrong, LOUD=1 prints every step.
# shellcheck disable=SC2154 # setup.sh sets sdk, net and sln
set -euo pipefail
seed="$1" steps="$2"
shift 2
dncheck=("$@")
here="$(cd "$(dirname "$0")" && pwd)"
# shellcheck source=/dev/null
source "$here/setup.sh"
work="$(cd "$(mktemp -d)" && pwd -P)"
export MSBUILDDISABLENODEREUSE=1 SharedCompilationId="${SharedCompilationId:-dncheck-soak-$$}"
mkdir -p "$work"/{repo,shelf,branch} && cd "$work/repo"
two_sdks "$work/dotnet"

# The same numbers for a seed in every version of bash.
rnd() { seed=$(((seed * 1103515245 + 12345) & 0x7fffffff)) && n=$(((seed >> 16) % $1)); }
pick() { rnd $# && shift "$n" && one="$1"; }
is() { rnd "$1" && [ "$n" -eq 0 ]; }

names=(Core Util Lib App Tests)
used_by() { case "$1" in Util | Lib) uses=Core ;; App) uses=Lib ;; Tests) uses=App ;; *) uses="" ;; esac }
code() { # <project> <class>
  local body="" i line
  used_by "$1"
  for i in 0 1 2; do
    is 25 || { rnd 9 && body+="    public static int M$i() => $n;"$'\n\n'; }
  done
  if [ -n "$uses" ] && ! is 3; then
    pick C0 C1 && line="$uses.$one" && rnd 3
    body+="    public static int U() => $line.M$n();"$'\n\n'
  fi
  if is 3; then body+="    private static int count = 1;"$'\n\n'"    public static int N() => count;"$'\n\n'; fi
  if is 4; then body+="    public static object O() { object o = new object(); return o; }"$'\n\n'; fi
  if is 4; then body+="#if DEBUG"$'\n'"    public static int D() => 1;"$'\n'"#endif"$'\n'; fi
  if [ "$1" = Core ] && is 3; then body+="#if WINDOWS"$'\n'"    public static int W() => C1.M0();"$'\n'"#endif"$'\n'; fi
  if [ "$1" = Lib ] && is 3; then body+="    public static int G() => Made.Two();"$'\n'; fi
  if [ "$1" = App ] && is 3; then body+="    public static int T() { try { return 1; } catch (System.Exception e) { throw e; } }"$'\n'; fi
  # A library reads what is private in it.
  if [ -n "${FILTER:-}" ] && [ "$1" != Core ] && is 3; then body+='    public static object J() => System.Text.Json.JsonSerializer.Deserialize<Core.Row>("{}");'$'\n'; fi
  if is 6; then echo "using System.Text;"; fi
  if is 8; then echo "#warning later"; fi
  if is 25; then line=internal; else line=public; fi
  printf 'namespace %s;\n\n%s static class %s\n{\n%s}\n' "$1" "$line" "$2" "$body"
}
two='<TargetFramework></TargetFramework><TargetFrameworks>'"$net;$net"'-windows</TargetFrameworks><EnableWindowsTargeting>true</EnableWindowsTargeting><DisableTransitiveFrameworkReferenceDownloads>true</DisableTransitiveFrameworkReferenceDownloads>'
describe() { # <project> [property]: its project file
  local about="${2:-}" items=""
  used_by "$1"
  [ -z "$uses" ] || items="<ProjectReference Include=\"../$uses/$uses.csproj\" />"
  # shellcheck disable=SC2016 # MSBuild reads the variables
  if [ -n "${FILTER:-}" ] && [ -n "$uses" ]; then
    local one=""
    pick "../$uses/$uses.csproj" "..\\$uses\\$uses.csproj" '$(MSBuildThisFileDirectory)../'"$uses/$uses.csproj" '$(MSBuildProjectDirectory)/../'"$uses/$uses.csproj"
    items="<ProjectReference Include=\"$one\" Condition=\"'\$(Nobody)' == ''\" />"
  fi
  case "$1" in
  Core) about+="$two" ;;
  Util) about+='<ProduceReferenceAssembly>false</ProduceReferenceAssembly>' ;;
  Lib) items+='<ProjectReference Include="../Util/Util.csproj" /><ProjectReference Include="../Gen/Gen.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />' ;;
  App) about+="<OutputType>Exe</OutputType>$other_settings" items+="$other_items" ;;
  Tests) about+='<IsTestProject>true</IsTestProject>' ;;
  esac
  project "src/$1/$1.csproj" "$about" "$items"
}

settings
mkdir -p src/{Core,Util,Lib,App,Tests}
generator Two true
other_files src/App
for p in "${names[@]}"; do
  describe "$p"
  for c in C0 C1; do code "$p" "$c" >"src/$p/$c.cs"; done
done
printf 'namespace App;\n\npublic static class Program\n{\n    public static int Main() => Lib.C0.M0();\n}\n' >src/App/Program.cs
[ -z "${FILTER:-}" ] || printf 'namespace Core;\n\npublic class Row\n{\n    [System.Text.Json.Serialization.JsonInclude]\n    private int Secret { get; set; } = 1;\n\n    private static int Unused() => 1;\n}\n' >src/Core/Row.cs
solution all src/{Core,Util,Lib,App,Tests,Gen}/*.csproj

run() { "${dncheck[@]}" "all.$sln" "$@"; }
aged() { if is 3; then touch -t 202001010000 "$1"; fi; }
source_file() { pick "${names[@]}" && p="$one" && pick C0 C1 X && c="$one" && file="src/$p/$c.cs"; }
shelve() { mkdir -p "$work/shelf/$(dirname "$1")" && cp -p "$1" "$work/shelf/$1"; }
tree() { (cd "$1" && find . \( -name bin -o -name obj \) -prune -o \( -type f -o -type l \) -print | sort); }
put() { mkdir -p "$(dirname "$2")" && rm -f "$2" && cp -P "$1" "$2"; }
alike() { if [ -L "$1" ] || [ -L "$2" ]; then [ "$(readlink "$1")" = "$(readlink "$2")" ]; else cmp -s "$1" "$2"; fi; }

edit() { source_file && code "$p" "$c" >"$file" && aged "$file"; }
comment() { source_file && if [ -f "$file" ]; then rnd 99 && echo "// $n" >>"$file" && aged "$file"; fi; }
broken() {
  source_file
  if [ -f "$file" ]; then
    shelve "$file" && echo broken >>"$file" && aged "$file"
    if is 2; then run >/dev/null 2>&1 || true; fi
  fi
}
away() { source_file && if [ -f "$file" ]; then shelve "$file" && rm "$file"; fi; }
# With the time it had, as a backup or an archive would.
back() { for file in $(tree "$work/shelf"); do if is 2; then cp -p "$work/shelf/$file" "$file" && rm "$work/shelf/$file"; fi; done; }
move() { source_file && if [ -f "$file" ]; then pick "${names[@]}" && [ "$one" = "$p" ] || mv "$file" "src/$one/$c.cs"; fi && file="$file -> $one"; }
style() {
  file=.editorconfig
  if [ -f "$file" ] && is 2; then rm "$file"; else
    pick IDE0005 IDE0044 IDE0022 CA2211 && local rule="$one" && pick none suggestion warning error
    printf '[*.cs]\ndotnet_diagnostic.%s.severity = %s\n' "$rule" "$one" >"$file" && aged "$file"
  fi
}
project_file() {
  # shellcheck disable=SC2016 # MSBuild reads the variables
  pick '' '<NoWarn>IDE0044</NoWarn>' '<DefineConstants>$(DefineConstants);WINDOWS</DefineConstants>' '<DefineConstants Condition="!$(DefineConstants.Contains(`DEBUG`))">$(DefineConstants);DEBUG</DefineConstants>' '<TreatWarningsAsErrors>true</TreatWarningsAsErrors>'
  local about="$one"
  pick "${names[@]}" && describe "$one" "$about" && file="$one $about" && aged "src/$one/$one.csproj"
}
props() { pick '' '<NoWarn>IDE0022</NoWarn>' '<ImplicitUsings>disable</ImplicitUsings>' '<Nullable>disable</Nullable>' '<MSBuildTreatWarningsAsErrors>true</MSBuildTreatWarningsAsErrors>' '<MSBuildWarningsAsErrors>CS1030</MSBuildWarningsAsErrors>' && settings "$one" && aged Directory.Build.props && strict "$one"; }
# What the whole build is told.
switches() {
  file=Directory.Build.rsp
  if [ -f "$file" ] && is 2; then rm "$file"; else pick -nologo -warnaserror -warnaserror:CS1030 && echo "$one" >"$file" && aged "$file" && strict "$one"; fi
}
# A strict setting shows nothing without a warning, and the two seldom meet by chance.
strict() {
  local about="$1"
  if [[ $about == *AsErrors* || $about == -warnaserror* ]] && is 2; then source_file && if [ -f "$file" ]; then echo '#warning later' >>"$file" && about+=" and a warning in $file"; fi; fi
  file="$about"
}
targets() {
  file=Directory.Build.targets
  if [ -f "$file" ] && is 2; then rm "$file"; else
    # shellcheck disable=SC2016 # MSBuild reads the variables
    pick '<ItemGroup><Compile Remove="**/X.cs" /></ItemGroup>' '<ItemGroup><Compile Include="$(MSBuildThisFileDirectory)shared/*.cs" /></ItemGroup>' '<Target Name="Say" AfterTargets="CoreCompile"><Exec Command="exit 0" /></Target>'
    echo "<Project>$one</Project>" >"$file" && aged "$file" && file="$one"
  fi
}
# Any other file that the compiler or the output folder gets. Without most of them there is no build.
other_file() {
  pick data.txt link.txt embed.txt beside.json docs/a.md docs/b.md Names.resx Names.resx response.txt more.rsp source.json key.snk app.ico app.manifest inner.ruleset outer.ruleset outer.ruleset
  file="src/App/$one"
  if [ -f "$file" ] && is 2; then rm "$file"; elif is 3; then other_files src/App; else
    case "$file" in
    *inner.ruleset) pick None Warning Error && ruleset "$one" >"$file" ;;
    *.ruleset) pick None Warning Error && ruleset "$one" '<Include Path="inner.ruleset" Action="Default" />' >"$file" ;;
    *.resx) pick A A B && resx "$one" >"$file" ;;
    *.rsp) rnd 9 && printf '/resource:response.txt\n/define:N%s\n' "$n" >"$file" ;;
    *) rnd 9 && echo "$n" >"$file" ;;
    esac
  fi
  if [ -f "$file" ]; then aged "$file"; fi
}
shared() { mkdir -p shared && file=shared/S.cs && if [ -f "$file" ] && is 2; then rm "$file"; else rnd 9 && echo "internal static class Shared { public static int S() => $n; }" >"$file"; fi; }
generated() { pick Two Two Three && sed "s/static int [A-Za-z]*()/static int $one()/" src/Gen/G.cs >"$work/g.txt" && cat "$work/g.txt" >src/Gen/G.cs && file="$one"; }
# Another SDK of the same kind, as a branch may ask for.
other_sdk() {
  file=global.json
  [ "${#sdks[@]}" -eq 2 ] || return 0
  pick "${sdks[@]}" '' && if [ -n "$one" ]; then pin "$one" && file="$one" && aged global.json; else rm -f global.json; fi
}
# A folder that two projects have, one of them by a link. What changes in it is news for both.
two_names() {
  mkdir -p src/Util/both && pick A B && file="src/Util/both/$one.cs"
  if is 3 && ln -s ../Util/both src/App/both 2>/dev/null; then file="link"; elif is 4 && [ -L src/App/both ]; then rm src/App/both && file="no link"; elif [ -f "$file" ] && is 3; then rm "$file"; else
    rnd 9 && printf 'namespace Both;\n\ninternal static class %s\n{\n    public static int M() => %s;\n}\n' "$one" "$([ "$n" -gt 1 ] && echo "$n" || echo Both.A.M)" >"$file" && aged "$file"
  fi
}
# What git does: only files that differ are written, with the time of now.
at=0
branch() {
  rnd 3 && file="to $n"
  local to="$work/branch/$n" from="$work/branch/$at" f
  rm -rf "${work:?}/branch/${at:?}" && mkdir -p "$from"
  for f in $(tree .); do put "$f" "$from/$f"; done
  at="$n"
  [ -d "$to" ] || return 0
  for f in $(tree .); do [ -e "$to/$f" ] || [ -L "$to/$f" ] || rm "$f"; done
  for f in $(tree "$to"); do alike "$to/$f" "$f" || put "$to/$f" "$f"; done
}
objects() { pick "${names[@]}" && rm -rf "src/${one:?}/obj" "src/${one:?}/bin" && file="$one"; }
build() { pick Release Debug && file="$one" && { dotnet build "all.$sln" -c "$one" -v quiet >/dev/null 2>&1 || true; }; }
part() {
  pick --lint --dead-code -cDebug && file="$one"
  case "$one" in -cDebug) run -c Debug ;; *) run "$one" ;; esac >/dev/null 2>&1 || true
}
start() { "${dncheck[@]}" "all.$sln" >/dev/null 2>&1 & }
# The build that a killed run leaves behind goes on. A plain build does not wait for it, and two builds in one folder disturb each other.
alone() {
  local left=600
  while [ -n "$(find "$work/repo" -path '*/obj/*' -newer "$work/quiet" -print -quit)" ] && [ "$((left -= 1))" -gt 0 ]; do touch "$work/quiet" && sleep 3; done
}
kill_one() {
  start
  local running=$!
  rnd 50 && file="after $n tenths" && sleep "$((n / 10)).$((n % 10))"
  pick KILL TERM INT && { kill "-$one" "$running" 2>/dev/null || true; } && { wait "$running" 2>/dev/null || true; }
  # dncheck waits for that build by itself.
  if is 2; then file+=", at once"; else touch "$work/quiet" && sleep 3 && alone; fi
}
# An edit while a run is under way.
race() {
  start
  local running=$!
  rnd 50 && sleep "$((n / 10)).$((n % 10))" && edit && { wait "$running" || true; }
}

# Every project as it could have been at the start, so that a broken one does not end the soak.
mend() {
  for p in "${names[@]}"; do
    rm -f "src/$p/X.cs" && describe "$p"
    for c in C0 C1; do printf 'namespace %s;\n\npublic static class %s\n{\n    public static int M0() => 1;\n\n    public static int M1() => 2;\n\n    public static int M2() => 3;\n}\n' "$p" "$c" >"src/$p/$c.cs"; done
  done
  sed "s/static int [A-Za-z]*()/static int Two()/" src/Gen/G.cs >"$work/g.txt" && cat "$work/g.txt" >src/Gen/G.cs
  rm -rf src/App/both src/Util/both
  settings && rm -f Directory.Build.targets Directory.Build.rsp .editorconfig src/App/docs/b.md src/App/Names.resx && other_files src/App
}

# answer <folder> <file>: exit code and every line, without what differs between two folders. Warnings come from what was compiled, so not each time.
# Of a failed build only the errors: MSBuild also names the project.
answer() {
  local code=0
  (cd "$1" && "${dncheck[@]}" "all.$sln") >"$2.raw" 2>&1 || code=$?
  {
    echo "exit $code"
    sed "s#$1#ROOT#g; /^⏳/d; /: warning /d" "$2.raw" | tr -d '\r' |
      if [ $code -eq 3 ]; then sed -n '/error /{ s/ \[[^]]*\]$//; p; }'; else cat; fi | LC_ALL=C sort -u
  } >"$2"
}
# agree <the fresh copy's answer> <answer>: the same lines. Of a failed build it may be fewer errors, but no other ones, and never none:
# without its compiler server, which dncheck's second try does not use, `dotnet build` itself stops at the first project with an error made of a warning.
agree() {
  cmp -s "$1" "$2" && return 0
  [ "$(head -n 1 "$1")" = 'exit 3' ] && [ "$(head -n 1 "$2")" = 'exit 3' ] && [ "$(wc -l <"$2")" -gt 1 ] && ! grep -qvxFf "$1" "$2"
}

differ=0 codes="" code=""
for step in $(seq "$steps"); do
  did=""
  if [ "$code" = 'exit 3' ] && is 2; then mend && did="mend; "; fi
  rnd 3
  for _ in $(seq $((n + 1))); do
    pick edit edit edit edit comment comment broken away back back move style project_file props switches switches targets other_file other_file other_sdk two_names two_names shared generated branch branch objects build part kill_one race
    action="$one" file=""
    "$action"
    did+="$action $file; "
  done
  rm -rf "${work:?}/fresh" && mkdir "$work/fresh"
  for f in $(tree .); do put "$f" "$work/fresh/$f"; done
  second=""
  if is 6; then
    answer "$PWD" "$work/second" &
    second=$!
  fi
  answer "$PWD" "$work/warm"
  answer "$work/fresh" "$work/cold"
  same=yes
  agree "$work/cold" "$work/warm" || { same=no && diff "$work/cold" "$work/warm" >"$work/why" || true; }
  if [ -n "$second" ]; then
    wait "$second"
    agree "$work/cold" "$work/second" || { same=no && { echo 'two at once:' && diff "$work/cold" "$work/second"; } >"$work/why" || true; }
  fi
  # Asked again with nothing changed: a warning that was made an error must not be forgotten.
  # Twice, because the first run stops at the error in Release, the next one at the same error in Debug, and only then there is nothing left to compile.
  if [ "$(head -n 1 "$work/warm")" = 'exit 3' ]; then
    for ask in second third; do
      answer "$PWD" "$work/again"
      agree "$work/cold" "$work/again" || { same=no && { echo "asked a $ask time:" && diff "$work/cold" "$work/again"; } >"$work/why" || true; }
    done
  fi
  code="$(head -n 1 "$work/cold")" && codes+="$code"$'\n'
  if is 4; then
    built=0
    for configuration in Release Debug; do (cd "$work/fresh" && dotnet build "all.$sln" -c "$configuration" -v quiet) >"$work/built" 2>&1 || built=3; done
    case "$code $built" in 'exit 3 3' | 'exit '[01]' 0') ;; *) same=no && { echo "dncheck says $code and dotnet build $built" && grep -m 3 error "$work/built"; } >"$work/why" || true ;; esac
  fi
  if [ -n "${FILTER:-}" ] && [ "$code" != 'exit 3' ]; then
    some=""
    for p in "${names[@]}"; do if is 2; then some+="${some:+, }\"src/$p/$p.csproj\""; fi; done
    printf '{ "solution": { "path": "all.%s", "projects": [ %s ] } }\n' "$sln" "${some:-\"src/Core/Core.csproj\"}" >"$work/fresh/some.slnf"
    asked=0
    (cd "$work/fresh" && "${dncheck[@]}" some.slnf) >"$work/some" 2>&1 || asked=$?
    grep '\[dead-code' "$work/some" | sort >"$work/some.dead" || true
    did+="filter $some: $(wc -l <"$work/some.dead" | tr -d ' '); "
    if [ $asked -gt 1 ] || grep -vxFf "$work/cold" "$work/some.dead" >"$work/more"; then same=no && { echo "with the filter $some, exit $asked:" && cat "$work/more" && tail -n 3 "$work/some"; } >"$work/why"; fi
  fi
  if [ $same = yes ]; then [ -z "${LOUD:-}" ] || echo "$step ✅ $code: $did"; else
    differ=$((differ + 1))
    echo "$step ❌ $did" && head -n 12 "$work/why"
    if [ -n "${KEEP:-}" ]; then mkdir -p "$KEEP/$step" && cp -Rp "$work/repo" "$work/warm" "$work/warm.raw" "$work/cold" "$KEEP/$step/"; fi
  fi
done
cd / && rm -rf "${work:?}"
echo "$steps steps, $(sort <<<"$codes" | grep . | uniq -c | tr -s ' \n' ' ')"
[ "$differ" -eq 0 ] || { echo "❌ dncheck: $differ step(s) got another answer than a fresh copy" && exit 1; }
echo "✅ dncheck: every step got the answer of a fresh copy"
