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
# A short selection of guards runs for the files they read, once per test project.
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
has_change() { grep -qE "$1" <<<"$changed"; }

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
core_tests=Majik.Core.Tests/Majik.Core.Tests.csproj
server_tests=Majik.Server.Tests/Majik.Server.Tests.csproj
guards=()
core_guards=()
server_guards=()
add_guard() { # <test method> <changed paths regex>
    if has_change "$2"; then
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

    add_guard BattlefieldPresenceGuardTests.RawBattlefieldReadsOnlyFall '^(Majik\.Core(\.Api)?|Majik\.Bot|Majik\.Server)/.*\.cs$|^Majik\.TestSupport/ratchet-growth\.tsv$'

    # RulesMap.Scan and OtherCitationProblems cover these folders and root documents;
    # full-check.tests.sh compares the two lists with theirs.
    citation_folders='Majik\.(Core|Core\.Api|Core\.Api\.Tests|Core\.Tests|Bot|Bot\.Probes|Bot\.Tests|Bot\.Tests\.Integration|Console|Core\.Analyzers|Core\.SourceGen|Server|Server\.Tests|TestSupport)|data|docs|scripts|tools'
    citation_documents='RULES_REFERENCE|CONTRIBUTING|README|CLAUDE'
    citation_paths=$(grep -Ev '(^docs/archive/|^scripts/codemod/(fixtures|rules-2026)/|^Majik\.Core\.Api\.Tests/RulesMap/.*\.cs$|/(bin|obj)/)' <<<"$changed") || (($? == 1))
    if grep -qE "^($citation_folders)/.*\.(cs|md|tsv|json|txt)$|^($citation_documents)\.md$" <<<"$citation_paths"; then
        guards+=(RulesMap.RulesMapGuardTests.EveryCitation_NamesARuleOfThisEdition
                 RulesMap.RulesMapGuardTests.DocumentationAndData_CiteExistingRules)
    fi
fi

if [[ -f $core_tests ]]; then
    registry=scripts/generated-tables.tsv
    exception_paths=
    if [[ -f $registry ]]; then
        exception_paths=$(awk -F '\t' '$1 == "exceptions" { print $2 }' "$registry")
    fi
    if has_change '^scripts/generated-tables\.tsv$' ||
       { [[ $exception_paths ]] && grep -Fqx -f <(printf '%s\n' "$exception_paths") <<<"$changed"; }; then
        core_guards+=(ExceptionListTests.EveryRegisteredList_IsSorted_WithOneEntryForEachKey)
    fi
    # The seat guard reads every C# file that names the seat interface, in any project.
    seat_files=$(git grep --untracked -l -F IPlayerAgent -- '*.cs') || (($? == 1)) || failed grep
    if [[ $seat_files ]] && grep -Fqx -f <(printf '%s\n' "$seat_files") <<<"$changed"; then
        core_guards+=(Players.Agents.SeatWrapperGuardTests.NoWrapperOfASeat_DropsARole)
    fi
fi

# What the snapshot is emitted from, and the snapshot itself. full-check.tests.sh fails
# when a file that declares one of its types is not here.
snapshot_inputs='^Majik\.Server/|^Majik\.Server\.Tests/(Snapshots/openapi/|OpenApiContractDriftTests\.cs$)'
snapshot_inputs+='|^Majik\.Core\.Api/((Dtos|Commands|Prompts|Events)/.*|RemoteAgent|GameSnapshot)\.cs$'
snapshot_inputs+='|^Majik\.Bot/Diagnostics/BotDecision\.cs$'
if [[ -f $server_tests ]] && has_change "$snapshot_inputs"; then
    server_guards+=(OpenApiContractDriftTests.EmittedOpenApiDocument_MatchesCommittedSnapshot)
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
elif ((${#projects[@]} == 0 && ${#guards[@]} == 0 && ${#core_guards[@]} == 0 && ${#server_guards[@]} == 0)); then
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
run_guards() { # <test project file> <method>...
    local project=$1 name=${1%/*} filter started=$SECONDS status=0
    shift
    (($#)) || return 0
    echo "full-check: $name guards"
    printf '  %s\n' "$@"
    if ! { [[ $project == "$api_tests" && $guards_built ]] ||
           [[ " ${projects[*]-} " == *" $name "* ]] ||
           { [[ $whole ]] && in_solution "$project"; }; }; then
        "${build[@]}" "$project" || return
    fi
    # The run fails only if the whole filter matches no test. A renamed guard would
    # drop out unnoticed: full-check.tests.sh checks each name against the sources.
    filter=$(printf "FullyQualifiedName=$name.%s|" "$@")
    # Pre-push checks must diagnose stale output even from a regeneration shell.
    MAJIK_UPDATE_CATALOG=0 MAJIK_CATALOG_EVIDENCE= MAJIK_REGEN_OPENAPI=0 MAJIK_RATCHET_BASE="$merge_base" \
        "$slot" --full "full-check.sh selected guards" -- dotnet test "$project" --no-build --nologo \
        --filter "${filter%|}" \
        -- RunConfiguration.TreatNoTestsAsError=true || status=$?
    echo "full-check: $name guard build and run took $((SECONDS - started))s"
    return "$status"
}

guard_failures=()
check_guards() {
    local status=0
    run_guards "$@" || status=$?
    if ((status == 130)); then exit 130; fi
    if ((status != 0)); then guard_failures+=("${1%/*}"); fi
}
check_guards "$api_tests" "${guards[@]}"
check_guards "$core_tests" "${core_guards[@]}"
check_guards "$server_tests" "${server_guards[@]}"
if ((${#guard_failures[@]})); then
    echo "full-check: guards failed in ${guard_failures[*]}" >&2
    exit 1
fi
echo "full-check: passed"
