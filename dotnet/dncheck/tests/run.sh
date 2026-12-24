#!/usr/bin/env bash
# run.sh <command that starts dncheck>: compare its answer on the planted fixture with expected.txt
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
# Through a link, as on macOS, where the temporary folder itself is one: paths must still match.
real="$(mktemp -d)"
work="$real.link"
ln -s "$real" "$work"
XDG_CACHE_HOME="$(mktemp -d)"
export XDG_CACHE_HOME
set -- "$@" --memory
TestFramework="net$(dotnet --version | cut -d. -f1-2)"
export TestFramework
cp -R "$here/fixture/." "$work"
chmod -R u+w "$work"

check() {
  code=0
  "$@" >"$work.out" 2>&1 || code=$?
}

check "$@" "$work" --no-build
[ "$code" -eq 2 ] || { echo "❌ an unbuilt tree must be refused, got exit $code" && cat "$work.out" && exit 1; }

check "$@" "$work/fixture.sln"
[ "$code" -eq 1 ] || { echo "❌ planted problems must fail, got exit $code" && head -c 4000 "$work.out" && grep -rhE '^(own=|project=|watch)' "$XDG_CACHE_HOME" --include='*.project' --include='*.log' | sort -u | head -40 && exit 1; }
grep '^[A-Za-z]*/.*: \[' "$work.out" | tr -d '\r' | LC_ALL=C sort >"$work.found" || true
# A line that ends in "# SDK 9 10" is for those versions only.
awk -v sdk="$(dotnet --version | cut -d. -f1)" '!/ # SDK / || index($0 " ", " " sdk " ") { sub(/ # SDK .*/, ""); print }' "$here/expected.txt" >"$work.expected"
diff -u "$work.expected" "$work.found" || { echo "❌ findings differ from expected.txt" && exit 1; }

cp "$work.out" "$work.first"
check "$@" "$work/fixture.sln"
grep "^[A-Za-z]*/.*: \\[\|issue(s)" "$work.first" >"$work.a"
grep "^[A-Za-z]*/.*: \\[\|issue(s)" "$work.out" >"$work.b"
{ [ "$code" -eq 1 ] && cmp -s "$work.a" "$work.b"; } || { echo "❌ an unchanged tree must get the same answer again" && exit 1; }

# An edit recompiles only what it touched. Each step must still be seen.
sleep 1
sed "s/public static class S16SelfOnly/public static class S99Edited { public static int S99() => 1; }\n\npublic static class S16SelfOnly/" "$work/Lib/Dead.cs" >"$work.edit"
cat "$work.edit" >"$work/Lib/Dead.cs"
check "$@" "$work/fixture.sln"
grep -q "UnusedType.Global: Type .S99Edited. is never used" "$work.out" || { echo "❌ an edit was missed" && cat "$work.out" && exit 1; }

echo "not C#" >>"$work/Lib/Dead.cs"
check "$@" "$work/fixture.sln"
{ [ "$code" -eq 3 ] && grep -q "The build failed" "$work.out"; } || { echo "❌ broken code must fail" && cat "$work.out" && exit 1; }
cat "$work.edit" >"$work/Lib/Dead.cs"

echo "public class S98Added;" >"$work/Lib/Added.cs"
check "$@" "$work/fixture.sln"
grep -q "Lib/Added.cs:1: .*S98Added" "$work.out" || { echo "❌ an added file was missed" && cat "$work.out" && exit 1; }

sleep 1
echo '// changed' >>"$work/Lib/Dead.cs"
check "$@" "$work" --no-build
[ "$code" -eq 2 ] || { echo "❌ an outdated build must be refused, got exit $code" && cat "$work.out" && exit 1; }

echo "✅ dncheck: $(wc -l <"$work.expected" | tr -d ' ') findings, exactly the planted ones; healthy code left alone, old builds refused"
