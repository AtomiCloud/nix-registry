#!/usr/bin/env bash
# locks.sh <seed> <steps> <command that starts dncheck>: changes, removes, links and locks files anywhere: in a small repository, beside it, in its
# package folder, and the facts that dncheck has written down. Each step first puts links and locks into a healthy repository and checks that, then something changes.
# The answer must be that of a run that starts from nothing, and never clean where that is not.
# KEEP=<new folder> keeps every step that went wrong, LOUD=1 prints every step.
# shellcheck disable=SC2154 # setup.sh sets net and sln
# shellcheck disable=SC2015,SC2094,SC2001 # say() only looks at the name of the file it writes for
set -uo pipefail
seed="$1" steps="$2"
shift 2
dncheck=("$@")
here="$(cd "$(dirname "$0")" && pwd)"
# shellcheck source=/dev/null
source "$here/setup.sh"
[ "$(id -u)" != 0 ] || { echo "❌ root can read everything, so this shows nothing" && exit 2; }
work="$(cd "$(mktemp -d)" && pwd -P)"
export MSBUILDDISABLENODEREUSE=1 NUGET_PACKAGES="$work/packages" SharedCompilationId="${SharedCompilationId:-dncheck-locks-$$}"
rnd() { seed=$(((seed * 1103515245 + 12345) & 0x7fffffff)) && n=$(((seed >> 16) % $1)); }
pick() { rnd $# && shift "$n" && one="$1"; }
is() { rnd "$1" && [ "$n" -eq 0 ]; }

# Every file that is played with, and what it can say. Two of each kind, of equal length, so that only the content tells.
say() { # <file> <0|1>
  local no=one code=CS8609 value='= 1'
  [ "$2" = 0 ] || { no=two code=CS8602 value='= x'; }
  case "$1" in
  *team.props | *far.props | *near.props) echo "<Project><PropertyGroup><WarningsAsErrors>\$(WarningsAsErrors);$code</WarningsAsErrors></PropertyGroup></Project>" ;;
  *.editorconfig) printf '[*.cs]\ndotnet_diagnostic.CS%s.severity = error\n' "${code#CS}" ;;
  *b.rsp) echo "-p:TreatWarningsAs$([ "$2" = 0 ] && echo Mirror || echo Errors)=true" ;;
  *level.txt) echo "$code" ;;
  *Calc.cs) printf 'namespace Lib;\n\npublic static class Calc\n{\n    private const int Count %s;\n\n    public static int One() { string? s = Environment.GetEnvironmentVariable("x"); return s.Length + Count; }\n}\n' "$value" ;;
  *Extra.cs) if [ "$2" = 0 ]; then printf 'namespace Lib.sub;\n\n// ternal class Zed;\n'; else printf 'namespace Lib.sub;\n\ninternal class Zed ;\n'; fi ;;
  *) echo "text $no" ;;
  esac
}
files=(repo/near.props repo/.editorconfig repo/cfg/far.props out/b.rsp repo/src/Lib/level.txt repo/src/Lib/Calc.cs repo/src/Lib/sub/Extra.cs repo/src/Lib/sub/note.txt packages/team/team.props)
folders=(repo/cfg repo/src/Lib/sub packages/team)

mkdir -p "$work"/{repo/{cfg,src/{Lib/sub,App}},out,packages/team,away} && cd "$work/repo" || exit 2
settings
project src/App/App.csproj '<OutputType>Exe</OutputType>' '<ProjectReference Include="../Lib/Lib.csproj" />'
echo 'Console.WriteLine(Lib.Calc.One());' >src/App/Program.cs
import() { echo "<Import Project=\"$1\" Condition=\"Exists('$1')\" />"; }
# shellcheck disable=SC2016 # MSBuild reads the variables
echo "<Project Sdk=\"Microsoft.NET.Sdk\">$(import ../../near.props)$(import ../../cfg/far.props)$(import "$work/packages/team/team.props")<PropertyGroup Condition=\"Exists('level.txt')\">"'<WarningsAsErrors>$(WarningsAsErrors);$([System.IO.File]::ReadAllText(`$(MSBuildProjectDirectory)/level.txt`).Trim())</WarningsAsErrors></PropertyGroup></Project>' >src/Lib/Lib.csproj
solution all src/App/App.csproj src/Lib/Lib.csproj
echo "@$work/out/a.rsp" >Directory.Build.rsp && echo "@$work/out/b.rsp" >../out/a.rsp
cd "$work" || exit 2
for f in "${files[@]}"; do say "$f" 0 >"$f"; done

