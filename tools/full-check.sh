#!/usr/bin/env bash
# The check to run before a push: local builds skip analyzers (Directory.Build.props),
# so this builds the projects you changed with them on.
#   tools/full-check.sh [<base>]      <base> defaults to origin/main
#
# A project counts as changed when a .cs, .csproj or BannedApi*.tsv file of it differs
# from the merge base of <base> and HEAD (committed, staged, unstaged, new or deleted),
# or when it compiles such a file from another folder.
# A change to the analyzers, a props file, global.json or the solution checks the whole
# solution. An unchanged project that depends on a changed one is left to CI.
#
# A change to code or card data a short selection of Api guards reads also runs them,
# chosen by the files they read, in one test run.
set -euo pipefail

# Each build takes a build slot; the wrapper beside this script, not the checked tree's.
slot=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/test-slot.sh

cd "$(git rev-parse --show-toplevel)"
base=${1:-origin/main}
merge_base=$(git merge-base "$base" HEAD) || {
    echo "full-check: no merge base of '$base' and HEAD (fetch it, or name another)" >&2
    exit 2
}
# A git that fails must not read as "nothing found": each stops the check.
failed() {
    echo "full-check: git $1 failed; nothing is checked" >&2
    exit 2
}
changed=$(git diff --name-only --no-renames "$merge_base" --) || failed diff
new=$(git ls-files --others --exclude-standard) || failed ls-files
changed+=$'\n'$new

# The lines by which a project takes a file from another folder ("<csproj>:<line>"),
# with forward slashes. No path goes into the pattern: a fixed string with "\E" in
# it breaks git's quoting, which misses the line or fails.
links=$(git grep --untracked -F -e 'Include="..' -- '*/*.csproj') || (($? == 1)) || failed grep
links=${links//\\//}

whole=
projects=()
add() { # <project folder>: once
    [[ " ${projects[*]-} " == *" $1 "* ]] || projects+=("$1")
}
while IFS= read -r path; do
    case $path in
        Majik.Core.Analyzers/* | *.props | *.targets | *.globalconfig | *.editorconfig | global.json | *.sln)
            whole=yes
            ;;
        */*.cs | */*.csproj | */BannedApi*.tsv)
            # A file another project compiles too (Include="../<path>").
            while IFS= read -r link; do
                owner=${link%%:*}
                [[ $link != *"Include=\"../$path\""* ]] || add "${owner%/*}"
            done <<<"$links"
            # The project of the nearest folder above the file.
            dir=$path
            while [[ $dir == */* ]]; do
                dir=${dir%/*}
                if [[ -f $dir/${dir##*/}.csproj ]]; then
                    add "$dir"
                    break
                fi
            done
            ;;
    esac
done <<<"$changed"

build=("$slot" -- dotnet build --nologo -v quiet)

