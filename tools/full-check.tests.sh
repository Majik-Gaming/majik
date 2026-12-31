#!/usr/bin/env bash
# Tests tools/full-check.sh and the local-build condition of Directory.Build.props
# against a throwaway repository with two small projects.
set -euo pipefail

root=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
# The tiny fixture builds use the wrapper's isolated slots. The guard stand-in
# below does not start a testhost, so the suite itself uses a light slot.
export MAJIK_TEST_SLOT_DIR="$(cygpath -w "$work/slots" 2>/dev/null || echo "$work/slots")"
# Every case starts as a local machine, whatever runs this.
unset GITHUB_ACTIONS ContinuousIntegrationBuild MajikFullBuild MajikSkipAnalyzers BannedApiReport EntryBaselineReport
unset RunAnalyzers RunAnalyzersDuringBuild SkipCompilerExecution MAJIK_FOCUS_PROJECT MAJIK_FOCUS_KEY

failures=0
check() { # <what> <expected> <actual>
    if [[ $2 == "$3" ]]; then
        echo "ok: $1"
    else
        echo "FAIL: $1 (expected $2, got $3)"
        [[ ! -f $work/out ]] || tail -15 "$work/out"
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
cp "$root/Directory.Build.props" "$root/Directory.Build.targets" "$root/global.json" "$repo/"
cd "$repo"
project='<Project Sdk="Microsoft.NET.Sdk"></Project>'
echo "$project" >Lib/Lib.csproj
echo 'namespace Lib; public static class Value { public static int One => 1; }' >Lib/Value.cs
echo 'namespace Lib; public static class Removed { }' >Lib/Removed.cs
echo '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><ProjectReference Include="../Lib/Lib.csproj" /></ItemGroup></Project>' >App/App.csproj
echo 'namespace App; public static class Use { public static int Two => Lib.Value.One + 1; }' >App/Use.cs
printf 'bin/\nobj/\n' >.gitignore
dotnet new sln --format sln --name Fixture >/dev/null
dotnet sln Fixture.sln add Lib App >/dev/null
sed -i '/^<\/Project>/i\  <PropertyGroup><TargetsTriggeredByCompilation>CountFixtureCompile</TargetsTriggeredByCompilation></PropertyGroup>\n  <Target Name="CountFixtureCompile"><WriteLinesToFile File="$(BaseIntermediateOutputPath)compile-count" Lines="$(MSBuildProjectName)" /></Target>' Directory.Build.targets
mkdir Majik.Core.Analyzers
cat >Majik.Core.Analyzers/Majik.Core.Analyzers.csproj <<'PROJECT'
<Project Sdk="Microsoft.NET.Sdk">
  <ItemGroup>
    <Reference Include="Microsoft.CodeAnalysis" HintPath="$(MSBuildToolsPath)/Roslyn/bincore/Microsoft.CodeAnalysis.dll" Private="false" />
  </ItemGroup>
</Project>
PROJECT
cat >Majik.Core.Analyzers/BaselineAnalyzer.cs <<'ANALYZER'
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class BaselineAnalyzer : DiagnosticAnalyzer
{
    private static readonly DiagnosticDescriptor Rule =
        new("FIX001", "Fixture baseline", "Fixture baseline rejects this compile", "Fixture", DiagnosticSeverity.Error, true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Rule];

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterCompilationAction(analysis =>
        {
            foreach (var file in analysis.Options.AdditionalFiles)
                if (file.GetText(analysis.CancellationToken)?.ToString().Trim() == "reject")
                    analysis.ReportDiagnostic(Diagnostic.Create(Rule, Location.None));
        });
    }
}
ANALYZER
echo allow >Lib/BannedApiFixture.tsv
sed -i 's#</Project>#<ItemGroup><AdditionalFiles Include="BannedApiFixture.tsv" /><ProjectReference Include="../Majik.Core.Analyzers/Majik.Core.Analyzers.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" /></ItemGroup></Project>#' Lib/Lib.csproj
dotnet sln Fixture.sln add Majik.Core.Analyzers >/dev/null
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

analyzed() {
    sed -n 's/^full-check: \(.*\) with analyzers.*/\1/p' "$work/out" |
        sed 's/^analyzers, props or solution changed: //' | tr -d '\r' | paste -sd, -
}

run() { # <command...>: its exit status, output in $work/out
    local status=0
    "$@" >"$work/out" 2>&1 || status=$?
    echo $status
}