put() { # <file> <0|1>: with the date it had, or a new one
  local to="$1"
  mkdir -p "$(dirname "$to")" 2>/dev/null
  [ ! -d "$to" ] || rm -rf "${to:?}"
  if is 2 && [ -f "$to" ]; then touch -r "$to" "$work/date" 2>/dev/null; else touch "$work/date"; fi
  say "$1" "$2" >"$to" 2>/dev/null && touch -r "$work/date" "$to"
}
free() { chmod -R u+rwX repo out packages away 2>/dev/null; }
value() { n=0 && [ -n "$still" ] || { rnd 4 && [ "$n" -eq 0 ] || n=1; }; }
change() { pick "${files[@]}" && file="$one" && value && put "$file" "$n" && file+=" says $n"; }
remove() { pick "${files[@]}" && file="$one" && rm -rf "${file:?}"; }
# In place of the file: a link to one elsewhere, by a relative path or a full one, in one step or by another link.
link() {
  pick "${files[@]}" && file="$one" && value && local value="$n" name to
  name="$(basename "$file")" && rnd 9 && to="away/$n" && mkdir -p "$to/real" "$to/view" "$(dirname "$file")" && say "$file" "$value" >"$to/real/$name"
  rm -rf "${file:?}"
  pick full relative chain nowhere circle && case "$one" in
  full) ln -s "$work/$to/real/$name" "$file" ;;
  relative) ln -s "$(realpath --relative-to "$(dirname "$file")" "$to/real/$name")" "$file" ;;
  chain) ln -sfn "../real/$name" "$to/view/$name" && ln -s "$work/$to/view/$name" "$file" ;;
  nowhere) ln -s "$work/away/none/$name" "$file" ;;
  circle) ln -s "$name" "$file" ;;
  esac && file+=" -> $one $to says $value"
}
# In place of the folder: a link to one elsewhere in which every file is a relative link again.
link_folder() {
  pick "${folders[@]}" && file="$one" && rnd 9 && local to="away/$n" f
  rm -rf "${to:?}" && mkdir -p "$to/real" "$to/view"
  for f in "${files[@]}"; do
    [ "$(dirname "$f")" = "$file" ] || continue
    value && say "$f" "$n" >"$to/real/$(basename "$f")" && ln -s "../real/$(basename "$f")" "$to/view/$(basename "$f")"
  done
  [ -L "$file" ] || chmod -R u+rwx "$file" 2>/dev/null
  rm -rf "${file:?}" && mkdir -p "$(dirname "$file")" && ln -s "$work/$to/view" "$file" && file+=" -> $to/view"
}
# What a link leads to changes, and the link does not.
behind() {
  local f
  f="$(find away -type f 2>/dev/null | sort)" && [ -n "$f" ] || return 0
  mapfile -t f <<<"$f"
  pick "${f[@]}" && file="$one" && value && say "$file" "$n" >"$file" 2>/dev/null
  file+=" says $n"
}
lock() {
  pick "${files[@]}" "${folders[@]}" && file="$one" && pick 000 311 444 && [ -e "$file" ] && [ ! -L "$file" ] && chmod "$one" "$file"
  file+=" $one"
}
no_file() {
  pick "${files[@]}" && file="$one" && case "$file" in *note.txt) rm -rf "${file:?}" && mkdir -p "$(dirname "$file")" && mkfifo "$file" ;; *) rm -rf "${file:?}" && mkdir -p "$file" ;; esac
  file+=" is no file"
}
# The facts themselves, as a full disk or a crash leaves them.
facts() {
  local f
  f="$(find repo -type f -name '*.dncheck*' 2>/dev/null | LC_ALL=C sort)" && [ -n "$f" ] || return 0
  mapfile -t f <<<"$f"
  pick "${f[@]}" && file="$one" && local at="$one"
  pick gone empty half line && case "$one" in
  gone) rm "$at" ;; empty) : >"$at" ;; half) head -c $(($(wc -c <"$at") / 2)) "$at" >"$work/half" && cat "$work/half" >"$at" ;;
  line) rnd "$(($(wc -l <"$at") + 1))" && sed "$((n + 1))d" "$at" >"$work/half" 2>/dev/null && cat "$work/half" >"$at" ;;
  esac && file+=" $one"
}
answer() { # <file>
  local code=0
  (cd repo && timeout 200 "${dncheck[@]}" "all.$sln" -c Release) >"$1.raw" 2>&1 || code=$?
  { echo "exit $code" && if [ $code -eq 3 ]; then sed -n '/error /{ s/ \[[^]]*\]$//; p; }' "$1.raw"; else grep -v '^⏳\|: warning ' "$1.raw"; fi | LC_ALL=C sort -u; } >"$1"
}
# The same repository without anything built, and then what was built is back as it was.
from_nothing() {
  local p
  for p in App Lib; do for d in obj bin; do [ ! -e "repo/src/$p/$d" ] || mv "repo/src/$p/$d" "built.$p.$d"; done; done
  answer "$1"
  for p in App Lib; do for d in obj bin; do rm -rf "repo/src/$p/$d" && { [ ! -e "built.$p.$d" ] || mv "built.$p.$d" "repo/src/$p/$d"; }; done; done
}

