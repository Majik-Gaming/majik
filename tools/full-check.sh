#!/usr/bin/env bash
# The check to run before a push: local builds skip analyzers (Directory.Build.props),
# so this builds the projects you changed with them on.
#   tools/full-check.sh [<base>]      <base> defaults to origin/main
#
# A project counts as changed when its code or a selected checked-in table differs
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
# Always build the whole source list and test the regular output.
unset MAJIK_FOCUS_PROJECT MAJIK_FOCUS_KEY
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
pack_data=
linked_script=
projects=()
add() { # <project folder>: once
    [[ " ${projects[*]-} " == *" $1 "* ]] || projects+=("$1")
}
while IFS= read -r path; do
    case $path in
        Majik.Core/Abilities/keyword-enforcement.tsv)
            add Majik.Core
            ;;
        Majik.Core/CardData/Defined/Generated/*.def.json)
            pack_data=yes
            ;;
        Majik.Core/CardData/Records/*.tsv | Majik.Core/CardData/uncalled-overload-losses.tsv | \
        Majik.Core/CardData/three-seat-proofs.tsv | Majik.Core/CardData/unresolved-mana-lines.tsv | \
        Majik.DefinitionPack/DefinitionPack.targets)
            if [[ -f Majik.DefinitionPack/Majik.DefinitionPack.csproj ]]; then
                add Majik.DefinitionPack
            fi
            ;;
        Majik.Core.Analyzers/* | *.props | *.targets | *.globalconfig | *.editorconfig | Directory.Build.* | */Directory.Build.* | global.json | *.sln)
            whole=yes
            ;;
        */*.cs | */*.csproj | */BannedApi*.tsv)
            # A file another project compiles too (Include="../<path>").
            while IFS= read -r link; do
                owner=${link%%:*}
                if [[ $link == *"Include=\"../$path\""* ]]; then
                    add "${owner%/*}"
                    [[ $path != scripts/* ]] || linked_script=yes
                fi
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
with_analyzers=(-p:MajikFullBuild=true -p:MajikSkipAnalyzers=false -p:RunAnalyzers=true -p:SkipCompilerExecution=false)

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

    # A new reader of spell payment must also reach the proposal.
    add_guard PaymentPreferenceGuardTests.EveryDefinedReaderOfPaymentCompositionReachesThePlanner \
        '^(Majik\.Core/(Definitions|Payments|CardData/Defined)/|Majik\.Core\.Api\.Tests/PaymentPreferenceGuardTests\.cs$)'

    # Guard classification reads the compiled tests and follows shared test helpers.
    add_guard GuardTraitTests.EveryGuardClass_CarriesTheGuardTrait \
        '^(Majik\.Core\.Api\.Tests|Majik\.TestSupport)/.*\.(cs|csproj)$'

    # These inventories follow which cards the engine implements or admits.
    # Records, definitions and proof lists decide that as much as code does.
    card_data='^Majik\.Core/CardData/(Records/[^/]*\.tsv|Defined/Generated/[^/]*\.def\.json|Cards/[^/]*\.json|[^/]*\.tsv)$'
    cards="^Majik\.Core/.*\.cs$|$card_data"
    deck_tests='^Majik\.Core\.Api\.Tests/DeckCardBehaviour'
    add_guard DeckCardBehaviour.SagaEntryRouteGuardTests.EveryPlayableRouteThatReachesANoncreatureEnchantmentIsProved \
        "$cards|$deck_tests/SagaEntryRouteGuardTests\.cs$"
    add_guard DeckCardBehaviour.CharacteristicDefiningPowerToughnessInAGameTests.TheTable_IsEveryImplementedCardWithAStarInItsPrintedSize \
        "$cards|$deck_tests/CharacteristicDefiningPowerToughnessInAGameTests\.cs$"
    add_guard TapCostClassGuardTests.EveryImplementedCardWithATapCostIsListed \
        "$cards|^Majik\.Core\.Api\.Tests/TapCostClassGuardTests\.cs$"

    add_guard DeckValidation.UnprovenKeywordsGuardTests.EveryKeywordInEveryRow_HasARealGameTest_OnACardItEnforces \
        '^Majik\.Core/Abilities/(keyword-enforcement\.tsv|Keyword(Enforcement|Triggers)\.cs)$|^Majik\.Core\.Api\.Tests/DeckValidation/UnprovenKeywordsGuardTests\.cs$'
    # This one builds every complete card, which takes minutes, so only a change to its own
    # rows selects it. Most edits to the table are tap boards of new cards.
    expectations=Majik.Core.Api.Tests/Fixtures/guard-expectations.tsv
    rows=$(git diff --unified=0 --no-ext-diff --no-color "$merge_base" -- "$expectations") || failed diff
    if grep -qE '^[-+]constructed\.' <<<"$rows"; then
        add_guard DoneRecords.ConstructedLineGuardTests.EveryCompleteRecordHasItsPrintedActivationsInTheNamedDeckBuild \
            "^$expectations$"
    fi

    # An edit to a checked-in list also selects the guard that reads it.
    families="^Majik\.Core/(CardText|CardData|Definitions)/.*\.cs$|$card_data|^Majik\.Core\.Api\.Tests/(Families|NodePilot)/.*\.cs$"
    counted_input="$families|$deck_tests/CountedAmountsInAGameTests\.cs$"
    pump_input='^Majik\.Core\.Api\.Tests/Families/PumpUntilEndOfTurnProofTests(\.[^.]+)?\.cs$'
    pump_input+='|^Majik\.Core/CardText/Families/PumpUntilEndOfTurn[^/]*\.cs$'
    if grep -qE '^[-+]counted\.size[[:space:]]' <<<"$rows"; then
        counted_input+="|^$expectations$"
    fi
    if grep -qE '^[-+]pump\.(claim|read)\.' <<<"$rows"; then
        pump_input+="|^$expectations$"
    fi
    add_guard DeckCardBehaviour.CountedAmountsInAGameTests.TheGamesPlayEveryCardTheFamiliesClaim \
        "$counted_input"
    add_guard Families.PumpUntilEndOfTurnProofTests.PoolInventoryAndClaims "$pump_input"
    add_guard Catalog.CatalogFactGuardTests.TheCatalog_IsCurrent \
        "$families|^Majik\.Core/CardData/Catalog/Facts/.*\.tsv$|^Majik\.Core\.Api\.Tests/(Catalog|DeckCardBehaviour)/.*\.cs$"
    add_guard Families.FamilyMutantCountTests.EveryFamily_GeneratesAtLeastTheMutantsItDid_AndMutatesEveryField \
        "$families|^Majik\.Core\.Api\.Tests/Families/mutant-counts\.tsv$"
fi
if [[ -f $api_tests ]]; then
    add_guard Families.TriggerOfferGuardTests.EveryOfferHasADistinctValue \
        '^Majik\.Core/CardText/Families/TriggeredRows/TriggerProduct\.cs$|^Majik\.Core\.Api\.Tests/Families/TriggeredRows/TriggerOfferGuardTests\.cs$|^tools/full-check\.sh$'

    # A list by file of the mana value reads in the payment code, the bot and the
    # server included, so it is chosen apart from the guards above.
    add_guard OnePipRuleGuardTests.NoAffordabilityBound_ReadsTheManaValue \
        '^(Majik\.Core\.Api|Majik\.Bot|Majik\.Server|Majik\.Core/(Costs|Game|Players|Rules|Combat|Effects|ValueObjects|Services|Stack|Payments))/.*\.cs$|^Majik\.Core\.Api\.Tests/OnePipRuleGuardTests\.cs$'
fi

solution=(*.sln)
in_solution() {
    grep -Fq -e ", \"${1//\//\\}\", " -e ", \"$1\", " "${solution[0]}"
}

can_build_graph() {
    # The filter uses this checkout's SDK solution and top-level C# project names.
    [[ ${#solution[@]} == 1 && ${solution[0]} =~ ^[A-Za-z0-9_.-]+\.sln$ &&
       ! $linked_script && ${BannedApiReport-} != true && ${EntryBaselineReport-} != true ]] || return 1
    local project
    for project in "${roots[@]}"; do
        [[ $project =~ ^[A-Za-z0-9_.-]+$ ]] && in_solution "$project/$project.csproj" || return 1
    done
    [[ $(dotnet --version) == 10.* ]]
}

build_graph() {
    mkdir -p obj
    graph_dir=$(mktemp -d obj/full-check.XXXXXXXX)
    trap 'rm -f -- "$graph_dir/build.slnf" "$graph_dir"/*.sarif "$graph_dir/guards-built"; rmdir -- "$graph_dir"' EXIT
    local project separator=
    {
        printf '{"solution":{"path":"../../%s","projects":[' "${solution[0]}"
        for project in "${roots[@]}"; do
            printf '%s"%s/%s.csproj"' "$separator" "$project" "$project"
            separator=,
        done
        printf ']}}\n'
    } >"$graph_dir/build.slnf"
    local native_root selected guard_path=
    native_root=$(pwd -W 2>/dev/null || pwd)
    selected=$(printf '%s|' "${projects[@]}")
    for project in "${projects[@]}"; do
        echo "full-check: $project with analyzers"
    done
    if ((${#guards[@]})); then
        guard_path=$api_tests
    fi
    echo "full-check: building one solution graph"
    MAJIK_FULL_CHECK_DIR="$native_root/$graph_dir" MAJIK_FULL_CHECK_PROJECTS="|$selected" \
        MAJIK_FULL_CHECK_GUARD="$guard_path" "${build[@]}" "$graph_dir/build.slnf" -m:1
    for project in "${projects[@]}"; do
        if [[ ! -s $graph_dir/$project.sarif ]]; then
            echo "full-check: no analyzed compile receipt for $project" >&2
            return 1
        fi
    done
    if [[ $guard_path ]]; then
        if [[ ! -s $graph_dir/guards-built ]]; then
            echo "full-check: the graph did not build $api_tests for the guards" >&2
            return 1
        fi
        guards_built=yes
    fi
}

build_separately() {
    # First bring the references up to date, then analyze just the changed roots.
    local project
    for project in "$@"; do
        "${build[@]}" "$project/${project##*/}.csproj"
    done
    for project in "$@"; do
        echo "full-check: $project with analyzers"
        "${build[@]}" "$project/${project##*/}.csproj" --no-dependencies --no-incremental "${with_analyzers[@]}"
    done
}