# Count the build slot requests without replacing the actual build or analysis.
trace_tools=$work/trace-tools
mkdir -p "$trace_tools"
cp "$root/tools/full-check.sh" "$trace_tools/"
cat >"$trace_tools/test-slot.sh" <<'TRACE'
#!/usr/bin/env bash
[[ $2 == dotnet && $3 == build ]] && printf '%s\n' "$*" >>"$TRACE_BUILDS"
exec "$REAL_SLOT" "$@"
TRACE
chmod +x "$trace_tools/test-slot.sh"
export TRACE_BUILDS=$work/builds REAL_SLOT=$root/tools/test-slot.sh
local_build() { "$REAL_SLOT" -- dotnet build "$@" --nologo -v quiet; }
trace_run() {
    : >"$TRACE_BUILDS"
    run "$trace_tools/full-check.sh"
}

check "with no change there is nothing to check" 0 "$(run "$root/tools/full-check.sh")"

# The compiler's error log option splits at a comma or a semicolon.
# Copied: Git Bash rewrites a semicolon in a path it passes to git.
cp -r "$repo" "$work/odd, a;b"
cd "$work/odd, a;b"
echo '// changed' >>Lib/Value.cs
check "a checkout path with a comma and a semicolon is checked" 0 "$(run "$root/tools/full-check.sh")"
cd "$repo"
rm -rf "$work/odd, a;b"

# Change the reference's API and its consumer, add a file and remove one from
# the clean fixture. The consumer cannot compile against the previous API.
sed -i 's/One/NewValue/' Lib/Value.cs
sed -i 's/Value.One/Value.NewValue/' App/Use.cs
echo 'namespace Lib; public static class Added { }' >Lib/Added.cs
rm Lib/Removed.cs
check "two dirty roots build successfully" 0 "$(trace_run)"
check "two dirty roots take one build slot" 1 "$(grep -c . "$TRACE_BUILDS")"
check "each dirty root compiles once" Lib,App "$(cat Lib/obj/compile-count App/obj/compile-count | tr -d '\r' | paste -sd, -)"
check "the referenced assembly is copied to the consumer" yes \
    "$(cmp -s Lib/bin/Debug/net10.0/Lib.dll App/bin/Debug/net10.0/Lib.dll && echo yes || echo no)"
git checkout -q -- Lib/Value.cs Lib/Removed.cs App/Use.cs
rm Lib/Added.cs
cp Lib/bin/Debug/net10.0/Lib.dll "$work/stale.dll"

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

check "a local build does not run the analyzer" 0 "$(run local_build App/App.csproj)"
check "the full check fails on the planted error" 1 "$(run "$root/tools/full-check.sh")"
check "and names it" yes "$(grep -q CA2200 "$work/out" && echo yes || echo no)"
check "a CI build fails on it too" 1 "$(GITHUB_ACTIONS=true run local_build App/App.csproj)"

# A compiler warning is still an error in a local build.
echo 'namespace App; public static class Unused { public static void Run() { int x = 0; } }' >App/Unused.cs
rm App/Planted.cs
check "a compiler warning fails the full check" 1 "$(trace_run)"
check "and the compiler names it" yes "$(grep -q CS0219 "$work/out" && echo yes || echo no)"
rm App/Unused.cs

echo '// changed' >>Lib/Value.cs
check "a clean change passes" 0 "$(run "$root/tools/full-check.sh")"
check "only the changed project is analyzed" Lib "$(analyzed)"
cp "$work/stale.dll" App/bin/Debug/net10.0/Lib.dll
touch -t 200001010000 App/bin/Debug/net10.0/Lib.dll
echo '// changed consumer' >>App/Use.cs
check "an App build refreshes a stale copy of its reference" 0 "$(trace_run)"
check "the copied DLL matches the built reference" yes \
    "$(cmp -s Lib/bin/Debug/net10.0/Lib.dll App/bin/Debug/net10.0/Lib.dll && echo yes || echo no)"
git checkout -q -- App/Use.cs
check "disabled analysis cannot satisfy the graph" 1 "$(RunAnalyzers=false trace_run)"
check "the disabled analysis failure is explained" yes "$(grep -q 'requires the compiler and analyzers' "$work/out" && echo yes || echo no)"
check "a compiler skipped by MSBuild cannot satisfy the graph" 1 "$(SkipCompilerExecution=true trace_run)"
check "a project that bypasses the receipt target fails closed" 1 "$(DirectoryBuildTargetsPath=missing.targets trace_run)"
check "the absent receipt is named" yes "$(grep -q 'no analyzed compile receipt for Lib' "$work/out" && echo yes || echo no)"
git checkout -q -- Lib/Value.cs

rm Lib/Removed.cs
check "a deletion alone selects its project" 0 "$(trace_run)"
check "the project with the deleted file is analyzed" Lib "$(analyzed)"
git checkout -q -- Lib/Removed.cs

