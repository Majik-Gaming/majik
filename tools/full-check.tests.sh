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

# Exercise the guard selection without starting a testhost in a light slot. The
# stand-in records each run, and can report a failure of a test in its filter.
guard_tools=$work/guard-tools
mkdir -p "$guard_tools"
cp "$root/tools/full-check.sh" "$guard_tools/"
cat >"$guard_tools/test-slot.sh" <<'STUB'
#!/usr/bin/env bash
[[ $1 == -- ]] || exit 2
shift
exec "$@"
STUB
cat >"$work/bin/dotnet" <<'STUB'
#!/usr/bin/env bash
set -eu
case $1 in
    build)
        [[ $2 == --nologo && $3 == -v && $4 == quiet && $5 == */*.csproj ]] || exit 2
        shift 5
        [[ $# == 0 || "$*" == '--no-dependencies --no-incremental -p:MajikFullBuild=true' ]] || exit 2
        ;;
    test)
        [[ $# == 8 && $2 == Majik.Core.Api.Tests/Majik.Core.Api.Tests.csproj &&
           $3 == --no-build && $4 == --nologo && $5 == --filter &&
           $7 == -- && $8 == RunConfiguration.TreatNoTestsAsError=true &&
           $MAJIK_UPDATE_CATALOG == 0 && -z $MAJIK_CATALOG_EVIDENCE ]] || exit 2
        printf '%s\n' "$6" >>"$GUARD_CALLS"
        if [[ $GUARD_FAILURE == no-match ]]; then
            echo 'No test matches the given testcase filter'
            exit 1
        fi
        if [[ -n $GUARD_FAILURE && "|$6|" == *"|$GUARD_FAILURE|"* ]]; then
            echo "Failed $GUARD_FAILURE"
            exit 1
        fi
        ;;
    *) exit 2 ;;
esac
STUB
chmod +x "$guard_tools/test-slot.sh" "$work/bin/dotnet"

guard_run() { # <filter clause that fails, or no-match> (optional)
    : >"$work/guard-calls"
    run env PATH="$work/bin:$PATH" GUARD_CALLS="$work/guard-calls" GUARD_FAILURE="${1-}" \
        MAJIK_UPDATE_CATALOG=1 MAJIK_CATALOG_EVIDENCE="$work/evidence" "$guard_tools/full-check.sh"
}

tables='FullyQualifiedName=Majik.Core.Api.Tests.WholeCards.WholeCardGuardTests.NoNewPerCardTableOfLinesAFamilyReads'
traits='FullyQualifiedName=Majik.Core.Api.Tests.GuardTraitTests.EveryGuardClass_CarriesTheGuardTrait'
sagas='FullyQualifiedName=Majik.Core.Api.Tests.DeckCardBehaviour.SagaEntryRouteGuardTests.EveryPlayableRouteThatReachesANoncreatureEnchantmentIsProved'
stars='FullyQualifiedName=Majik.Core.Api.Tests.DeckCardBehaviour.CharacteristicDefiningPowerToughnessInAGameTests.TheTable_IsEveryImplementedCardWithAStarInItsPrintedSize'
counted='FullyQualifiedName=Majik.Core.Api.Tests.DeckCardBehaviour.CountedAmountsInAGameTests.TheGamesPlayEveryCardTheFamiliesClaim'
catalog='FullyQualifiedName=Majik.Core.Api.Tests.Catalog.CatalogFactGuardTests.TheCatalog_IsCurrent'
mutants='FullyQualifiedName=Majik.Core.Api.Tests.Families.FamilyMutantCountTests.EveryFamily_GeneratesAtLeastTheMutantsItDid_AndMutatesEveryField'
taps='FullyQualifiedName=Majik.Core.Api.Tests.TapCostClassGuardTests.EveryImplementedCardWithATapCostIsListed'
pips='FullyQualifiedName=Majik.Core.Api.Tests.OnePipRuleGuardTests.NoAffordabilityBound_ReadsTheManaValue'
mkdir -p Majik.Core Majik.Core.Api.Tests
echo "$project" >Majik.Core/Majik.Core.csproj
echo "$project" >Majik.Core.Api.Tests/Majik.Core.Api.Tests.csproj
git add -A
git -c user.name=test -c user.email=test@example.invalid commit -q -m guards
git update-ref refs/remotes/origin/main HEAD
echo '// changed' >>Lib/Value.cs
check "a change outside the engine passes" 0 "$(guard_run)"
check "and runs no quick guards" "" "$(cat "$work/guard-calls")"
git checkout -q -- Lib/Value.cs

mkdir -p Majik.Core/CardData/Records
echo 'card' >Majik.Core/CardData/Records/card.tsv
check "a card record can fail the Saga routes guard" 1 "$(guard_run "$sagas")"
check "the record checks the card and family lists in one run" "$tables|$sagas|$stars|$taps|$counted|$catalog|$mutants" "$(cat "$work/guard-calls")"
check "a card record can fail the characteristic size list" 1 "$(guard_run "$stars")"
check "a card record can fail the counted-size list" 1 "$(guard_run "$counted")"
check "a card record can fail the tap cost list" 1 "$(guard_run "$taps")"
check "an empty test selection fails" 1 "$(guard_run no-match)"
rm Majik.Core/CardData/Records/card.tsv

echo '// new test' >Majik.Core.Api.Tests/NewGuardTests.cs
check "a new Api test can fail the guard trait check" 1 "$(guard_run "$traits")"
check "the Api test checks per-card tables and guard traits in one run" "$tables|$traits" "$(cat "$work/guard-calls")"
rm Majik.Core.Api.Tests/NewGuardTests.cs

mkdir -p Majik.Core/CardData/Catalog/Facts Majik.Core.Api.Tests/Families
echo 'fact' >Majik.Core/CardData/Catalog/Facts/family-card.tsv
check "a catalog fact can fail the current catalog check" 1 "$(guard_run "$catalog")"
check "a catalog fact adds only its own quick guard" "$tables|$catalog" "$(cat "$work/guard-calls")"
rm Majik.Core/CardData/Catalog/Facts/family-card.tsv

echo 'mutants' >Majik.Core.Api.Tests/Families/mutant-counts.tsv
check "a mutant floor row can fail the family count guard" 1 "$(guard_run "$mutants")"
check "a mutant floor row adds only its own quick guard" "$tables|$mutants" "$(cat "$work/guard-calls")"
rm Majik.Core.Api.Tests/Families/mutant-counts.tsv

# A card definition or a proof list decides which cards are admitted, as a record does.
mkdir -p Majik.Core/CardData/Cards
for data in Cards/card.json three-seat-proofs.tsv; do
    echo 'card' >"Majik.Core/CardData/$data"
    check "a change to CardData/$data can fail the characteristic size list" 1 "$(guard_run "$stars")"
    rm "Majik.Core/CardData/$data"
done

# The families' node types are definitions, whose fields the mutant count walks.
mkdir -p Majik.Core/Definitions
echo '// node' >Majik.Core/Definitions/Node.cs
check "a definition node change can fail the family count guard" 1 "$(guard_run "$mutants")"
rm Majik.Core/Definitions/Node.cs

# The mana value list reads the payment code and the bot, outside the engine too.
for path in Majik.Core/Players/pay.cs Majik.Bot/pick.cs; do
    mkdir -p "${path%/*}"
    echo '// reads' >"$path"
    check "a change to $path can fail the mana value read list" 1 "$(guard_run "$pips")"
    rm "$path"
done
mkdir -p Majik.Bot
echo '// reads' >Majik.Bot/pick.cs
check "a bot file passes" 0 "$(guard_run)"
check "and runs only the mana value read list" "$pips" "$(cat "$work/guard-calls")"
rm Majik.Bot/pick.cs

# The filter fails only when it matches nothing: a renamed guard would drop out of it
# without a word. So every name the script can run is a test these sources declare.
undeclared() { # <filter>: the names in it that the Api test sources do not declare
    local name method class space file found
    tr '|' '\n' <<<"$1" | while read -r name; do
        name=${name#FullyQualifiedName=}
        method=${name##*.}
        class=${name%.*}
        space=${class%.*}
        class=${class##*.}
        found=
        while IFS= read -r file; do
            if grep -qE "^namespace ${space//./\\.}([^A-Za-z0-9_.]|$)" "$root/$file" &&
                grep -qE "(void|Task) ${method}\(" "$root/$file"; then
                found=yes
            fi
        done < <(git -C "$root" grep --untracked -lE "class ${class}([^A-Za-z0-9_]|$)" -- 'Majik.Core.Api.Tests/*.cs')
        [[ $found ]] || echo "$name"
    done
}
echo 'card' >Majik.Core/CardData/Records/card.tsv
echo '// new test' >Majik.Core.Api.Tests/NewGuardTests.cs
echo '// reads' >Majik.Bot/pick.cs
guard_run >/dev/null
all=$(cat "$work/guard-calls")
check "a record, a test and a bot change select every guard" "$tables|$traits|$sagas|$stars|$taps|$counted|$catalog|$mutants|$pips" "$all"
# A guard added to the script and not selected above would be checked by nothing.
check "and no guard the script names is left out of that" \
    "$(grep -cE '^ +(add_guard |guards\+=\()[A-Za-z]' "$root/tools/full-check.sh")" "$(tr '|' '\n' <<<"$all" | grep -c .)"
check "the sources declare every guard the script runs" "" "$(undeclared "$all")"
renamed=Majik.Core.Api.Tests.GuardTraitTests.Renamed
check "a renamed guard method is named" "$renamed" "$(undeclared "FullyQualifiedName=$renamed")"
moved=Majik.Core.Api.Tests.Moved.GuardTraitTests.EveryGuardClass_CarriesTheGuardTrait
check "a guard of another namespace is named" "$moved" "$(undeclared "FullyQualifiedName=$moved")"
rm Majik.Core/CardData/Records/card.tsv Majik.Core.Api.Tests/NewGuardTests.cs Majik.Bot/pick.cs

if ((failures)); then
    echo "full-check tests: $failures failed"
    exit 1
fi
echo "full-check tests: all passed"