guards_built=
if [[ -n $whole ]]; then
    echo "full-check: analyzers, props or solution changed: ${solution[0]} with analyzers"
    "${build[@]}" "${solution[0]}" -m:1 --no-incremental "${with_analyzers[@]}"
    # A solution-wide change can accompany a change to a standalone project.
    outside=()
    for project in "${projects[@]}"; do
        in_solution "$project/${project##*/}.csproj" || outside+=("$project")
    done
    build_separately "${outside[@]}"
elif ((${#projects[@]} == 0 && ${#guards[@]} == 0)); then
    if [[ $pack_data && -f Majik.DefinitionPack/Majik.DefinitionPack.csproj ]]; then
        "${build[@]}" Majik.DefinitionPack/Majik.DefinitionPack.csproj
        echo "full-check: passed"
        exit 0
    fi
    echo "full-check: no project code differs from $base; nothing to check"
    exit 0
elif ((${#projects[@]})); then
    roots=("${projects[@]}")
    if ((${#guards[@]})) && [[ " ${roots[*]} " != *" ${api_tests%/*} "* ]]; then
        roots+=("${api_tests%/*}")
    fi
    if can_build_graph; then
        build_graph
    else
        build_separately "${projects[@]}"
    fi
fi
if ((${#guards[@]})); then
    echo "full-check: ${#guards[@]} quick Api guards"
    [[ $guards_built ]] || "${build[@]}" "$api_tests"
    # The test slots are Windows only: elsewhere the wrapper runs a build as it is,
    # and a test run not at all.
    run=(env)
    [[ $OSTYPE != msys* && $OSTYPE != cygwin* ]] || run=("$slot" --full "full-check.sh selected Api guards" --)
    # The run fails only if the whole filter matches no test. A renamed guard would
    # drop out unnoticed: full-check.tests.sh checks each name against the sources.
    filter=$(printf 'FullyQualifiedName=Majik.Core.Api.Tests.%s|' "${guards[@]}")
    # The pre-push run checks catalog facts even when called from a regeneration shell.
    MAJIK_UPDATE_CATALOG=0 MAJIK_CATALOG_EVIDENCE= "${run[@]}" dotnet test "$api_tests" --no-build --nologo \
        --filter "${filter%|}" \
        -- RunConfiguration.TreatNoTestsAsError=true
fi
echo "full-check: passed"