api_tests=Majik.Core.Api.Tests/Majik.Core.Api.Tests.csproj
guards=()
add_guard() { # <test method> <changed paths regex>
    if grep -qE "$2" <<<"$changed"; then
        guards+=("$1")
    fi
}
if [[ -f $api_tests ]] && grep -qE '^(Majik\.Core|Majik\.Core\.Api\.Tests|Majik\.TestSupport)/' <<<"$changed"; then
    # Per-card tables depend on the records and families as well as the tests.
    guards+=(WholeCards.WholeCardGuardTests.NoNewPerCardTableOfLinesAFamilyReads)

    # Guard classification reads the compiled tests and follows shared test helpers.
    add_guard GuardTraitTests.EveryGuardClass_CarriesTheGuardTrait \
        '^(Majik\.Core\.Api\.Tests|Majik\.TestSupport)/.*\.(cs|csproj)$'

    # These inventories follow which cards the engine implements or admits.
    # Records, definitions and proof lists decide that as much as code does.
    card_data='^Majik\.Core/CardData/(Records/[^/]*\.tsv|Cards/[^/]*\.json|[^/]*\.tsv)$'
    cards="^Majik\.Core/.*\.cs$|$card_data"
    deck_tests='^Majik\.Core\.Api\.Tests/DeckCardBehaviour'
    add_guard DeckCardBehaviour.SagaEntryRouteGuardTests.EveryPlayableRouteThatReachesANoncreatureEnchantmentIsProved \
        "$cards|$deck_tests/SagaEntryRouteGuardTests\.cs$"
    add_guard DeckCardBehaviour.CharacteristicDefiningPowerToughnessInAGameTests.TheTable_IsEveryImplementedCardWithAStarInItsPrintedSize \
        "$cards|$deck_tests/CharacteristicDefiningPowerToughnessInAGameTests\.cs$"
    add_guard TapCostClassGuardTests.EveryImplementedCardWithATapCostIsListed \
        "$cards|^Majik\.Core\.Api\.Tests/TapCostClassGuardTests\.cs$"

    # An edit to a checked-in list also selects the guard that reads it.
    families="^Majik\.Core/(CardText|CardData|Definitions)/.*\.cs$|$card_data|^Majik\.Core\.Api\.Tests/(Families|NodePilot)/.*\.cs$"
    add_guard DeckCardBehaviour.CountedAmountsInAGameTests.TheGamesPlayEveryCardTheFamiliesClaim \
        "$families|$deck_tests/CountedAmountsInAGameTests\.cs$"
    add_guard Catalog.CatalogFactGuardTests.TheCatalog_IsCurrent \
        "$families|^Majik\.Core/CardData/Catalog/Facts/.*\.tsv$|^Majik\.Core\.Api\.Tests/(Catalog|DeckCardBehaviour)/.*\.cs$"
    add_guard Families.FamilyMutantCountTests.EveryFamily_GeneratesAtLeastTheMutantsItDid_AndMutatesEveryField \
        "$families|^Majik\.Core\.Api\.Tests/Families/mutant-counts\.tsv$"
fi
if [[ -f $api_tests ]]; then
    # A list by file of the mana value reads in the payment code, the bot and the
    # server included, so it is chosen apart from the guards above.
    add_guard OnePipRuleGuardTests.NoAffordabilityBound_ReadsTheManaValue \
        '^(Majik\.Core\.Api|Majik\.Bot|Majik\.Server|Majik\.Core/(Costs|Game|Players|Rules|Combat|Effects|ValueObjects|Services|Stack|Payments))/.*\.cs$|^Majik\.Core\.Api\.Tests/OnePipRuleGuardTests\.cs$'
fi

if [[ -n $whole ]]; then
    solution=(*.sln)
    echo "full-check: analyzers, props or solution changed: ${solution[0]} with analyzers"
    "${build[@]}" "${solution[0]}" --no-incremental -p:MajikFullBuild=true
elif ((${#projects[@]} == 0 && ${#guards[@]} == 0)); then
    echo "full-check: no project code differs from $base; nothing to check"
    exit 0
elif ((${#projects[@]})); then
    # First bring every reference up to date (quick, and usually nothing to do), then
    # compile only the changed projects again, with the analyzers.
    for project in "${projects[@]}"; do
        "${build[@]}" "$project/${project##*/}.csproj"
    done
    for project in "${projects[@]}"; do
        echo "full-check: $project with analyzers"
        "${build[@]}" "$project/${project##*/}.csproj" --no-dependencies --no-incremental -p:MajikFullBuild=true
    done
fi
if ((${#guards[@]})); then
    echo "full-check: ${#guards[@]} quick Api guards"
    "${build[@]}" "$api_tests"
    # The test slots are Windows only: elsewhere the wrapper runs a build as it is,
    # and a test run not at all.
    run=(env)
    [[ $OSTYPE != msys* && $OSTYPE != cygwin* ]] || run=("$slot" --)
    # The run fails only if the whole filter matches no test. A renamed guard would
    # drop out unnoticed: full-check.tests.sh checks each name against the sources.
    filter=$(printf 'FullyQualifiedName=Majik.Core.Api.Tests.%s|' "${guards[@]}")
    # The pre-push run checks catalog facts even when called from a regeneration shell.
    MAJIK_UPDATE_CATALOG=0 MAJIK_CATALOG_EVIDENCE= "${run[@]}" dotnet test "$api_tests" --no-build --nologo \
        --filter "${filter%|}" \
        -- RunConfiguration.TreatNoTestsAsError=true
fi
echo "full-check: passed"
