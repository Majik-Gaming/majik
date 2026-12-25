#!/usr/bin/env bash
# Tests tools/full-check.sh and the local-build condition of Directory.Build.props
# against a throwaway repository with two small projects.
set -euo pipefail

root=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
# The full check builds through the slot wrapper: its own slot folder, not the machine's.
export MAJIK_TEST_SLOT_DIR="$(cygpath -w "$work/slots" 2>/dev/null || echo "$work/slots")"

# Every case starts as a local machine, whatever runs this.
unset GITHUB_ACTIONS ContinuousIntegrationBuild MajikFullBuild BannedApiReport EntryBaselineReport

failures=0
check() { # <what> <expected> <actual>
    if [[ $2 == "$3" ]]; then
        echo "ok: $1"
    else
        echo "FAIL: $1 (expected $2, got $3)"
        failures=$((failures + 1))
    fi
}

property() { # <name> [<msbuild args>...]
    local name=$1
    shift
    dotnet msbuild "$root/Majik.Core/Majik.Core.csproj" -getProperty:"$name" "$@" | tr -d '\r'
}

check "a local build skips analyzers" false "$(property RunAnalyzersDuringBuild)"
check "a local build skips code style" false "$(property EnforceCodeStyleInBuild)"
for on in GITHUB_ACTIONS ContinuousIntegrationBuild MajikFullBuild BannedApiReport EntryBaselineReport; do
    check "$on keeps analyzers on" "" "$(property RunAnalyzersDuringBuild -p:$on=true)"
    check "$on keeps code style on" true "$(property EnforceCodeStyleInBuild -p:$on=true)"
done
check "the GITHUB_ACTIONS variable of a runner keeps analyzers on" "" "$(GITHUB_ACTIONS=true property RunAnalyzersDuringBuild)"

repo=$work/repo
mkdir -p "$repo/Lib" "$repo/App"
cp "$root/Directory.Build.props" "$root/global.json" "$repo/"
cd "$repo"
project='<Project Sdk="Microsoft.NET.Sdk"></Project>'
echo "$project" >Lib/Lib.csproj
echo 'namespace Lib; public static class Value { public static int One => 1; }' >Lib/Value.cs
echo '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><ProjectReference Include="../Lib/Lib.csproj" /></ItemGroup></Project>' >App/App.csproj
echo 'namespace App; public static class Use { public static int Two => Lib.Value.One + 1; }' >App/Use.cs
printf 'bin/\nobj/\n' >.gitignore
# A project further down, with a file App compiles too.
mkdir -p scripts/gen
echo "$project" >scripts/gen/gen.csproj
echo 'namespace Gen; public static class Shared { public static int Three => 3; }' >scripts/gen/Shared.cs
sed -i 's#</ItemGroup>#<Compile Include="../scripts/gen/Shared.cs" /></ItemGroup>#' App/App.csproj
git init -q
git config core.autocrlf false
git add -A
git -c user.name=test -c user.email=test@example.invalid commit -q -m base
git update-ref refs/remotes/origin/main HEAD

analyzed() { sed -n 's/^full-check: \(.*\) with analyzers.*/\1/p' "$work/out" | tr -d '\r' | paste -sd, -; }

run() { # <command...>: its exit status, output in $work/out
    local status=0
    "$@" >"$work/out" 2>&1 || status=$?
    echo $status
}

check "with no change there is nothing to check" 0 "$(run "$root/tools/full-check.sh")"

# CA2200, an analyzer error: rethrowing a caught exception loses its stack.
cat >App/Planted.cs <<'PLANT'
namespace App;

public static class Planted
{
    public static void Run()
    {
        try { _ = Use.Two; }
        catch (System.Exception e) { throw e; }
    }
}
PLANT

check "a local build does not run the analyzer" 0 "$(run dotnet build App/App.csproj --nologo -v quiet)"
check "the full check fails on the planted error" 1 "$(run "$root/tools/full-check.sh")"
check "and names it" yes "$(grep -q CA2200 "$work/out" && echo yes || echo no)"
check "a CI build fails on it too" 1 "$(run env GITHUB_ACTIONS=true dotnet build App/App.csproj --nologo -v quiet)"

# A compiler warning is still an error in a local build.
echo 'namespace App; public static class Unused { public static void Run() { int x = 0; } }' >App/Unused.cs
rm App/Planted.cs
check "a compiler warning fails a local build" 1 "$(run dotnet build App/App.csproj --nologo -v quiet)"
rm App/Unused.cs

echo '// changed' >>Lib/Value.cs
check "a clean change passes" 0 "$(run "$root/tools/full-check.sh")"
check "only the changed project is analyzed" Lib "$(analyzed)"
git checkout -q -- Lib/Value.cs

echo '// changed' >>scripts/gen/Shared.cs
check "a change to a shared file passes" 0 "$(run "$root/tools/full-check.sh")"
check "both projects that compile it are analyzed" App,scripts/gen "$(analyzed)"

git checkout -q -- scripts/gen/Shared.cs

# A link written with backslashes, through a folder starting with E: in a pattern
# the "\E" ends git's quoting of a fixed string.
mkdir -p scripts/gen/Effects
echo 'namespace Gen; public static class Linked { public static int Four => 4; }' >scripts/gen/Effects/Linked.cs
sed -i 's#</ItemGroup>#<Compile Include="..\\scripts\\gen\\Effects\\Linked.cs" /></ItemGroup>#' App/App.csproj
git add -A
git -c user.name=test -c user.email=test@example.invalid commit -q -m linked
git update-ref refs/remotes/origin/main HEAD
echo '// changed' >>scripts/gen/Effects/Linked.cs
check "a change to a file linked with backslashes passes" 0 "$(run "$root/tools/full-check.sh")"
check "the project that links it is analyzed too" App,scripts/gen "$(analyzed)"

# A git that fails is no "nothing found": the check stops.
mkdir -p "$work/bin"
cat >"$work/bin/git" <<'STUB'
#!/usr/bin/env bash
[[ $1 != "${FAIL_GIT-}" ]] || { echo "fatal: planted failure of git $1" >&2; exit 128; }
PATH=${PATH#*:} exec git "$@"
STUB
chmod +x "$work/bin/git"
for command in grep diff ls-files; do
    check "a failed git $command stops the check" 2 "$(run env PATH="$work/bin:$PATH" FAIL_GIT=$command "$root/tools/full-check.sh")"
    check "and it does not say passed" no "$(grep -qE 'passed|nothing to check' "$work/out" && echo yes || echo no)"
done

# A change under the engine also builds the Api tests and runs their [OwnCardRows]
# guard. The stand-in project has no tests: what is checked is when the step runs.
tables_step() { grep -qF 'full-check: per-card tables' "$work/out" && echo yes || echo no; }
mkdir -p Majik.Core Majik.Core.Api.Tests
echo "$project" >Majik.Core.Api.Tests/Majik.Core.Api.Tests.csproj
git add -A
git -c user.name=test -c user.email=test@example.invalid commit -q -m tables
git update-ref refs/remotes/origin/main HEAD
echo '// changed' >>Lib/Value.cs
check "a change outside the engine passes" 0 "$(run "$root/tools/full-check.sh")"
check "and skips the per-card tables" no "$(tables_step)"
git checkout -q -- Lib/Value.cs
# A card record alone: no project code differs, and the tables still can.
echo 'card' >Majik.Core/records.tsv
check "a card record change passes" 0 "$(run "$root/tools/full-check.sh")"
check "and checks the per-card tables" yes "$(tables_step)"

if ((failures)); then
    echo "full-check tests: $failures failed"
    exit 1
fi
echo "full-check tests: all passed"