echo reject >Lib/BannedApiFixture.tsv
check "a baseline-only edit runs the custom analyzer" 1 "$(trace_run)"
check "the baseline edit reports the custom diagnostic" yes "$(grep -q FIX001 "$work/out" && echo yes || echo no)"
git checkout -q -- Lib/BannedApiFixture.tsv
sed -i 's/== "reject"/== "allow"/' Majik.Core.Analyzers/BaselineAnalyzer.cs
check "an analyzer edit is used in the whole solution build" 1 "$(trace_run)"
check "the analyzer edit reports the custom diagnostic" yes "$(grep -q FIX001 "$work/out" && echo yes || echo no)"
git checkout -q -- Majik.Core.Analyzers/BaselineAnalyzer.cs

# .props and editorconfig changes must stay on the solution-wide analyzer route.
printf '\n<!-- configuration changed -->\n' >>Directory.Build.props
check "a props edit checks the whole solution" 0 "$(trace_run)"
check "the props edit names the solution" Fixture.sln "$(analyzed)"
git checkout -q -- Directory.Build.props
printf 'root = true\n\n[*.cs]\ndotnet_diagnostic.CA2200.severity = error\n' >.editorconfig
check "an editorconfig edit checks the whole solution" 0 "$(trace_run)"
check "the editorconfig edit names the solution" Fixture.sln "$(analyzed)"
rm .editorconfig

mkdir -p Extra
echo "$project" >Extra/Extra.csproj
echo 'namespace Extra; public static class Standalone { }' >Extra/Standalone.cs
check "a project outside the solution is checked separately" 0 "$(trace_run)"
check "the standalone project is analyzed" Extra "$(analyzed)"
rm Extra/Extra.csproj Extra/Standalone.cs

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
if [[ $1 == --full ]]; then
    [[ $2 == 'full-check.sh selected guards' && $4 == dotnet && $5 == test ]] || exit 2
    shift 2
else
    [[ $3 == build ]] || exit 2