# Everything as it was at the start.
heal() {
  free
  rm -rf repo/cfg repo/src/Lib/sub packages/team away/* && for f in "${files[@]}"; do rm -rf "${f:?}" && mkdir -p "$(dirname "$f")" && say "$f" 0 >"$f"; done
}
play() { for _ in $(seq "$1"); do pick "${@:2}" && action="$one" file="" && "$action" && did+="$action $file; "; done; }

wrong=0 other=0 codes="" remembered=0
for step in $(seq "$steps"); do
  did="" still=yes
  if [ $((step % 3)) -eq 1 ]; then heal && did="heal; "; fi
  rnd 3 && play "$n" link link_folder link_folder lock no_file
  answer start && if [ "$(head -n 1 start)" = 'exit 0' ]; then remembered=$((remembered + 1)); fi
  did+="REMEMBERED $(head -n 1 start); " still="" && rnd 2 && play $((n + 1)) change change remove link link_folder behind behind behind lock facts
  from_nothing without && answer with
  codes+="$(head -n 1 without)"$'\n' && same=yes
  if ! cmp -s with without; then
    if [ "$(head -n 1 with)" = 'exit 0' ]; then same="WRONG CLEAN" wrong=$((wrong + 1)); else same="another answer" other=$((other + 1)); fi
    echo "$step ❌ $same: $did" && diff without with | cut -c1-200 | head -n 6
    [ -z "${KEEP:-}" ] || { mkdir -p "$KEEP/$step" && cp -RP repo out packages away with.raw without.raw "$KEEP/$step/" 2>/dev/null; }
  elif [ -n "${LOUD:-}" ]; then echo "$step ✅ $(head -n 1 without): $did"; fi
done
free && cd / && rm -rf "${work:?}"
echo "$steps steps, $remembered of them began with a clean answer, $(sort <<<"$codes" | grep . | uniq -c | tr -s ' \n' ' ')"
[ $((wrong + other)) -eq 0 ] || { echo "❌ dncheck: $wrong wrong clean, $other other answer(s)" && exit 1; }
echo "✅ dncheck: every step got the answer of a run that starts from nothing"