fi
[[ $1 == -- ]] || exit 2
shift
exec "$@"
STUB
cat >"$work/bin/dotnet" <<'STUB'
#!/usr/bin/env bash
set -eu
case $1 in
    --version) echo 10.0.405 ;;
    build)
        [[ $2 == --nologo && $3 == -v && $4 == quiet ]] || exit 2
        printf '%s\n' "$5" >>"$GUARD_BUILDS"
        if [[ $5 == obj/full-check.*/build.slnf ]]; then
            [[ $6 == -m:1 ]] || exit 2
            printf '%s\n' "$MAJIK_FULL_CHECK_DIR" >"$GUARD_BUILDS.graph"
            IFS='|' read -ra projects <<<"$MAJIK_FULL_CHECK_PROJECTS"
            for project in "${projects[@]}"; do
                [[ ! $project ]] || printf 'compiler receipt\n' >"$MAJIK_FULL_CHECK_DIR/$project.sarif"
            done
            if [[ $MAJIK_FULL_CHECK_GUARD ]]; then
                [[ $MAJIK_FULL_CHECK_GUARD == Majik.Core.Api.Tests/Majik.Core.Api.Tests.csproj ]] || exit 2
                printf 'guard build receipt\n' >"$MAJIK_FULL_CHECK_DIR/guards-built"
            fi
            exit
        fi
        [[ $5 == */*.csproj || $5 == *.sln ]] || exit 2
        [[ $GUARD_FAILURE != "build:$5" ]] || exit 1
        shift 5
        analyzed='--no-incremental -p:MajikFullBuild=true -p:MajikSkipAnalyzers=false -p:RunAnalyzers=true -p:SkipCompilerExecution=false'
        [[ $# == 0 || "$*" == "--no-dependencies $analyzed" || "$*" == "-m:1 $analyzed" ]] || exit 2
        ;;
    test)
        [[ $# == 8 && $2 == Majik.*.Tests/Majik.*.Tests.csproj &&
           $3 == --no-build && $4 == --nologo && $5 == --filter &&
           $7 == -- && $8 == RunConfiguration.TreatNoTestsAsError=true &&
           $MAJIK_UPDATE_CATALOG == 0 && -z $MAJIK_CATALOG_EVIDENCE &&
           $MAJIK_REGEN_OPENAPI == 0 && $MAJIK_RATCHET_BASE == "$(git merge-base origin/main HEAD)" ]] || exit 2
        printf '%s\n' "$6" >>"$GUARD_CALLS"
        # As the wrapper exits after Ctrl+C.
        [[ $GUARD_FAILURE != interrupt ]] || exit 130
        if [[ $GUARD_FAILURE == no-match ]]; then
            echo 'No test matches the given testcase filter'
            exit 1
        fi
        status=0
        IFS='|' read -ra faults <<<"$GUARD_FAILURE"
        for fault in "${faults[@]}"; do
            if [[ "|$6|" == *"|$fault|"* ]]; then
                echo "Failed $fault"
                status=1
            fi
        done
        exit "$status"
        ;;
    *) exit 2 ;;
esac
STUB
chmod +x "$guard_tools/test-slot.sh" "$work/bin/dotnet"

guard_run() { # <filter clause that fails, or no-match> (optional)
    : >"$work/guard-calls"
    : >"$work/guard-builds"
    run env PATH="$work/bin:$PATH" GUARD_CALLS="$work/guard-calls" GUARD_BUILDS="$work/guard-builds" GUARD_FAILURE="${1-}" \
        MAJIK_UPDATE_CATALOG=1 MAJIK_CATALOG_EVIDENCE="$work/evidence" MAJIK_REGEN_OPENAPI=1 "$guard_tools/full-check.sh"
}

tables='FullyQualifiedName=Majik.Core.Api.Tests.WholeCards.WholeCardGuardTests.NoNewPerCardTableOfLinesAFamilyReads'
traits='FullyQualifiedName=Majik.Core.Api.Tests.GuardTraitTests.EveryGuardClass_CarriesTheGuardTrait'
payment='FullyQualifiedName=Majik.Core.Api.Tests.PaymentPreferenceGuardTests.EveryDefinedReaderOfPaymentCompositionReachesThePlanner'
sagas='FullyQualifiedName=Majik.Core.Api.Tests.DeckCardBehaviour.SagaEntryRouteGuardTests.EveryPlayableRouteThatReachesANoncreatureEnchantmentIsProved'
stars='FullyQualifiedName=Majik.Core.Api.Tests.DeckCardBehaviour.CharacteristicDefiningPowerToughnessInAGameTests.TheTable_IsEveryImplementedCardWithAStarInItsPrintedSize'
counted='FullyQualifiedName=Majik.Core.Api.Tests.DeckCardBehaviour.CountedAmountsInAGameTests.TheGamesPlayEveryCardTheFamiliesClaim'
pump='FullyQualifiedName=Majik.Core.Api.Tests.Families.PumpUntilEndOfTurnProofTests.PoolInventoryAndClaims'
catalog='FullyQualifiedName=Majik.Core.Api.Tests.Catalog.CatalogFactGuardTests.TheCatalog_IsCurrent'
mutants='FullyQualifiedName=Majik.Core.Api.Tests.Families.FamilyMutantCountTests.EveryFamily_GeneratesAtLeastTheMutantsItDid_AndMutatesEveryField'
taps='FullyQualifiedName=Majik.Core.Api.Tests.TapCostClassGuardTests.EveryImplementedCardWithATapCostIsListed'
keywords='FullyQualifiedName=Majik.Core.Api.Tests.DeckValidation.UnprovenKeywordsGuardTests.EveryKeywordInEveryRow_HasARealGameTest_OnACardItEnforces'
constructed='FullyQualifiedName=Majik.Core.Api.Tests.DoneRecords.ConstructedLineGuardTests.EveryCompleteRecordHasItsPrintedActivationsInTheNamedDeckBuild'
offers='FullyQualifiedName=Majik.Core.Api.Tests.Families.TriggerOfferGuardTests.EveryOfferHasADistinctValue'
pips='FullyQualifiedName=Majik.Core.Api.Tests.OnePipRuleGuardTests.NoAffordabilityBound_ReadsTheManaValue'
battlefield='FullyQualifiedName=Majik.Core.Api.Tests.BattlefieldPresenceGuardTests.RawBattlefieldReadsOnlyFall'
code_citations='FullyQualifiedName=Majik.Core.Api.Tests.RulesMap.RulesMapGuardTests.EveryCitation_NamesARuleOfThisEdition'
other_citations='FullyQualifiedName=Majik.Core.Api.Tests.RulesMap.RulesMapGuardTests.DocumentationAndData_CiteExistingRules'
citations="$code_citations|$other_citations"
exceptions='FullyQualifiedName=Majik.Core.Tests.ExceptionListTests.EveryRegisteredList_IsSorted_WithOneEntryForEachKey'
seats='FullyQualifiedName=Majik.Core.Tests.Players.Agents.SeatWrapperGuardTests.NoWrapperOfASeat_DropsARole'
snapshot='FullyQualifiedName=Majik.Server.Tests.OpenApiContractDriftTests.EmittedOpenApiDocument_MatchesCommittedSnapshot'
for dir in Majik.Core Majik.Core.Api.Tests Majik.Core.Tests Majik.Server.Tests Majik.DefinitionPack; do
    mkdir -p "$dir"
    echo "$project" >"$dir/$dir.csproj"
    dotnet sln Fixture.sln add "$dir" >/dev/null
done
# Deliberately use an arbitrary path to prove the registry drives selection.
registered=lists/registered.tsv
mkdir -p scripts lists
printf 'exceptions\t%s\t1\t-\n' "$registered" >scripts/generated-tables.tsv
printf 'A\t1\nB\t2\n' >"$registered"
echo '// names IPlayerAgent, and no case changes it' >lists/seat.cs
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
check "the record checks the card and family lists in one run" "$tables|$sagas|$stars|$taps|$counted|$catalog|$mutants|$citations" "$(cat "$work/guard-calls")"
check "a card record can fail the characteristic size list" 1 "$(guard_run "$stars")"
check "a card record can fail the counted-size list" 1 "$(guard_run "$counted")"
check "a card record can fail the tap cost list" 1 "$(guard_run "$taps")"
check "an empty test selection fails" 1 "$(guard_run no-match)"
rm Majik.Core/CardData/Records/card.tsv

echo '// new test' >Majik.Core.Api.Tests/NewGuardTests.cs
check "a test that names no seat leaves out the seat guard" "$tables|$traits|$citations" "$(guard_run >/dev/null && cat "$work/guard-calls")"
echo '// wraps an IPlayerAgent' >Majik.Core.Api.Tests/NewGuardTests.cs
check "a new Api test can fail the guard trait check" 1 "$(guard_run "$traits")"
check "the Api test checks the Api guards before the Core seat guard" "$tables|$traits|$citations"$'\n'"$seats" "$(cat "$work/guard-calls")"
check "the Api guards reuse the changed project's graph output" 1 "$(grep -c 'build.slnf' "$work/guard-builds")"
check "only Core needs a separate guard build" "Majik.Core.Tests/Majik.Core.Tests.csproj" "$(grep -v 'build.slnf' "$work/guard-builds")"
check "an unrelated Api test leaves out the payment preference guard" 0 "$(guard_run "$payment")"
rm Majik.Core.Api.Tests/NewGuardTests.cs

mkdir -p Majik.Core/Abilities Majik.Core.Api.Tests/Fixtures
keyword_table=Majik.Core/Abilities/keyword-enforcement.tsv
echo 'keyword row' >"$keyword_table"
check "a production keyword table edit can fail the proof guard" 1 "$(guard_run "$keywords")"
check "the production keyword table selects the proof guard" "$tables|$keywords|$citations" "$(cat "$work/guard-calls")"
check "the production keyword table builds the reader and tests in one graph" 1 "$(grep -c 'build.slnf' "$work/guard-builds")"
rm "$keyword_table"

guard_table=Majik.Core.Api.Tests/Fixtures/guard-expectations.tsv
printf 'constructed.later\tFlashback\tnull\t#1\n' >"$guard_table"
git add "$guard_table"
git -c user.name=test -c user.email=test@example.invalid commit -q -m expectations
git update-ref refs/remotes/origin/main HEAD
printf 'tap.mana\tCard\ttrue\n' >>"$guard_table"
check "a tap board leaves out the comparison of every card" 0 "$(guard_run "$constructed")"
check "and checks the per-card tables and citations" "$tables|$citations" "$(cat "$work/guard-calls")"
: >"$guard_table"
check "a removed constructed row can fail the comparison" 1 "$(guard_run "$constructed")"
printf 'constructed.trigger\tCascade\ttrue\n' >>"$guard_table"
check "a constructed row can fail the constructed comparison" 1 "$(guard_run "$constructed")"
check "the constructed row selects the comparison" "$tables|$constructed|$citations" "$(cat "$work/guard-calls")"
git checkout -q -- "$guard_table"

printf 'counted.size\tGatebreaker Ram\t[2,2]\n' >>"$guard_table"
check "a counted row selects the size inventory" "$tables|$counted|$citations" "$(guard_run >/dev/null && cat "$work/guard-calls")"
git checkout -q -- "$guard_table"
printf 'pump.claim.enters\tAffa Guard Hound\t1\n' >>"$guard_table"
check "a pump claim selects the pump inventory" "$tables|$pump|$citations" "$(guard_run >/dev/null && cat "$work/guard-calls")"
git checkout -q -- "$guard_table"
printf 'pump.read.team\t["Fixture",1]\t"text"\n' >>"$guard_table"
check "a pump reading selects the pump inventory" "$tables|$pump|$citations" "$(guard_run >/dev/null && cat "$work/guard-calls")"
git checkout -q -- "$guard_table"
mkdir -p Majik.Core/CardText/Families
echo '// reads' >Majik.Core/CardText/Families/PumpUntilEndOfTurnFamily.cs
check "a change to the pump reader can fail the pump inventory" 1 "$(guard_run "$pump")"
rm Majik.Core/CardText/Families/PumpUntilEndOfTurnFamily.cs

# Run the inventory for edits to the reader, its input, and the inventory test.
for path in Majik.Core/Payments/Payment.cs Majik.Core/Definitions/Amount.cs \
    Majik.Core/CardData/Defined/Generated/Card.def.json Majik.Core.Api.Tests/PaymentPreferenceGuardTests.cs; do
    mkdir -p "${path%/*}"
    echo '// payment preference' >"$path"
    check "a change to $path can fail the payment preference inventory" 1 "$(guard_run "$payment")"
    rm "$path"
done

mkdir -p Majik.Core/CardData/Catalog/Facts Majik.Core.Api.Tests/Families
echo 'fact' >Majik.Core/CardData/Catalog/Facts/family-card.tsv
check "a catalog fact can fail the current catalog check" 1 "$(guard_run "$catalog")"
check "a catalog fact selects its own guard alongside tables and citations" "$tables|$catalog|$citations" "$(cat "$work/guard-calls")"
rm Majik.Core/CardData/Catalog/Facts/family-card.tsv

echo 'mutants' >Majik.Core.Api.Tests/Families/mutant-counts.tsv
check "a mutant floor row can fail the family count guard" 1 "$(guard_run "$mutants")"
check "a mutant floor row selects its own guard alongside tables and citations" "$tables|$mutants|$citations" "$(cat "$work/guard-calls")"
rm Majik.Core.Api.Tests/Families/mutant-counts.tsv

# A card definition or a proof list decides which cards are admitted, as a record does.
mkdir -p Majik.Core/CardData/Cards
for data in Cards/card.json three-seat-proofs.tsv; do
    echo 'card' >"Majik.Core/CardData/$data"
    check "a change to CardData/$data can fail the characteristic size list" 1 "$(guard_run "$stars")"
    rm "Majik.Core/CardData/$data"
done

# The API build refreshes its copy through the normal Pack project reference.
mkdir -p Majik.Core/CardData/Defined/Generated
data=Majik.Core/CardData/Defined/Generated/Card.def.json
echo '{}' >"$data"
check "a packed definition runs the quick guards" 0 "$(guard_run)"
check "a packed definition refreshes the test output incrementally" \
    "Majik.Core.Api.Tests/Majik.Core.Api.Tests.csproj" "$(cat "$work/guard-builds")"
rm "$data"

# The families' node types are definitions, whose fields the mutant count walks.
mkdir -p Majik.Core/Definitions
echo '// node' >Majik.Core/Definitions/Node.cs
check "a definition node change can fail the family count guard" 1 "$(guard_run "$mutants")"
rm Majik.Core/Definitions/Node.cs

# Two names with one TriggerOffer value are a failed quick guard.
offer_file=Majik.Core/CardText/Families/TriggeredRows/TriggerProduct.cs
mkdir -p "${offer_file%/*}"
echo '// duplicate value' >"$offer_file"
check "a trigger offer change can fail the distinct value guard" 1 "$(guard_run "$offers")"
rm "$offer_file"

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
check "and checks mana value reads, battlefield reads and citations" "$pips|$battlefield|$citations" "$(cat "$work/guard-calls")"
rm Majik.Bot/pick.cs

# Correct edits pass and each selected guard can reject a faulty edit.
mkdir -p docs/archive Majik.Core.Api/Dtos Majik.Core.Api/Commands Majik.Server
echo 'historical quotation' >docs/archive/old.md
echo 'not a registered list' >lists/other.tsv
check "archived docs and unregistered lists select nothing" "" "$(guard_run >/dev/null && cat "$work/guard-calls")"
echo 'Rule citation' >docs/new.md
check "a documentation edit runs the citation guards" "$citations" "$(guard_run >/dev/null && cat "$work/guard-calls")"
check "an unknown citation can fail the documentation guard" 1 "$(guard_run "$other_citations")"
rm docs/new.md
echo '// a new IPlayerAgent test' >Majik.Core.Tests/NewTests.cs
check "a test edit can fail its code citation check" 1 "$(guard_run "$code_citations")"
check "a test edit can fail its seat-wrapper check" 1 "$(guard_run "$seats")"
check "a correct test passes both checks" "$citations"$'\n'"$seats" "$(guard_run >/dev/null && cat "$work/guard-calls")"
rm Majik.Core.Tests/NewTests.cs
# A seat wrapper in a project that is not a test project is read as well.
for path in Majik.TestSupport/Wrap.cs Majik.Bot/Wrap.cs Majik.Core.Api/Wrap.cs Majik.Core/Wrap.cs; do
    mkdir -p "${path%/*}"
    echo '// wraps an IPlayerAgent' >"$path"
    check "$path can fail the seat guard" 1 "$(guard_run "$seats")"
    rm "$path"
done
printf 'C\t3\n' >>"$registered"
check "a registered list selects the sorting guard" "$exceptions" "$(guard_run >/dev/null && cat "$work/guard-calls")"
check "an out-of-order list can fail the sorting guard" 1 "$(guard_run "$exceptions")"
mkdir -p Majik.Server.Tests/Snapshots/openapi Majik.Bot/Diagnostics
for path in Majik.Core.Api/Dtos/Dtos.cs Majik.Core.Api/Commands/Commands.cs \
    Majik.Core.Api/RemoteAgent.cs Majik.Core.Api/Dtos/EventPayloads.cs Majik.Server/settings.json \
    Majik.Bot/Diagnostics/BotDecision.cs Majik.Server.Tests/Snapshots/openapi/document.json \
    Majik.Server.Tests/OpenApiContractDriftTests.cs; do
    echo 'contract input' >"$path"
    check "$path selects the snapshot guard" "$snapshot" "$(guard_run >/dev/null && tail -1 "$work/guard-calls")"
    check "$path can fail the snapshot guard" 1 "$(guard_run "$snapshot")"
    rm "$path"
done
echo '// a new IPlayerAgent test' >Majik.Core.Tests/NewTests.cs
echo '{}' >Majik.Server/settings.json
check "failing guards in three projects fail the pre-push check" 1 "$(guard_run "$code_citations|$exceptions|$seats|$snapshot")"
check "all three run in sequence even if the first fails" "$citations"$'\n'"$exceptions|$seats"$'\n'"$snapshot" "$(cat "$work/guard-calls")"
check "all four failures are reported" 4 "$(grep -c '^Failed ' "$work/out")"
check "Ctrl+C ends the check" 130 "$(guard_run interrupt)"
check "and no later project's guards start" "$citations" "$(cat "$work/guard-calls")"
echo 'root = true' >.editorconfig
check "a change to the whole solution passes with guards" 0 "$(guard_run)"
check "and its build is the guard projects' build" Fixture.sln "$(cat "$work/guard-builds")"
rm .editorconfig
rm Majik.Core.Tests/NewTests.cs
# Neither guard project changed here, so each is built for its guard alone.
printf 'C\t3\n' >>"$registered"
check "a guard project that does not build fails the check" 1 "$(guard_run build:Majik.Core.Tests/Majik.Core.Tests.csproj)"
check "it says so, and the other projects' guards still run" "yes,$citations"$'\n'"$snapshot" \
    "$(grep -q 'guards failed in Majik.Core.Tests$' "$work/out" && echo yes),$(cat "$work/guard-calls")"
rm Majik.Server/settings.json
git checkout -q -- "$registered"

# The filter fails only when it matches nothing: a renamed guard would drop out of it
# without a word. So every name the script can run is a test these sources declare.
undeclared() { # <filters>: the names the test sources do not declare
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
        done < <(git -C "$root" grep --untracked -lE "class ${class}([^A-Za-z0-9_]|$)" -- 'Majik.*.Tests/*.cs')
        [[ $found ]] || echo "$name"
    done
}
echo 'card' >Majik.Core/CardData/Records/card.tsv
echo '// new IPlayerAgent test' >Majik.Core.Api.Tests/NewGuardTests.cs
echo '// offers' >"$offer_file"
echo '// reads' >Majik.Bot/pick.cs
echo '// payment preference' >Majik.Core.Api.Tests/PaymentPreferenceGuardTests.cs
echo 'keyword row' >"$keyword_table"
printf 'constructed.trigger\tCascade\ttrue\n' >>"$guard_table"
printf 'pump.claim.enters\tAffa Guard Hound\t1\n' >>"$guard_table"
printf 'C\t3\n' >>"$registered"
echo '{}' >Majik.Server/settings.json
guard_run >/dev/null
all=$(cat "$work/guard-calls")
check "changes to every guard input select all guards" \
    "$tables|$payment|$traits|$sagas|$stars|$taps|$keywords|$constructed|$counted|$pump|$catalog|$mutants|$offers|$pips|$battlefield|$citations"$'\n'"$exceptions|$seats"$'\n'"$snapshot" "$all"
# A guard added to the script and not selected above would be checked by nothing.
check "and no guard the script names is left out of that" \
    "$(grep -cE '^ +((add_guard |(core_|server_)?guards\+=\()[A-Za-z]|RulesMap\.RulesMapGuardTests\.)' "$root/tools/full-check.sh")" "$(tr '|' '\n' <<<"$all" | grep -c .)"
check "the sources declare every guard the script runs" "" "$(undeclared "$all")"
renamed=Majik.Core.Api.Tests.GuardTraitTests.Renamed
check "a renamed guard method is named" "$renamed" "$(undeclared "FullyQualifiedName=$renamed")"
moved=Majik.Core.Api.Tests.Moved.GuardTraitTests.EveryGuardClass_CarriesTheGuardTrait
check "a guard of another namespace is named" "$moved" "$(undeclared "FullyQualifiedName=$moved")"

# What the script repeats of the sources: the folders and documents the citation guards
# scan, and the files whose types the snapshot holds.
eval "$(grep -E '^ +citation_(folders|documents)=' "$root/tools/full-check.sh")"
scanned=$(awk '/ScannedFolders =$|string\[\] folders =|string\[\] documents =/ { on = 1 }
    on { print } on && /;/ { on = 0 }' "$root/Majik.Core.Api.Tests/RulesMap/RulesMap.cs" |
    grep -oE '"[^"]+"' | tr -d '"')
missing=
while read -r name; do
    [[ $name =~ ^($citation_folders)$ || $name =~ ^($citation_documents)\.md$ ]] || missing+="$name "
done <<<"$scanned"
check "the script knows every folder and document the citation guards scan" "" "$missing"
check "and reads their three lists" yes \
    "$(grep -qx Majik.Core <<<"$scanned" && grep -qx tools <<<"$scanned" && grep -qx README.md <<<"$scanned" && echo yes || echo no)"
eval "$(grep -E '^snapshot_inputs\+?=' "$root/tools/full-check.sh")"
types=$(cd "$root/Majik.Server.Tests/Snapshots/openapi/schemas" && printf '%s\n' *.json | sed 's/\.json$//' | paste -sd'|' -)
# Replay has a SurveilPayload of its own, which the server does not send.
declaring=$(git -C "$root" grep --untracked -lE "^public [a-z ]*(class|struct|record|enum|interface) +($types)([^A-Za-z0-9_]|$)" \
    -- '*.cs' ':!Majik.*Tests*/*' ':!Majik.Core.Api/BotReplay/*')
check "the snapshot's types are found in the sources" yes "$(grep -qx 'Majik.Core.Api/Dtos/Dtos.cs' <<<"$declaring" && echo yes || echo no)"
check "each file that declares one selects the snapshot guard" "" "$(grep -Ev "$snapshot_inputs" <<<"$declaring" || true)"
rm Majik.Core/CardData/Records/card.tsv Majik.Core.Api.Tests/NewGuardTests.cs Majik.Core.Api.Tests/PaymentPreferenceGuardTests.cs Majik.Bot/pick.cs "$offer_file"
rm "$keyword_table"
rm Majik.Server/settings.json
git checkout -q -- "$guard_table" "$registered"

# Two worktrees can request a graph for the same project at the same time.
# This uses the build and guard stand-ins above.
git worktree add -q --detach "$work/second-repo" HEAD
probe_checkout() (
    cd "$1"
    echo '// new test' >Majik.Core.Api.Tests/Isolation.cs
    PATH="$work/bin:$PATH" GUARD_CALLS="$work/$2-calls" GUARD_BUILDS="$work/$2-builds" GUARD_FAILURE= \
        "$guard_tools/full-check.sh" HEAD >"$work/$2-out" 2>&1
)
probe_checkout "$repo" first &
first=$!
probe_checkout "$work/second-repo" second &
second=$!
status=0
wait "$first" || status=$?
check "the first worktree finds its graph receipts" 0 "$status"
status=0
wait "$second" || status=$?
check "the second worktree finds its graph receipts" 0 "$status"
check "worktrees use separate graph directories" yes \
    "$( [[ -s $work/first-builds.graph && -s $work/second-builds.graph ]] &&
        ! cmp -s "$work/first-builds.graph" "$work/second-builds.graph" && echo yes || echo no )"

if ((failures)); then
    echo "full-check tests: $failures failed"
    exit 1
fi
echo "full-check tests: all passed"
