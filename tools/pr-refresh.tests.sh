#!/usr/bin/env bash
# Tests of tools/pr-refresh.sh (#4925): a throwaway repository with a local
# "origin", and stand-ins for gh and dotnet. No network, no build; under a minute
# on Linux, a few on Windows.
#   tools/pr-refresh.tests.sh
set -uo pipefail

here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
T=$(mktemp -d "${TMPDIR:-/tmp}/pr-refresh-tests.XXXXXX")
trap 'rm -rf "$T"' EXIT
export TMPDIR=$T/tmp GIT_CONFIG_GLOBAL=/dev/null GIT_CONFIG_NOSYSTEM=1
export GIT_AUTHOR_NAME=Tester GIT_AUTHOR_EMAIL=tester@example.invalid
export GIT_COMMITTER_NAME=Tester GIT_COMMITTER_EMAIL=tester@example.invalid
mkdir -p "$TMPDIR" "$T/bin" "$T/gh"

failures=0
check() { # check <what> <command...>
    local what=$1
    shift
    if "$@" >/dev/null 2>&1; then echo "ok   $what"; else echo "FAIL $what"; failures=$((failures + 1)); fi
}

# ---- the script keeps up with the repository -----------------------------------

python3_or_python() { "$(command -v python || command -v python3)" "$@"; }

repo=$(cd "$here/.." && pwd)

definition_forms() (
    source "$here/pr-refresh.sh"
    REPOSITORY=$T/definition-forms
    git init -q "$REPOSITORY" || exit 2
    cd "$REPOSITORY" || exit 2
    stage_definitions "$REPOSITORY" || exit 2
    local_folder=Majik.Core/CardData/Defined/Generated
    mkdir -p "$local_folder" Majik.Core/CardText
    printf '[CardName(CardName)]\nconst string CardName = "First // Second";\n' >"$local_folder/First.cs"
    printf 'const string Unused = "Unused";\n[CardName("A Different Card")]\n' >Majik.Core/Factory.cs
    git add . && git commit -qm compiled || exit 2
    old=$(git rev-parse HEAD)
    git rm -q "$local_folder/First.cs" || exit 2
    mkdir -p "$local_folder"
    printf '%s\n' '{"version":1,"classKey":"First","name":"First // Second","definition":{"faces":[{"printed":{"name":"First"}},{"printed":{"name":"Second"}}]}}' >"$local_folder/First.def.json"
    printf 'internal const DefinitionForm ActiveForm = DefinitionForm.Data;\n' >Majik.Core/CardText/DefinitionOutput.cs
    git add . && git commit -qm packed || exit 2
    has_definition "$old" 'First // Second' && has_definition HEAD 'First // Second' &&
        has_definition HEAD First && ! has_definition HEAD Second && ! has_definition HEAD Unused &&
        definition_query same-form "$REPOSITORY" HEAD HEAD &&
        { definition_query same-form "$REPOSITORY" "$old" HEAD; [[ $? == 1 ]]; } || exit 1

    packed=$(git rev-parse HEAD)
    ROOT=$REPOSITORY LOG=$T/definition-forms.log
    fetch_tips() { head=$old; main=$packed; }
    prepare_merge branch on
    [[ $MERGE == conflict && $MERGE_WHAT == *migrate-definitions.sh* && -z $PREP_WT ]] || exit 1

    # Merged with the switch by hand: a C# file beside the data is still to be carried over.
    printf '[CardName("Left Over")]\n' >"$local_folder/LeftOver.cs"
    git add . && git commit -qm 'merged by hand' || exit 2
    { definition_query same-form "$REPOSITORY" HEAD "$packed"; [[ $? == 1 ]]; } || exit 1
    { definition_query same-form "$REPOSITORY" "$packed" HEAD 2>>"$LOG"; [[ $? == 2 ]]; } || exit 1
    git reset -q --hard "$packed" || exit 2

    mv "$local_folder/First.def.json" "$local_folder/Replaced.def.json" || exit 2
    stage_definitions "$ROOT" || exit 2
    staged=$(git diff --cached --name-status --no-renames) || exit 2
    [[ $staged == *$'D\t'"$local_folder/First.def.json"* && $staged == *$'A\t'"$local_folder/Replaced.def.json"* ]]
)

refused_definition_without_folder() (
    source "$here/pr-refresh.sh"
    local wt=$T/refused-definition
    LOG=$T/refused-definition.log
    git init -q "$wt" && git -C "$wt" commit -q --allow-empty -m 'empty generated folder' || exit 2
    merged_completions() { echo 'A Card Built From Text'; }
    write_tables() { :; }
    writers_at() { :; }
    define_cards() { REFUSED="$2: the text builds it"; }
    built_from_text() { [[ $3 == 'A Card Built From Text' ]] && touch "$T/text-guard-ran"; }
    check_tables() { :; }
    regenerate "$wt" HEAD definitions && [[ -f $T/text-guard-ran ]]
)

if [[ ${1:-} == --definition-forms ]]; then
    definition_forms && refused_definition_without_folder
    exit $?
fi
check 'definition lookup uses the named revision and the front of a packed card' definition_forms
check 'a refused definition with no generated folder reaches the printed-text guard' refused_definition_without_folder

# What in a tree is a generated table, or switches one on, and is not in the
# list (#5085). Prints each; non-zero when there is one.
unlisted() ( # unlisted <tree>
    source "$here/pr-refresh.sh"
    load_tables "$repo/scripts" || { echo "$TABLES_PROBLEM" >&2; exit 1; }
    cd "$1" || exit 2
    status=0
    local retired
    retired=$(tracked_retired_paths "$1") || exit 2
    [[ -z $retired ]] || { printf 'retired generated tables are tracked:\n%s\n' "$retired"; status=1; }
    while IFS= read -r path; do
        [[ $path != scripts/generated-tables.tsv ]] || continue
        classify_path "$path"
        [[ $KIND != source ]] || { echo "unlisted table $path"; status=1; }
    done < <(git ls-files -- '*.tsv')
    switches=$(table_rows | cut -d'|' -f5)
    # git grep exits 1 for no match; above that it failed, which is no "every switch is listed".
    used=$(git grep -hoE 'MAJIK_(UPDATE|REGEN)_[A-Z0-9]+(_[A-Z0-9]+)*' -- '*.cs' '*.py' '*.sh' ':!tools/pr-refresh.tests.sh' | sort -u) ||
        (($? == 1)) || exit 2
    while IFS= read -r switch; do
        [[ -z $switch ]] || grep -qxF "$switch" <<<"$switches" || { echo "unlisted switch $switch"; status=1; }
    done <<<"$used"
    exit $status
)
# Every generator names tests, a switch and files that exist: a renamed or moved
# one would only show up in the middle of a refresh.
generators_exist() (
    source "$here/pr-refresh.sh"
    cd "$repo" || exit 1
    load_tables "$repo/scripts" || { echo "$TABLES_PROBLEM" >&2; exit 1; }
    local -a files=()
    status=0
    while IFS='|' read -r name path key judge switch project write checks also stage end; do
        [[ $stage == [12] ]] || { echo "$name: stage \"$stage\" is not 1 or 2" >&2; status=1; }
        # The eleven columns, read in place (the vocabulary of "end" is the guard test's, GeneratedTablesTests).
        [[ -n $end && $end != *"|"* ]] || { echo "$name: not eleven columns (end state \"$end\")" >&2; status=1; }
        [[ $judge == old || -n $(git ls-files -- ":(glob)$path") ]] || { echo "$name: nothing at $path" >&2; status=1; }
        [[ $also == - || -n $(git ls-files -- "$also") ]] || { echo "$name: nothing at $also" >&2; status=1; }
        if [[ $switch == MAJIK_* ]]; then
            git grep -q "$switch" -- '*.cs' || { echo "$name: no switch $switch" >&2; status=1; }
        fi
        [[ $project != - ]] || continue
        for one in ${write//,/ } ${checks//,/ }; do
            [[ $one != - ]] || continue
            mapfile -t files < <(git grep -lE "class ${one%%.*}\b" -- "$project")
            ((${#files[@]})) && { [[ $one != *.* ]] || grep -qF " ${one#*.}" "${files[@]}"; } ||
                { echo "$name: no test $one in $project" >&2; status=1; }
        done
    done < <(table_rows)
    exit $status
)
# Every required check names the workflow file that reports it, and that file has
# the job: a moved one would hide a broken workflow.
required_checks_exist() (
    source "$here/pr-refresh.sh"
    cd "$repo" || exit 1
    ((${#REQUIRED_CHECKS[@]} == 2)) || exit 1
    for required in "${REQUIRED_CHECKS[@]}"; do
        grep -qE "^  ${required%%:*}:" "${required#*:}" || { echo "no job ${required%%:*} in ${required#*:}" >&2; exit 1; }
    done
)
# The folder snapshots (#4898) are no *.tsv files, so they are asked for by name:
# each path, the old single files too, and a generator that a refresh runs.
snapshots_listed() ( # snapshots_listed <folder of the list>
    source "$here/pr-refresh.sh"
    load_tables "$1" || { echo "$TABLES_PROBLEM" >&2; exit 1; }
    status=0
    while read -r name path; do
        [[ $(kind_of "$path") == "$name" ]] || { echo "$path is not $name"; status=1; }
        all_generators | grep -qx "$name" || { echo "no generator $name"; status=1; }
    done <<'PATHS'
parity Majik.Core.Tests/CardData/Definitions/golden/a-card.json
parity Majik.Core.Tests/CardData/Definitions/golden/json-carddef-parity.txt
openapi Majik.Server.Tests/Snapshots/openapi/schemas/A.json
openapi Majik.Server.Tests/Snapshots/openapi.v1.json
PATHS
    exit $status
)
check "the parity and OpenAPI generators are listed" snapshots_listed "$repo/scripts"
for dropped in parity openapi; do
    mkdir -p "$T/no-$dropped"
    grep -v "^$dropped	" "$repo/scripts/generated-tables.tsv" >"$T/no-$dropped/generated-tables.tsv"
    found=$(snapshots_listed "$T/no-$dropped"); code=$?
    check "and that check fails without $dropped" test "$code" == 1
    check "naming it" grep -qx "no generator $dropped" <<<"$found"
done
check "every required check names a workflow file that has its job" required_checks_exist
check "every generated table and switch is in the list" unlisted "$repo"
# record_of <card> <proof of each line>... — a done record as CardRecords.Format
# writes it: the header, the hash row, then a row a line, "-" for a line nothing
# proves. Every record fixture comes from here, and card_records.py --check holds
# them and the repository's own records to one form (356379194).
record_of() {
    local card=$1 line=0 proof
    shift
    printf 'card\tline\tproved by\ttext\n%s\thash\t00\t\n' "$card"
    for proof in "$@"; do
        line=$((line + 1))
        printf '%s\t%s\t%s\tText\n' "$card" "$line" "$proof"
    done
}
records_read() { python3_or_python "$repo/scripts/card_records.py" --check "$1"; }
check "the record reader passes its own cases" python3_or_python "$repo/scripts/card_records.py" --self-test
# The committed records are CardRecords.Format's own output (CardRecordGuardTests):
# a change of that form that the scripts' reader does not know fails here.
check "every committed record is read as the generator writes it" records_read "$repo/Majik.Core/CardData/Records"

# A search that fails is not an empty result.
no_search_no_pass() (
    git() { [[ $1 != grep ]] || return 128; command git "$@"; }
    ! unlisted "$repo"
)
check "a failed switch search is no pass" no_search_no_pass
# A shrink-only allowance is never written by a refresh: a writer deletes the rows
# of cards other pull requests completed. The not-played list is checked all the same.
allowance_checked_never_written() (
    source "$here/pr-refresh.sh"
    load_tables "$repo/scripts" || exit 1
    all_generators | grep -qx wholecardlist || exit 1
    ! all_generators | grep -qx missing-faces || exit 1
    [[ -z $(writers_at 1 ' wholecardlist ')$(writers_at 2 ' wholecardlist ') ]]
)
check "the not-played list is checked and never written" allowance_checked_never_written
# Nor is a merged record that cannot be listed or read "no card completed".
completions_need_git() (
    source "$here/pr-refresh.sh"
    records=$T/records
    git init -q "$records" && git -C "$records" commit -q --allow-empty -m empty || exit 1
    mkdir -p "$records/$RECORDS"
    record_of 'Read Card' family:a >"$records/$RECORDS/read-card.tsv"
    record_of 'Open Card' family:a - >"$records/$RECORDS/open-card.tsv"
    git -C "$records" add -A && git -C "$records" commit -q -m card || exit 1
    [[ $(completed_cards "$records" HEAD HEAD~1 HEAD~1) == 'Read Card' ]] || exit 1
    # The reproduction: a record of "-" lines proves nothing, and a merge that
    # proves its last line is the one that completes it.
    [[ -z $(REPOSITORY=$records complete_record HEAD "$RECORDS/open-card.tsv") ]] || exit 1
    record_of 'Open Card' family:a family:b >"$records/$RECORDS/open-card.tsv"
    git -C "$records" commit -qam proved || exit 1
    [[ $(completed_cards "$records" HEAD HEAD~1 HEAD~1) == 'Open Card' ]] || exit 1
    # A record that is not one is no answer, not "no card".
    printf 'line\t1\tfamily:a\n' >"$records/$RECORDS/open-card.tsv"
    git -C "$records" commit -qam broken || exit 1
    ! completed_cards "$records" HEAD HEAD~1 HEAD~1 || exit 1
    git -C "$records" reset -q --hard HEAD~1 || exit 1
    for failing in diff cat-file; do
        git() { [[ " $* " != *" $failing "* ]] || return 128; command git "$@"; }
        ! completed_cards "$records" HEAD HEAD~1 HEAD~1 || exit 1
    done
)
check "a completed card is named, and a failed git is no pass" completions_need_git
check "the list, .gitattributes and the row merge agree" python3_or_python "$repo/scripts/merge-rows.py" --self-test
check "every generator names tests, a switch and files that exist" generators_exist
definition_forms_listed() (
    source "$here/pr-refresh.sh"
    load_tables "$repo/scripts" || exit 1
    local base='Majik.Core/CardData/Defined/Generated/Card'
    [[ $(kind_of "$base.cs") == definitions && $(kind_of "$base.def.json") == definitions ]]
)
check "both generated definition forms belong to the definitions writer" definition_forms_listed

# -- a fetch of main that another fetch of the same clone crosses (355281653) -----
# The hook runs on the remote's side, after the fetch has read the local ref and
# before it writes it: it moves that ref, once, as the other fetch would.
race=$T/race
git init -q --bare -b main "$race/origin.git"
git init -q -b main "$race/seed"
race_advance() { git -C "$race/seed" commit -q --allow-empty -m "$1" && git -C "$race/seed" push -q "$race/origin.git" main; }
race_advance one
git clone -q "$race/origin.git" "$race/clone"
cat >"$race/hook" <<EOF
#!/bin/sh
if [ ! -e "$race/moved" ]; then
    : >"$race/moved"
    ( unset GIT_DIR; git -C "$race/clone" update-ref refs/remotes/origin/main \\
        "\$(git -C "$race/clone" commit-tree -m elsewhere "\$(git -C "$race/clone" mktree </dev/null)")" )
fi
exec "\$@"
EOF
chmod +x "$race/hook"
printf '[uploadpack]\n\tpackObjectsHook = %s\n' "$(cygpath -m "$race/hook" 2>/dev/null || echo "$race/hook")" >"$race/config"

# race_fetch <remote> — fetch_tips on the clone; prints MERGE_WHAT and the tries refused
race_fetch() (
    source "$here/pr-refresh.sh"
    export GIT_CONFIG_GLOBAL=$race/config
    ROOT=$race/clone URL=$1 LOG=$race/log FETCH_REF=refs/pr-refresh/race TRANSPORT_FAILED=0 MERGE_WHAT=''
    : >"$LOG"
    fetch_tips main
    code=$?
    echo "$MERGE_WHAT"
    exit $code
)
refused() { [[ $(grep -c 'cannot lock ref' "$race/log") == "$1" ]]; }

race_advance two
check "a ref that moved during the fetch is fetched again" race_fetch "$race/origin.git"
check "after one refusal" refused 1
check "and main is the remote's" test "$(git -C "$race/clone" rev-parse refs/remotes/origin/main)" == "$(git -C "$race/seed" rev-parse main)"
race_advance three
: >"$race/clone/.git/refs/remotes/origin/main.lock"
race_fetch "$race/origin.git" >"$race/out"; code=$?
check "a lock that stays is refused as before" test "$code" == 1
check "as a failed fetch of main" grep -qx "could not fetch main" "$race/out"
check "after four tries" refused 4
rm "$race/clone/.git/refs/remotes/origin/main.lock"
race_fetch "$race/nowhere.git" >"$race/out"; code=$?
check "another failure is refused" test "$code" == 1
check "at once" test "$(grep -c '^fatal:.*does not appear to be a git repository' "$race/log")" == 1

# A transfer that git ended because nothing arrived (the workflows set the limit).
stalled() ( # stalled fetch|push <failures> — a git that stands still that often; prints the tries
    source "$here/pr-refresh.sh"
    ROOT=$T URL=nowhere LOG=$T/stalled.log DRY_RUN=0 REFRESH_SLEEP=: left=$2
    : >"$LOG"
    : >"$T/tries"
    git() {
        echo >>"$T/tries"
        (($(wc -l <"$T/tries") > left)) && return 0
        echo "error: RPC failed; curl 28 Operation too slow. Less than 1 bytes/sec transferred the last 60 seconds"
        return 128
    }
    code=0
    if [[ $1 == fetch ]]; then fetch_retry nowhere main || code=$?; else push "$T" main HEAD || code=$?; fi
    echo "$code $(($(wc -l <"$T/tries")))"
)
check "a fetch that stood still is tried again" test "$(stalled fetch 2)" == "0 3"
check "and given up after four tries" test "$(stalled fetch 9)" == "128 4"
check "so is a push" test "$(stalled push 2)" == "0 3"
check "which gives up too" test "$(stalled push 9)" == "128 4"

legacy_registry() (
    source "$here/pr-refresh.sh"
    mkdir -p "$T/legacy"
    awk -F '\t' '!/^#/ {sub(/\t[^\t]*$/, ""); print}' "$repo/scripts/generated-tables.tsv" >"$T/legacy/generated-tables.tsv"
    load_tables "$T/legacy" && [[ $(writers_at 1 ' records ') == records ]]
)
check "an unversioned registry can omit the end column" legacy_registry

bad_registry() ( # bad_registry <message pattern> <registry contents>
    source "$here/pr-refresh.sh"
    mkdir -p "$T/malformed"
    printf '%s\n' "$2" >"$T/malformed/generated-tables.tsv"
    # The first argument supplies the diagnostic pattern.
    # shellcheck disable=SC2053
    ! load_tables "$T/malformed" && [[ $TABLES_PROBLEM == $1 ]]
)
registry_row=$(grep $'^records\t' "$repo/scripts/generated-tables.tsv")
format_one=$'# format: 1\n'
check "format 1 requires the end column" bad_registry '*unsupported column count*records*' "$format_one${registry_row%$'\t'*}"
check "a pipe within a field is rejected" bad_registry '*malformed row*records*' "$format_one${registry_row/Records/Records|extra}"
check "an empty field is rejected" bad_registry '*malformed row*records*' "$format_one${registry_row/MAJIK_UPDATE_CARD_RECORDS/}"
check "a generator name containing whitespace is rejected" bad_registry '*invalid generator name*records*' "$format_one $registry_row"
check "an invalid stage is rejected" bad_registry '*invalid stage*records*' "$format_one${registry_row%$'\t1\t'*}"$'\t9\tpermanent'
check "a repeated version line is rejected" bad_registry '*duplicate format line*' "$format_one$format_one$registry_row"
check "a registry without any rows is rejected" bad_registry '*no rows*' "$format_one"

# ---- stand-ins ----------------------------------------------------------------

cat >"$T/bin/dotnet" <<'EOF'
#!/usr/bin/env bash
# FAKE_DOTNET: fail | nomatch | checkfail (the run with no switch fails) | (a
# generator writes what $FAKE_GH/drift/<switch>/ holds, as the real test would,
# and a run with no switch fails until the tree holds it, as the guard would)
# A "run" is generate-definitions (#2 below): it writes a file for each --card, or
# refuses every card with the reason in $FAKE_GH/refuse.
if [[ $1 == run ]]; then
    shift
    while (($#)) && [[ $1 != generate-definitions ]]; do shift; done
    (($#)) || exit 0
    shift
    while (($#)); do
        if [[ $1 == --card ]]; then
            shift
            echo "generate $1" >>"$FAKE_GH/dotnet-calls"
            if [[ -f $FAKE_GH/refuse ]]; then
                printf 'refused\t%s\t%s\n' "$1" "$(cat "$FAKE_GH/refuse")"
            elif [[ ! -f $FAKE_GH/generates-nothing ]]; then
                mkdir -p Majik.Core/CardData/Defined/Generated
                printf '[CardName(CardName)]\npublic const string CardName = "%s";\n' "$1" >"Majik.Core/CardData/Defined/Generated/${1// /}.cs"
                printf 'written\t%s\n' "$1"
            fi
        fi
        shift
    done
    exit 0
fi
[[ $1 == test ]] || exit 0
# FAKE_DURING: a script to run while the tests run, as the world moves on in a real refresh.
[[ -z ${FAKE_DURING:-} ]] || bash "$FAKE_DURING"
[[ -z ${MAJIK_CATALOG_OUT:-}${MAJIK_CATALOG_EVIDENCE:-} ]] || exit 1
switches=$(compgen -e | grep -E '^MAJIK_(UPDATE|REGEN)_' | sort | tr '\n' ' ')
echo "${switches:-check }$*" >>"$FAKE_GH/dotnet-calls"
# $FAKE_GH/unbuilt: UnbuiltLineGuardTests finds a line the game does not build.
if [[ $* == *UnbuiltLineGuardTests* ]]; then
    echo "unbuilt-guard" >>"$FAKE_GH/dotnet-calls"
    [[ ! -f $FAKE_GH/unbuilt ]] || { echo "  Failed A.UnbuiltLineGuardTests.EveryLineOfAPlayableCard_IsBuilt [1 ms]"; exit 1; }
fi
case ${FAKE_DOTNET:-} in
    fail) echo "  Failed A.GeneratorTests.Writes [1 ms]"; echo "Failed!  - Failed:     1, Passed:     0"; exit 1 ;;
    definitionsfail) [[ -z ${MAJIK_UPDATE_DEFINITIONS:-} ]] || { echo "  Failed A.GeneratedDefinitionGuardTests.EveryGeneratedClass_HasItsFile_AndEveryFileItsClass [1 ms]"; exit 1; } ;;
    nomatch) echo "No test matches the given testcase filter"; exit 0 ;;
    checkfail) [[ -n $switches ]] || { echo "  Failed A.ThreeSeatTableTests.TheUnprovedCount_OnlyFalls [1 ms]"; echo "Failed!  - Failed:     1, Passed:     3"; exit 1; } ;;
esac
if [[ -z $switches && -d $FAKE_GH/drift ]]; then
    while IFS= read -r file; do
        case ${file%%/*} in MAJIK_UPDATE_ZONE_FUNNEL_SITES|MAJIK_UPDATE_UNPROVED_SEATS) continue ;; esac
        diff -q --strip-trailing-cr "$FAKE_GH/drift/$file" "${file#*/}" >/dev/null 2>&1 ||
            { echo "  Failed A.ZoneFunnelScanTests.IsStale [1 ms]"; echo "Failed!  - Failed:     1, Passed:     3"; exit 1; }
    done < <(cd "$FAKE_GH/drift" && find . -type f | sed 's|^\./||')
fi
for switch in $switches; do
    [[ ! -d $FAKE_GH/drift/$switch ]] || cp -r "$FAKE_GH/drift/$switch/." .
    # A writer deletes the files it no longer produces: $FAKE_GH/prune/<switch> lists them.
    [[ ! -f $FAKE_GH/prune/$switch ]] || xargs -r rm -f <"$FAKE_GH/prune/$switch"
done
echo "Passed!  - Failed:     0, Passed:     1, Skipped:     0, Total:     1"
EOF

cat >"$T/bin/gh" <<'EOF'
#!/usr/bin/env bash
# Answers from the files in $FAKE_GH (already in the shape the -q filter gives).
# GH_FORBID: any call is an error, noted in forbidden-calls (a step that must not call GitHub).
[[ -z ${GH_FORBID:-} ]] || { echo "$*" >>"$FAKE_GH/forbidden-calls"; exit 99; }
answer() { [[ ! -f $FAKE_GH/$1 ]] || cat "$FAKE_GH/$1"; }
[[ $2 != --allow-escape-sequences ]] || set -- "$1" "${@:3}"
case "$1 $2" in
    "api --paginate") answer open-ratchet-pr ;;
    "auth setup-git") echo "$*" >>"$FAKE_GH/calls" ;;
    "pr create") echo "$*" >>"$FAKE_GH/calls" ;;
    "api graphql")
        # The enqueue check reads auto-merge back (query autoMergeCheck) and may run the
        # mutation. $FAKE_GH/automerge: "never" (it stays unset), "mutation" (set once the
        # mutation ran), else set at once.
        # dequeuePullRequest notes where the branch of $FAKE_GH/pr stood then;
        # $FAKE_GH/dequeue-fails makes it fail. $FAKE_GH/pr-after is what the pull
        # request reads as from the second read on.
        case "$*" in
            *dequeuePullRequest*)
                [[ ! -f $FAKE_GH/dequeue-fails ]] || exit 1
                branch=$(cut -f4 "$FAKE_GH/pr")
                echo "dequeue $(git -C "$FAKE_ORIGIN" rev-parse "$branch") $*" >>"$FAKE_GH/calls" ;;
            *enablePullRequestAutoMerge*) echo "mutation $*" >>"$FAKE_GH/calls"; : >"$FAKE_GH/mutated" ;;
            *autoMergeCheck*)
                case $(cat "$FAKE_GH/automerge" 2>/dev/null) in
                    never) printf 'PR_node\tunset\n' ;;
                    mutation) [[ -f $FAKE_GH/mutated ]] && printf 'PR_node\tset\n' || printf 'PR_node\tunset\n' ;;
                    *) printf 'PR_node\tset\n' ;;
                esac ;;
            *)
                echo read >>"$FAKE_GH/pr-reads"
                if [[ ${GH_REFUSE:-0} == 1 ]]; then
                    echo 'gh: API rate limit exceeded' >&2
                    exit 1
                fi
                answer pr
                [[ ! -f $FAKE_GH/pr-after ]] || mv "$FAKE_GH/pr-after" "$FAKE_GH/pr" ;;
        esac ;;
    "api "*"runs?head_sha="*) answer head-runs ;;
    "api "*"runs?event=merge_group"*) answer queue-run ;;
    "api "*"/check-runs/"*"/annotations?per_page=100")
        echo "$*" >>"$FAKE_GH/reads"
        check=${2%/annotations*}
        if [[ -f $FAKE_GH/annotations-${check##*/} ]]; then answer "annotations-${check##*/}"; else answer annotations; fi ;;
    "api "*"/check-runs?"*) answer check-runs ;;
    "api "*"/jobs?per_page=1") cat "$FAKE_GH/job-count" ;;  # no file: the read fails
    "api "*"/jobs?"*)
        run=${2%/jobs*}
        if [[ -f $FAKE_GH/jobs-${run##*/} ]]; then answer "jobs-${run##*/}"; else answer jobs; fi ;;
    "api "*"/logs")
        job=${2%/logs}
        if [[ -f $FAKE_GH/log-${job##*/} ]]; then answer "log-${job##*/}"; else answer log; fi ;;
    "pr merge" | "run rerun") echo "$*" >>"$FAKE_GH/calls" ;;
    *) echo "unexpected: gh $*" >&2; exit 1 ;;
esac
EOF
chmod +x "$T/bin/dotnet" "$T/bin/gh"
export PATH="$T/bin:$PATH" FAKE_GH=$T/gh FAKE_ORIGIN=$T/origin.git REFRESH_SLEEP=true

# ---- the repository -----------------------------------------------------------

git init -q --bare -b main "$T/origin.git"
git clone -q "$T/origin.git" "$T/clone" 2>/dev/null
cd "$T/clone" || exit 1
git switch -q -c main 2>/dev/null
mkdir -p tools scripts Majik.Core/CardData/Records Majik.TestSupport
cp "$here/pr-refresh.sh" tools/
# The real list may be empty: the copy under test gets a sample entry.
sed -i '/^FLAKY_TESTS=($/a SampleTests.FailsNowAndThen' tools/pr-refresh.sh
cp "$here/../scripts/merge-rows.py" "$here/../scripts/card_records.py" "$here/../scripts/generated-tables.tsv" scripts/
# Any refresh that invokes this generator is a regression.
cat >scripts/banned-api-baseline.py <<'EOF'
import os
from pathlib import Path
Path(os.environ["FAKE_GH"], "banned-calls").touch()
raise SystemExit("banned-api generation belongs to the scheduled workflow")
EOF
mkdir -p Majik.Core && : >Majik.Core/BannedApiFunnels.tsv
# 356284192 — a generated list with no row columns, and an inventory that lists
# only the cards whose verdict is not the usual one (#6988).
PARTIAL=Majik.Core/CardData/SpellTemplates/PartialTemplateBinds.List.cs
ENTERS=Majik.Core.Api.Tests/DeckCardBehaviour/enters-trigger-inventory.tsv
mkdir -p "$(dirname $PARTIAL)" "$(dirname $ENTERS)"
printf '    @"%s",\n' Abandon Absorb Abstruse Abuna Abzan Academic Accumulate Acrobatic >$PARTIAL
printf '# card\tverdict, only where it is not kept\nApe Card\tduration\nBear Card\tunmeasured\n' >$ENTERS
mkdir -p Majik.Core.Tests/Zones Majik.Core.Tests/Multiplayer Majik.Core.Api.Tests/DeckCoverage
printf '# kind\tfile\tcount\nadd\tA.cs\t2\nadd\tB.cs\t1\n' >Majik.Core.Tests/Zones/zone-funnel-sites.tsv
printf 'deck\tlist\tcard\tcopies\tstatus\tdetail\nBurn\tmain\tBolt\t4\tworks\t\n' >Majik.Core.Api.Tests/DeckCoverage/deck-coverage.tsv
printf 'Wording\tCard\t1\t5\n' >Majik.Core.Tests/Multiplayer/unproved-three-seat-lines.tsv
# A test run of the refresh is a named set and says so; a build needs no reason.
cat >tools/test-slot.sh <<'EOF'
#!/usr/bin/env bash
if [[ $1 == --full ]]; then
    [[ $2 == 'pr-refresh.sh table writers and guards' && $5 == test ]] || exit 2
    shift 2
else
    [[ $3 != test ]] || exit 2
fi
shift
exec "$@"
EOF
chmod +x tools/*.sh
# The record the generator stand-ins rewrite: a_record <proof of its line>.
a_record() { record_of 'A Card' "$1"; }
# The same as drift's printf text, and with CRLF ends.
a_drift() { a_record "$1" | sed 's/\t/\\t/g; s/$/\\n/' | tr -d '\n'; }
a_drift_crlf() { a_record "$1" | sed 's/\t/\\t/g; s/$/\\r\\n/' | tr -d '\n'; }
a_record base >Majik.Core/CardData/Records/a-card.tsv
# A card main already plays, and one whose record there proves nothing.
for card in 'Known Card:known-card:family:a' 'Unproved Card:unproved-card:-'; do
    IFS=: read -r title slug proof <<<"$card"
    record_of "$title" "$proof" >"Majik.Core/CardData/Records/$slug.tsv"
done
printf '# ratchet\tkey\tfrom\tto\twhy\n' >Majik.TestSupport/ratchet-growth.tsv
echo 'class Source { int a = 1; }' >Majik.Core/Source.cs
mkdir -p Majik.Server.Tests/Snapshots && echo base >Majik.Server.Tests/Snapshots/openapi.v1.json
printf '# symbol	file	count
S	a.cs	5
S	b.cs	4
S	c.cs	3
' >Majik.Core/BannedApiBaseline.tsv
printf '*/BannedApiBaseline.tsv merge=majik-rows
Majik.TestSupport/ratchet-growth.tsv merge=majik-rows
' >.gitattributes
# #5828 — exception lists: names, one file with counts, and the list whose
# switch is "manual" (never run here, merged by row like the others).
NOT_YET=Majik.Core.Api.Tests/DeckValidation/characteristics-not-yet.tsv
SITES=Majik.Core.Tests/Effects/effects-on-animated-creatures.tsv
NOCHANGE=Majik.Bot.Tests/FullGameGate/nochange-allow-list.tsv
mkdir -p Majik.Core.Api.Tests/DeckValidation Majik.Core.Tests/Effects Majik.Bot.Tests/FullGameGate
printf '# card, why\nApe\t#1 why\nBear\t#2 why\nCat\t#3 why\nDog\t#4 why\n' >$NOT_YET
printf '# file, sites\nA.cs\t3\nB.cs\t1\n' >$SITES
printf '# signature, category, issue, reason\nAlpha\tDefect\t1\tx\nBravo\tDefect\t2\tx\n' >$NOCHANGE
printf '%s merge=majik-rows\n' $NOT_YET $SITES $NOCHANGE >>.gitattributes
cp "$here/../scripts/"{covering-tests,card_definitions}.py scripts/
: >Majik.Core.Tests/Majik.Core.Tests.csproj
printf '# rows\nMajik.Core/Base.cs\tMajik.Core.Tests\tclass\tBaseTests\t-\tbase\n' >tools/covering-tests.tsv
git add -A
git update-index --chmod=+x tools/test-slot.sh tools/pr-refresh.sh
git commit -qm base
git push -q origin main

branch() { # branch <name> <command>: a pull request branch off the base
    git switch -q -c "$1" main && eval "$2" && git add -A && git commit -qm "$1" && git push -q origin "$1"
    git switch -q main
}
drop() { sed -i "/^$2\t/d" "$1"; } # drop <list> <key>
record() { a_record "$1" >Majik.Core/CardData/Records/a-card.tsv; }
growth() { printf 'r\t%s\t0\t1\twhy\n' "$1" >>Majik.TestSupport/ratchet-growth.tsv; }
branch pr-clean 'echo x >clean.txt'
branch pr-covering "printf 'Majik.Core/Ours.cs\tMajik.Core.Tests\tclass\tOursTests\t-\tpr\n' >>tools/covering-tests.tsv"
branch pr-old-snapshot 'echo theirs >Majik.Server.Tests/Snapshots/openapi.v1.json'
branch pr-generated 'record theirs-pr'
branch pr-rows 'growth b'
branch pr-source 'record theirs-pr; echo "class Source { int a = 2; }" >Majik.Core/Source.cs'
branch pr-fail 'record theirs-pr'
branch pr-nomatch 'record theirs-pr'
branch pr-no-writer 'sed -i "/^records\t/s/CardRecordGuardTests\.EveryCardWithADefinition_HasItsRecord_AndTheRecordIsCurrent/-/" scripts/generated-tables.tsv'
branch pr-new-format 'sed -i "s/^# format: .*/# format: 99/" scripts/generated-tables.tsv'
branch pr-extra-column 'sed -i "/^records\t/s/\$/\textra/" scripts/generated-tables.tsv'
branch pr-no-registry 'git rm -q scripts/generated-tables.tsv'
branch pr-dry 'record theirs-pr'
branch pr-auto 'echo y >auto.txt'
branch pr-broken 'echo z >broken.txt'
branch pr-docs 'mkdir docs && echo notes >docs/notes.md'
for name in partial partial-worse; do branch "pr-$name" 'sed -i "/Accumulate/d" $PARTIAL'; done
for name in enters-new enters-worse enters-known covers-new proof judge-old; do branch "pr-$name" "echo $name >$name.txt"; done
branch pr-judge-crash 'sed -i "/^coverage\t.*deck-coverage/s/\t3\t5!works/\tthree\t5!works/" scripts/generated-tables.tsv'
# Each branch drops (or lowers) its own entry; main drops the neighbours below.
branch pr-lists 'drop $NOT_YET Bear; sed -i "s/^A.cs\t3/A.cs\t2/" $SITES; drop $NOCHANGE Bravo'
branch pr-lists-add 'sed -i "s/^Bear\t#2 why$/Bear\t#2 why\nBee\t#9 new/" $NOT_YET'
branch pr-lists-rows 'drop $NOT_YET Bear'
branch pr-lists-same 'sed -i "s/^Ape\t#1 why/Ape\t#7 theirs/" $NOT_YET'
for name in drift raise worse checkfail current none opt-out definitions definitions-fail; do branch "pr-$name" "echo $name >$name.txt"; done

record from-main
growth a
drop $NOT_YET Cat
sed -i "s/^Ape\t#1 why/Ape\t#8 ours/" $NOT_YET
sed -i "s/^A.cs\t3/A.cs\t2/" $SITES
drop $NOCHANGE Alpha
sed -i "/Absorb/d" $PARTIAL
echo 'class Source { int a = 3; }' >Majik.Core/Source.cs
git rm -q Majik.Server.Tests/Snapshots/openapi.v1.json
mkdir -p Majik.Server.Tests/Snapshots/openapi && echo main >Majik.Server.Tests/Snapshots/openapi/document.json
printf 'Majik.Core/Theirs.cs\tMajik.Core.Tests\tclass\tTheirsTests\t-\tpr\n' >>tools/covering-tests.tsv
git add -A Majik.Server.Tests
git commit -qam 'main moves' && git push -q origin main
main_before=$(git rev-parse main)

# ---- checks --------------------------------------------------------------------

run() { OUT=$(tools/pr-refresh.sh "$@" 2>"$T/stderr"); CODE=$?; echo "     > $OUT"; }
line() { [[ $OUT == $1 ]]; }
tip() { git -C "$T/origin.git" rev-parse "$1"; }
file() { git -C "$T/origin.git" show "$1:$2"; }
untouched() { [[ $(tip "$1") == "$(git rev-parse "$1")" ]]; }
merged() { git -C "$T/origin.git" merge-base --is-ancestor "$main_before" "$1"; }
no_leftovers() { [[ $(git worktree list | wc -l) == 1 && -z $(git for-each-ref refs/pr-refresh) && -z $(ls "$TMPDIR" | grep -v logs) ]]; }

run --branch pr-clean
check "a clean merge is pushed" line "REFRESHED pr-clean*"
check "it holds main" merged pr-clean

run --branch pr-covering
check "rows appended to the old covering-tests table on both sides need no agent" line "RE*ED pr-covering*"
check "the old table is main's again" test "$(file pr-covering tools/covering-tests.tsv)" == "$(git show main:tools/covering-tests.tsv)"
check "and the branch's row is in the branch's own file" \
    test "$(file pr-covering tools/covering-tests/pr-covering.tsv | cut -f4)" == "OursTests"
check "it holds main" merged pr-covering

# drift <switch> <path> <printf text>: what that generator writes from now on
drift() { mkdir -p "$FAKE_GH/drift/$1/$(dirname "$2")"; printf "$3" >"$FAKE_GH/drift/$1/$2"; }
no_drift() { rm -rf "$FAKE_GH/drift" "$FAKE_GH/prune" "$FAKE_GH/dotnet-calls" "$FAKE_GH/banned-calls"; }
ZONES=Majik.Core.Tests/Zones/zone-funnel-sites.tsv
RECORD=Majik.Core/CardData/Records/a-card.tsv
COVERAGE=Majik.Core.Api.Tests/DeckCoverage/deck-coverage.tsv
SEATS=Majik.Core.Tests/Multiplayer/unproved-three-seat-lines.tsv
listed_switches() { awk -F'\t' '!/^#/ && $4 !~ /^(manual|ratchet|count|total)$/ && $5 ~ /^MAJIK_/ {print $5}' scripts/generated-tables.tsv | sort -u; }
ran_switches() { grep -ohE 'MAJIK_(UPDATE|REGEN)_[A-Z_]+' "$FAKE_GH/dotnet-calls" | sort -u; }

no_drift
drift MAJIK_UPDATE_CARD_RECORDS $RECORD "$(a_drift regenerated)"
drift MAJIK_UPDATE_ZONE_FUNNEL_SITES $ZONES '# kind\tfile\tcount\r\nadd\tA.cs\t1\r\n'
drift MAJIK_UPDATE_UNPROVED_SEATS $SEATS ''
run --branch pr-drift
check "a table that drifted with no conflict is regenerated" line "REGENERATED pr-drift*"
check "and the line names the rewritten record" line "*Records/a-card.tsv*"
check "a counted allowance is unchanged" test "$(file pr-drift $ZONES)" == "$(file main $ZONES)"
check "the unproved allowance is unchanged" test "$(file pr-drift $SEATS)" == "$(file main $SEATS)"
check "every refreshable switch was run" test "$(ran_switches)" == "$(listed_switches)"
check "the banned-API generator was not called" test ! -f "$FAKE_GH/banned-calls"
check "definitions have their own run before the records" grep -q '^MAJIK_UPDATE_DEFINITIONS test .*GeneratedDefinitionGuardTests' <<<"$(grep '^MAJIK_' "$FAKE_GH/dotnet-calls" | head -1)"
check "the guards ran again with no switch" grep -q '^check .*EffectsOnAnimatedCreaturesGuardTests' "$FAKE_GH/dotnet-calls"

# The writing test runs generate-definitions --existing (#5893).
no_drift
DEFINITION=Majik.Core/CardData/Defined/Generated/A.cs
drift MAJIK_UPDATE_DEFINITIONS $DEFINITION 'class A { }\n'
run --branch pr-definitions
check "a generated definition that drifted is rewritten" line "REGENERATED pr-definitions*"
check "and pushed" test "$(file pr-definitions $DEFINITION)" == 'class A { }'

no_drift
FAKE_DOTNET=definitionsfail run --regenerate --branch pr-definitions-fail
check "a failing definition generator needs an agent" line "NEEDS-AGENT pr-definitions-fail *GeneratedDefinitionGuardTests*"
check "the branch is untouched" untouched pr-definitions-fail

no_drift
drift MAJIK_UPDATE_DECK_COVERAGE $COVERAGE 'deck\tlist\tcard\tcopies\tstatus\tdetail\nBurn\tmain\tBolt\t4\tcannot be cast\t\n'
run --branch pr-worse
check "a card that got worse needs an agent" line "NEEDS-AGENT pr-worse *regression*Bolt*"
check "the branch is untouched" untouched pr-worse

no_drift
FAKE_DOTNET=checkfail run --branch pr-checkfail
check "a guard that fails after regeneration needs an agent" line "NEEDS-AGENT pr-checkfail *TheUnprovedCount_OnlyFalls*"
check "the branch is untouched" untouched pr-checkfail

no_drift
run --branch pr-none
check "nothing drifted: a plain refresh" line "REFRESHED pr-none*"
check "the guards were asked" grep -q '^check .*EffectsOnAnimatedCreaturesGuardTests' "$FAKE_GH/dotnet-calls"
check "and no generator ran" test -z "$(ran_switches)"

no_drift
run --branch pr-docs
check "a branch of documents only is merged" line "REFRESHED pr-docs*"
check "with nothing built or tested" test ! -f "$FAKE_GH/dotnet-calls" -a ! -f "$FAKE_GH/banned-calls"

no_drift
run --no-regenerate --branch pr-opt-out
check "--no-regenerate only merges" line "REFRESHED pr-opt-out*"
check "and runs no generator" test ! -f "$FAKE_GH/dotnet-calls"

no_drift
run --branch pr-current
drift MAJIK_UPDATE_CARD_RECORDS $RECORD "$(a_drift regenerated)"
run --branch pr-current
check "an up to date branch is left alone" line "SKIPPED pr-current (up to date with main)"
run --regenerate --branch pr-current
check "--regenerate rewrites an up to date branch" line "REGENERATED pr-current*"
check "in a signed commit" grep -q 'Signed-off-by: Tester' <<<"$(git -C "$T/origin.git" log -1 --format=%B pr-current)"

no_drift
drift MAJIK_UPDATE_CARD_RECORDS Majik.Core/CardData/Records/a-card.tsv "$(a_drift_crlf regenerated)"
run --branch pr-generated
check "a conflict in a generated file is regenerated" line "REGENERATED pr-generated*"
check "the pushed record is the regenerated one, with LF" \
    test "$(file pr-generated Majik.Core/CardData/Records/a-card.tsv | od -c)" == "$(a_record regenerated | od -c)"
check "the record generator ran" grep -q 'CardRecordGuardTests.EveryCardWithADefinition' "$FAKE_GH/dotnet-calls"
check "the merge commit is signed off" grep -q 'Signed-off-by: Tester' <<<"$(git -C "$T/origin.git" log -1 --format=%B pr-generated)"
check "it holds main" merged pr-generated

no_drift
run --branch pr-rows
check "rows of a hand-kept table are merged by row" line "REGENERATED pr-rows*"
check "both rows are there" test "$(file pr-rows Majik.TestSupport/ratchet-growth.tsv | grep -c '^r')" == 2

# ---- what the regeneration judge stops, and what it does not (356284192) --------
# A card the branch adds to the deck coverage, working: rewritten, so judged.
MORE_COVERAGE='deck\tlist\tcard\tcopies\tstatus\tdetail\nBurn\tmain\tBolt\t4\tworks\t\nBurn\tmain\tSpike\t4\tworks\t\n'
# #7061 — the branch and main each removed an entry of the partial-binds list,
# a table with no row columns: the judge crashed and the refresh said "regression".
no_drift
run --branch pr-partial
check "both sides removing entries of a list with no row columns is no regression" line "RE*ED pr-partial*"
check "both entries stay removed" test "$(file pr-partial $PARTIAL | grep -cE 'Absorb|Accumulate')" == 0

no_drift
drift MAJIK_UPDATE_DECK_COVERAGE $COVERAGE 'deck\tlist\tcard\tcopies\tstatus\tdetail\nBurn\tmain\tBolt\t4\tcannot be cast\t\n'
run --branch pr-partial-worse
check "the other tables of that run are still judged" line "NEEDS-AGENT pr-partial-worse *regression*Bolt*"
check "the branch is untouched" untouched pr-partial-worse

# #7033, #7034 — cards the branch made playable get their first row.
no_drift
drift MAJIK_UPDATE_ENTERS_INVENTORY $ENTERS '# card\tverdict, only where it is not kept\nAnarchist\tunmeasured\nApe Card\tduration\nBear Card\tunmeasured\nCloud of Faeries\tno-effect\nUnproved Card\tno-effect\n'
run --branch pr-enters-new
check "a new row of an inventory of exceptions is no regression" line "REGENERATED pr-enters-new*"
check "and is pushed" grep -q 'Cloud of Faeries' <<<"$(file pr-enters-new $ENTERS)"

no_drift
drift MAJIK_UPDATE_ENTERS_INVENTORY $ENTERS '# card\tverdict, only where it is not kept\nApe Card\tno-effect\nBear Card\tunmeasured\n'
run --branch pr-enters-worse
check "a listed card that turns worse still needs an agent" line "NEEDS-AGENT pr-enters-worse *regression*Ape Card no-effect*"
check "the branch is untouched" untouched pr-enters-worse

# A card main already plays had the usual verdict: a row now is a turn for the worse.
no_drift
drift MAJIK_UPDATE_ENTERS_INVENTORY $ENTERS '# card\tverdict, only where it is not kept\nApe Card\tduration\nBear Card\tunmeasured\nKnown Card\tno-effect\n'
run --branch pr-enters-known
check "a card that was already playable and gains a row needs an agent" line "NEEDS-AGENT pr-enters-known *regression*Known Card no-effect*"
check "the branch is untouched" untouched pr-enters-known

no_drift
drift MAJIK_UPDATE_DECK_COVERAGE $COVERAGE 'deck\tlist\tcard\tcopies\tstatus\tdetail\nBurn\tmain\tBolt\t4\tworks\t\nBurn\tmain\tSpike\t4\tcannot be cast\t\n'
run --branch pr-covers-new
check "a new deck card that does not work still needs an agent" line "NEEDS-AGENT pr-covers-new *regression*Spike*"
check "the branch is untouched" untouched pr-covers-new

no_drift
drift MAJIK_UPDATE_CARD_RECORDS $RECORD "$(a_drift -)"
run --branch pr-proof
check "a lost proof still needs an agent" line "NEEDS-AGENT pr-proof *regression*a-card*"
check "the branch is untouched" untouched pr-proof

no_drift
drift MAJIK_UPDATE_DECK_COVERAGE $COVERAGE "$MORE_COVERAGE"
run --branch pr-judge-crash
check "a judge that crashes is named as a crash, with its error" line "NEEDS-AGENT pr-judge-crash *judge crashed*ValueError*"
check "and not as a regression" test "$OUT" == "${OUT/shows a regression/}"
check "the branch is untouched" untouched pr-judge-crash

# A tree from before this fix: its merge-rows.py prints rows, then raises, with exit 1.
no_drift
git switch -q pr-judge-old
printf '#!/usr/bin/env python3\nimport sys\nif "--worse" in sys.argv:\n    print("a.tsv: half a list", flush=True)\n    raise ValueError("old judge")\n' >scripts/merge-rows.py
git commit -qam 'an older judge' && git push -q origin pr-judge-old && git switch -q main
drift MAJIK_UPDATE_DECK_COVERAGE $COVERAGE "$MORE_COVERAGE"
run --branch pr-judge-old
check "the crash of an older judge is no regression either" line "NEEDS-AGENT pr-judge-old *judge crashed*ValueError: old judge*"

# A raised ceiling: no refresh writes a count table, so the judge is asked directly.
judge() { python3_or_python scripts/merge-rows.py --worse main main main <<<"$1"; }
cp $ZONES "$T/zones.kept"
sed -i 's/^add\tB.cs\t1/add\tB.cs\t3/' $ZONES
raised=$(judge $ZONES); code=$?
check "a raised ceiling is still worse" test "$code $(grep -c 'B.cs' <<<"$raised")" == "1 1"
cp "$T/zones.kept" $ZONES

# ---- exception lists (#5828) ----------------------------------------------------

entries() { file "$1" "$2" | grep -v '^#' | cut -f1,2 | tr '\t\n' '= ' ; }

no_drift
run --branch pr-lists
check "branches that drop different entries of a list merge without an agent" line "REGENERATED pr-lists"
check "both entries stay removed, the neighbours too" test "$(entries pr-lists $NOT_YET)" == "Ape=#8 ours Dog=#4 why "
check "a count both sides lowered alike keeps it" test "$(entries pr-lists $SITES)" == "A.cs=2 B.cs=1 "
check "a list with a manual switch merges by row too" test -z "$(entries pr-lists $NOCHANGE)"
check "it holds main" merged pr-lists
check "the lists' guard classes ran" grep -q '^check .*EffectsOnAnimatedCreaturesGuardTests' "$FAKE_GH/dotnet-calls"
check "and no allow-list was rewritten" test -z "$(grep NOCHANGE "$FAKE_GH/dotnet-calls")"

no_drift
run --branch pr-lists-add
check "an entry added between two others, one of which main changed or removed, merges too" line "REGENERATED pr-lists-add*"
check "and the list stays sorted" test "$(entries pr-lists-add $NOT_YET)" == "Ape=#8 ours Bear=#2 why Bee=#9 new Dog=#4 why "

run --rows-only pr-lists-rows
check "the merge CI does after a push to main takes the lists too" line "REFRESHED pr-lists-rows (rows merged: $NOT_YET)*"
check "with the removal kept" test "$(entries pr-lists-rows $NOT_YET)" == "Ape=#8 ours Dog=#4 why "

run --branch pr-lists-same
check "the same entry changed on both sides still needs an agent" line "NEEDS-AGENT pr-lists-same *$NOT_YET*"
check "the branch is untouched" untouched pr-lists-same

run --branch pr-source
check "a source conflict needs an agent" line "NEEDS-AGENT pr-source *Majik.Core/Source.cs*"
check "and lists every conflicted path" line "*Records/a-card.tsv*"
check "exit code 1" test "$CODE" == 1
check "the branch is untouched" untouched pr-source

FAKE_DOTNET=fail run --branch pr-fail
check "a failing generator needs an agent" line "NEEDS-AGENT pr-fail *regeneration failed*"
check "the branch is untouched" untouched pr-fail

FAKE_DOTNET=nomatch run --branch pr-nomatch
check "a generator filter that matches nothing is a failure" line "NEEDS-AGENT pr-nomatch *"
check "the branch is untouched" untouched pr-nomatch

no_drift
run --regenerate --branch pr-no-writer
check "a wanted generator with no writing row fails even when other generators match" test "$CODE" == 1
check "the failure names the registry, stage and missing generator" line "NEEDS-AGENT pr-no-writer *generated-tables.tsv*stage 1 (missing: records)*"
check "no other table tests ran for a stage with a missing writer" test -z "$(grep -v MAJIK_UPDATE_DEFINITIONS "$FAKE_GH/dotnet-calls")"
check "the branch is untouched" untouched pr-no-writer

no_drift
run --regenerate --branch pr-new-format
check "a newer registry format fails the refresh" test "$CODE" == 1
check "the failure reports the format in the tree being refreshed" line "NEEDS-AGENT pr-new-format *generated-tables.tsv uses format 99*"
check "no table tests ran" test ! -f "$FAKE_GH/dotnet-calls"
check "the banned-API generator did not run" test ! -f "$FAKE_GH/banned-calls"
check "the branch is untouched" untouched pr-new-format

run --regenerate --branch pr-extra-column
check "a registry with an extra column fails the refresh" test "$CODE" == 1
check "the failure names the row with the wrong width" line "NEEDS-AGENT pr-extra-column *unsupported column count*records*"
check "the branch is untouched" untouched pr-extra-column

run --regenerate --branch pr-no-registry
check "a missing registry fails without falling back to the calling tree" test "$CODE" == 1
check "the failure names the missing registry" line "NEEDS-AGENT pr-no-registry *could not read scripts/generated-tables.tsv*"
check "the branch is untouched" untouched pr-no-registry

run --dry-run --branch pr-dry
check "a dry run says what it would do" line "REGENERATED pr-dry (dry run*"
check "and pushes nothing" untouched pr-dry

no_drift
run --branch main
check "main is never pushed to" line "SKIPPED main *"

# pr <state> <branch> <mergeable> <merge queue entry or -> <auto-merge> <last removal reason>
pr() {
    rm -f "$FAKE_GH"/{calls,reads,pr-reads,forbidden-calls,head-runs,queue-run,jobs,log,annotations,check-runs,job-count,automerge,mutated,dequeue-fails,pr-after}
    rm -f "$FAKE_GH"/{annotations,jobs,log}-*
    printf '%s\tfalse\tmain\t%s\t%s\t%s\t%s\t%s\t%s\tPR_node\n' "$1" "$2" "$(tip "$2")" "$3" "$4" "$5" "$6" >"$FAKE_GH/pr"
}
queue_runs() { # queue_runs <conclusion> <latest id> [earlier id ...]
    local conclusion=$1 id
    shift
    for id; do printf '%s\t%s\n' "$id" "$conclusion"; done >"$FAKE_GH/queue-run"
}
failed_run() { # failed_run <test name>...: the head's CI failed on these tests
    printf '111\tCI\tcompleted\tfailure\t1\t.github/workflows/ci.yml\n' >"$FAKE_GH/head-runs"
    printf 'build-test\ndco\n' >"$FAKE_GH/check-runs"
    printf '222\tapi-tests\tfailure\n333\tbuild-test\tfailure\n' >"$FAKE_GH/jobs"
    local name
    for name in "$@"; do printf '2026-01-01T00:00:00.0Z   Failed %s [3 s]\r\n' "$name"; done >"$FAKE_GH/log"
    printf '2026-01-01T00:00:00.0Z      Failed: %s\r\n' $# >>"$FAKE_GH/log"
}
FLAKY='Majik.Core.Tests.Sample.SampleTests.FailsNowAndThen'
called() { grep -q -- "$1" "$FAKE_GH/calls"; }
not_called_mutation() { ! grep -q '^mutation ' "$FAKE_GH/calls"; }
not_called() { [[ ! -f $FAKE_GH/calls ]]; }

pr OPEN pr-auto MERGEABLE - true -
run 7
check "a pull request with auto-merge is refreshed and re-enqueued" line "REFRESHED 7 (re-enqueued)"
check "through the queue only, with no strategy of its own" called '^pr merge 7 -R .* --auto$'

# Auto-merge must be set afterwards (#173): "gh pr merge --auto" can print that the
# queue sets the strategy and set nothing, as on two pull requests on 2026-12-09.
pr OPEN pr-auto MERGEABLE - true -
echo mutation >"$FAKE_GH/automerge"
run 7
check "auto-merge unset after gh pr merge: the mutation is tried" called '^mutation '
check "and then it counts as re-enqueued" line "SKIPPED 7 (up to date with main; re-enqueued)"
pr OPEN pr-auto MERGEABLE - true -
echo mutation >"$FAKE_GH/automerge"
run --regenerate 7
check "--regenerate on an up to date branch says its tables were rebuilt and matched" line "SKIPPED 7 (up to date with main; tables regenerated from the tree, nothing to rewrite; re-enqueued)"
pr OPEN pr-auto MERGEABLE - true -
echo never >"$FAKE_GH/automerge"
run 7
check "auto-merge that stays unset is reported as a failure" line "SKIPPED 7 (up to date with main; re-enqueue failed, auto-merge is still unset*"
check "the mutation was tried twice" test "$(grep -c '^mutation ' "$FAKE_GH/calls")" == 2
pr OPEN pr-auto MERGEABLE - true -
run 7
check "auto-merge that took needs no mutation" not_called_mutation

pr OPEN pr-auto MERGEABLE - true -
failed_run "$FLAKY"
run --rerun-flaky 7
check "a known flaky failure is run again" line "RERAN 7 *"
check "only the failed jobs" called '^run rerun 111 --failed'

pr OPEN pr-auto MERGEABLE - false -
failed_run "$FLAKY" Majik.Core.Tests.Rules.RealTests.Breaks
run --rerun-flaky 7
check "a real failure beside a flaky one needs an agent" line "NEEDS-AGENT 7 failed:*RealTests.Breaks*"
check "nothing is re-run or enqueued" not_called

pr OPEN pr-auto MERGEABLE - false -
failed_run "$FLAKY"
printf '2026-01-01T00:00:00.0Z      Failed: 2\n' >>"$FAKE_GH/log"
run --rerun-flaky 7
check "more failures than names read is not flaky" line "NEEDS-AGENT 7 *"

pr OPEN pr-auto MERGEABLE - false failed_checks
queue_runs failure 111
printf '222\tapi-tests\tfailure\n' >"$FAKE_GH/jobs"
printf '2026-01-01T00:00:00.0Z   Failed A.RealTests.Breaks [1 ms]\n2026-01-01T00:00:00.0Z      Failed: 1\n' >"$FAKE_GH/log"
run 7
check "dropped by the queue on a real failure needs an agent" line "NEEDS-AGENT 7 failed in the merge queue:*"
check "and is not enqueued again" not_called

pr OPEN pr-auto MERGEABLE - false failed_checks
queue_runs failure 111
printf '222\tbot-server-gate\tfailure\n' >"$FAKE_GH/jobs"
printf '2026-01-01T00:00:00.0Z   Failed %s [3 s]\n2026-01-01T00:00:00.0Z      Failed: 1\n' "$FLAKY" >"$FAKE_GH/log"
run 7
check "dropped by the queue on a flaky test is enqueued again" line "RERAN 7 (merge queue:*re-enqueued)"

rm -f "$FAKE_GH/calls"
queue_runs failure 111 110 109
run 7
check "a flaky test that failed in the queue 3 times needs an agent" line "NEEDS-AGENT 7 failed in the merge queue:*failed 3 times*"
check "and is not enqueued again" not_called

# A leg that ran into its time limit (Majik-Gaming/majik#6111): the job is cancelled,
# no test failed, and GitHub puts one annotation on its check run. That is a re-run,
# as a known flaky failure is; a job cancelled by a newer push has no such annotation.
LIMIT_NOTE='The job has exceeded the maximum execution time of 12m0s'
limit_run() { # limit_run <annotation text>: the head's CI lost its core-tests (engine) leg
    printf '111\tCI\tcompleted\tfailure\t1\t.github/workflows/ci.yml\n' >"$FAKE_GH/head-runs"
    printf 'build-test\ndco\n' >"$FAKE_GH/check-runs"
    printf '222\tcore-tests (engine)\tcancelled\n333\tbuild-test\tfailure\n' >"$FAKE_GH/jobs"
    printf '%s\n' "$1" >"$FAKE_GH/annotations"
}
pr OPEN pr-auto MERGEABLE - true -
limit_run "$LIMIT_NOTE"
run --rerun-flaky 7
check "a leg cancelled at its time limit is run again" line "RERAN 7 (core-tests (engine) (time limit)*"
check "only the failed jobs" called '^run rerun 111 --failed'
check "its annotations were read once" test "$(grep -c '/check-runs/222/annotations' "$FAKE_GH/reads")" == 1

pr OPEN pr-auto MERGEABLE - true -
limit_run "$LIMIT_NOTE"
printf '111\tCI\tcompleted\tcancelled\t1\t.github/workflows/ci.yml\n' >"$FAKE_GH/head-runs"
run --rerun-flaky 7
check "a timed-out leg is retried when GitHub cancels the entire workflow" line "RERAN 7 (core-tests (engine) (time limit)*"

pr OPEN pr-auto MERGEABLE - false -
limit_run "The run was canceled by @someone."
run --rerun-flaky 7
check "a leg cancelled for another reason is a failure" line "NEEDS-AGENT 7 failed:*core-tests (engine)*"
check "and nothing is re-run or enqueued" not_called

pr OPEN pr-auto MERGEABLE - false -
limit_run 'The operation was canceled.'
printf '111\tCI\tcompleted\tcancelled\t1\t.github/workflows/ci.yml\n' >"$FAKE_GH/head-runs"
run --rerun-flaky 7
check "an ordinary workflow cancellation keeps the cancelled verdict" line "SKIPPED 7 (up to date; its CI run was cancelled)"
check "and the cancelled workflow is left alone" not_called

pr OPEN pr-auto MERGEABLE - false -
limit_run "$LIMIT_NOTE"
printf '222\tcore-tests (engine)\tcancelled\n223\tapi-tests\tfailure\n333\tbuild-test\tfailure\n' >"$FAKE_GH/jobs"
printf '2026-01-01T00:00:00.0Z   Failed A.RealTests.Breaks [3 s]\n2026-01-01T00:00:00.0Z      Failed: 1\n' >"$FAKE_GH/log-223"
run --rerun-flaky 7
check "a time limit beside a real failure needs an agent" line "NEEDS-AGENT 7 failed:*RealTests.Breaks*"

pr OPEN pr-auto MERGEABLE - false -
limit_run "$LIMIT_NOTE"
printf '2026-01-01T00:00:00.0Z   Failed A.RealTests.Breaks [3 s]\n' >"$FAKE_GH/log"
run --rerun-flaky 7
check "a failure in the timed-out job itself needs an agent" line "NEEDS-AGENT 7 failed:*RealTests.Breaks*"
check "the job with the failed test is left alone" not_called

pr OPEN pr-auto MERGEABLE - false -
limit_run "$LIMIT_NOTE"
printf '2026-01-01T00:00:00.0Z   FAIL  a check of a script suite\n' >"$FAKE_GH/log"
run --rerun-flaky 7
check "a FAIL line of a script suite in the timed-out job needs an agent" line "NEEDS-AGENT 7 failed:*core-tests (engine)*"
check "and it is not re-run" not_called

pr OPEN pr-auto MERGEABLE - true -
limit_run "$LIMIT_NOTE"
printf '111\tCI\tcompleted\tfailure\t3\t.github/workflows/ci.yml\n' >"$FAKE_GH/head-runs"
run --rerun-flaky 7
check "a leg that hit its time limit on the third attempt needs an agent" line "NEEDS-AGENT 7 failed:*(failed 3 times)*"
check "and is not run again" not_called

# A guards leg stops its own run before the limit (#6058): the job fails, no test is named.
pr OPEN pr-auto MERGEABLE - true -
limit_run 'guards-core exceeded the build and test deadline. This is a timeout, not a test failure.'
printf '222\tbot-server-gate (guards-core)\tfailure\n333\tbuild-test\tfailure\n' >"$FAKE_GH/jobs"
printf '2026-01-01T00:00:00.0Z   Build succeeded.\n' >"$FAKE_GH/log"
run --rerun-flaky 7
check "a guards leg that stopped at its own deadline is run again" line "RERAN 7 (bot-server-gate (guards-core) (time limit)*"
pr OPEN pr-auto MERGEABLE - false -
limit_run 'guards-other exceeded the build and test deadline. This is a timeout, not a test failure.'
printf '222\tbot-server-gate (guards-other)\tfailure\n333\tbuild-test\tfailure\n' >"$FAKE_GH/jobs"
printf '2026-01-01T00:00:00.0Z Failed!  - Failed:   1, Passed:   3\n' >"$FAKE_GH/log"
run --rerun-flaky 7
check "a failed guard project before the deadline needs an agent" line "NEEDS-AGENT 7 failed:*bot-server-gate (guards-other)*"
check "the guard failure is left alone" not_called

pr OPEN pr-auto MERGEABLE - false -
limit_run 'error CS1002: ; expected'
printf '222\tbot-server-gate (tests)\tfailure\n333\tbuild-test\tfailure\n' >"$FAKE_GH/jobs"
printf '2026-01-01T00:00:00.0Z   error CS1002\n' >"$FAKE_GH/log"
run --rerun-flaky 7
check "a failed leg with no test and no time note is a failure" line "NEEDS-AGENT 7 failed:*bot-server-gate (tests)*"

pr OPEN pr-auto MERGEABLE - false failed_checks
queue_runs cancelled 111
printf '222\tcore-tests (engine)\tcancelled\n333\tbuild-test\tfailure\n' >"$FAKE_GH/jobs"
printf '%s\n' "$LIMIT_NOTE" >"$FAKE_GH/annotations"
run 7
check "dropped by the queue on a time limit is enqueued again" line "RERAN 7 (merge queue: core-tests (engine) (time limit); re-enqueued)"

pr OPEN pr-auto MERGEABLE - false failed_checks
queue_runs cancelled 111 110 109
printf '222\tcore-tests (engine)\tcancelled\n333\tbuild-test\tfailure\n' >"$FAKE_GH/jobs"
printf '%s\n' "$LIMIT_NOTE" >"$FAKE_GH/annotations"
run 7
check "a time limit in the queue 3 times needs an agent" line "NEEDS-AGENT 7 failed in the merge queue:*failed 3 times*"
check "and is not enqueued again" not_called

pr OPEN pr-auto MERGEABLE - false failed_checks
queue_runs cancelled 111 110 109
printf '222\tcore-tests (engine)\tcancelled\n333\tbuild-test\tfailure\n' >"$FAKE_GH/jobs"
printf '224\tcore-tests (engine)\tcancelled\n' >"$FAKE_GH/jobs-110"
printf 'The run was canceled by @someone.\n' >"$FAKE_GH/annotations-224"
printf '%s\n' "$LIMIT_NOTE" >"$FAKE_GH/annotations"
run 7
check "an earlier manual cancellation is not one of the three tries" line "RERAN 7 (merge queue: core-tests (engine) (time limit); re-enqueued)"

pr OPEN pr-auto MERGEABLE - false failed_checks
queue_runs cancelled 111
printf '222\tcore-tests (engine)\tcancelled\n' >"$FAKE_GH/jobs"
printf 'The run was canceled by @someone.\n' >"$FAKE_GH/annotations"
run 7
check "a manual queue cancellation is left alone" line "SKIPPED 7 (merge queue CI was cancelled)"
check "and is not enqueued again" not_called

pr OPEN pr-auto MERGEABLE - false manual
run 7
check "taken out of the queue by hand is not enqueued again" line "SKIPPED 7 (up to date with main)"
check "nothing is called" not_called

pr OPEN pr-auto MERGEABLE - false dequeued
run 7
check "nor is a removal reason the script does not know" not_called

# Up to date with main, and CI failed only on generated tables: regenerate.
no_drift
pr OPEN pr-current MERGEABLE - false -
failed_run Majik.Core.Tests.Zones.ZoneFunnelScanTests.NoNewSiteGoesAroundTheZoneFunnel
run 7
check "a rise in a ratchet is a real failure" line "NEEDS-AGENT 7 failed:*ZoneFunnelScanTests*"
check "refresh did not run a ratchet writer" test ! -f "$FAKE_GH/dotnet-calls"
no_drift

# Dropped by the queue because a generated table drifted in the merged tree (#173):
# regenerate and enqueue again; any other failure beside it is the agent's.
no_drift
pr OPEN pr-current MERGEABLE - false failed_checks
queue_runs failure 111
printf '222\tcore-tests\tfailure\n' >"$FAKE_GH/jobs"
printf '2026-01-01T00:00:00.0Z   Failed Majik.Core.Tests.CardData.UncalledOverloadGuardTests.NoCardGetsLess [1 ms]\n2026-01-01T00:00:00.0Z      Failed: 1\n' >"$FAKE_GH/log"
drift MAJIK_UPDATE_UNCALLED_OVERLOADS Majik.Core/CardData/uncalled-overload-losses.tsv 'Some Card\n'
run 7
check "a merge queue failure on a generated table alone is regenerated" line "REGENERATED 7 (re-enqueued)*"
check "and enqueued again" called '^pr merge 7 '
no_drift
pr OPEN pr-current MERGEABLE - false failed_checks
queue_runs failure 111
printf '222\tcore-tests\tfailure\n' >"$FAKE_GH/jobs"
printf '2026-01-01T00:00:00.0Z   Failed Majik.Core.Tests.CardData.UncalledOverloadGuardTests.NoCardGetsLess [1 ms]\n2026-01-01T00:00:00.0Z      Failed: 1\n' >"$FAKE_GH/log"
run 7
check "when the rebuilt table is the same the neighbours drifted it: enqueued again" line "RERAN 7 (merge queue: generated tables*re-enqueued)"
pr OPEN pr-current MERGEABLE - false failed_checks
queue_runs failure 111 110 109
printf '222\tcore-tests\tfailure\n' >"$FAKE_GH/jobs"
printf '2026-01-01T00:00:00.0Z   Failed Majik.Core.Tests.CardData.UncalledOverloadGuardTests.NoCardGetsLess [1 ms]\n2026-01-01T00:00:00.0Z      Failed: 1\n' >"$FAKE_GH/log"
run 7
check "a table that fails in the queue 3 times needs an agent" line "NEEDS-AGENT 7 failed in the merge queue:*UncalledOverloadGuardTests*"
check "and is not enqueued again" not_called
pr OPEN pr-current MERGEABLE - false failed_checks
queue_runs failure 111
printf '222\tcore-tests\tfailure\n' >"$FAKE_GH/jobs"
printf '2026-01-01T00:00:00.0Z   Failed Majik.Core.Tests.CardData.UncalledOverloadGuardTests.NoCardGetsLess [1 ms]\n2026-01-01T00:00:00.0Z   Failed A.RealTests.Breaks [1 ms]\n2026-01-01T00:00:00.0Z      Failed: 2\n' >"$FAKE_GH/log"
run 7
check "a generated table beside a real failure needs an agent, naming both" line "NEEDS-AGENT 7 failed in the merge queue:*RealTests.Breaks*"
check "and is not enqueued" not_called

pr OPEN pr-source CONFLICTING - true -
run 7
check "a conflicting pull request needs an agent" line "NEEDS-AGENT 7 *Source.cs*"
check "and is not enqueued" not_called

pr OPEN pr-auto MERGEABLE QUEUED false -
run 7
check "a queued pull request is left alone" line "SKIPPED 7 (in the merge queue)"

pr MERGED pr-auto UNKNOWN - false -
run 7
check "a merged pull request is skipped" line "SKIPPED 7 (merged)"

# ---- a workflow that cannot report a required check (#4948) ----------------------

DCO=.github/workflows/dco.yml
CI=.github/workflows/ci.yml
# run_row <id> <name> <status> <conclusion> <workflow file>
run_row() { printf '%s\t%s\t%s\t%s\t1\t%s\n' "$@" >>"$FAKE_GH/head-runs"; }
# As on #4835: a workflow file GitHub cannot parse gives a run named by its path,
# with no jobs. Dependabot's startup failure is on every head and reports no
# required check.
broken_dco() {
    pr OPEN "${1:-pr-broken}" MERGEABLE - true -
    echo build-test >"$FAKE_GH/check-runs"
    run_row 11 CI completed success $CI
    run_row 12 'Dependabot auto-merge' completed startup_failure .github/workflows/dependabot-automerge.yml
    run_row 13 $DCO completed failure $DCO
    echo 0 >"$FAKE_GH/job-count"
}

broken_dco
run 7
check "a required check whose workflow file is broken is reported" line "WORKFLOW-BROKEN 7 $DCO"
check "with its own exit code" test "$CODE" == 3
check "main is not merged in" untouched pr-broken
check "and nothing is re-run or enqueued" not_called

pr OPEN pr-broken MERGEABLE - true -
echo dco >"$FAKE_GH/check-runs"
run_row 14 CI completed startup_failure $CI
run 7
check "so is a startup failure" line "WORKFLOW-BROKEN 7 $CI"

pr OPEN pr-broken MERGEABLE - true -
failed_run "$FLAKY"
echo build-test >"$FAKE_GH/check-runs"
run_row 13 $DCO completed failure $DCO
echo 0 >"$FAKE_GH/job-count"
run --rerun-flaky 7
check "it comes before a flaky re-run" line "WORKFLOW-BROKEN 7 *"
check "which does not happen" not_called

broken_dco
run --check-only 7
check "--check-only reports it too" line "WORKFLOW-BROKEN 7 $DCO"
check "with the same exit code" test "$CODE" == 3
check "and touches nothing" untouched pr-broken
check "and calls nothing" not_called

broken_dco
printf 'build-test\ndco\n' >"$FAKE_GH/check-runs"
run --check-only 7
check "a required check that reported is not broken" line "WAITING 7 (auto-merge on)"

broken_dco
echo 2 >"$FAKE_GH/job-count"
run --check-only 7
check "a failed run that had jobs is not a broken file" line "WAITING 7 *"

broken_dco
rm "$FAKE_GH/job-count"
run --check-only 7
check "jobs that cannot be read are not called healthy" line "SKIPPED 7 (could not read its checks*"

broken_dco
run_row 15 DCO in_progress - $DCO
run --check-only 7
check "nor is it while another run of the workflow is going" line "WAITING 7 *"

pr OPEN pr-broken MERGEABLE - true -
run_row 12 'Dependabot auto-merge' completed startup_failure .github/workflows/dependabot-automerge.yml
run --check-only 7
check "nor a startup failure of a workflow that reports no required check" line "WAITING 7 *"
check "exit code 0" test "$CODE" == 0

# GitHub clears auto-merge when it queues a pull request.
pr OPEN pr-broken MERGEABLE AWAITING_CHECKS false failed_checks
run --check-only 7
check "a queue entry means queued, whatever the auto-merge flag says" line "QUEUED 7 (awaiting_checks)"

pr OPEN pr-broken MERGEABLE - false failed_checks
run --check-only 7
check "removed by the queue is a drop" line "DROPPED 7 (failed_checks)"

pr OPEN pr-broken MERGEABLE - true failed_checks
run --check-only 7
check "unless it is waiting to be added again" line "WAITING 7 (auto-merge on)"

pr OPEN pr-broken MERGEABLE - false manual
run --check-only 7
check "taken out by hand is not a drop" line "WAITING 7 (not queued, auto-merge off)"

pr MERGED pr-broken UNKNOWN - false -
run --check-only 7
check "a merged pull request is said to be merged" line "MERGED 7"
check "--check-only never moved the branch" untouched pr-broken
check "and called nothing" not_called

# ---- a new generated table must be listed (#5085) --------------------------------

new_tree=$T/new-table
git init -q "$new_tree" && printf 'a\n' >"$new_tree/new-inventory.tsv" && git -C "$new_tree" add -A
found=$(unlisted "$new_tree"); code=$?
check "a new table that is not listed fails" test "$code" == 1
check "and is named" grep -q 'unlisted table new-inventory.tsv' <<<"$found"
git -C "$new_tree" rm -qf new-inventory.tsv
echo 'var x = "MAJIK_UPDATE_NEW_TABLE";' >"$new_tree/A.cs" && git -C "$new_tree" add -A
check "so does a new switch" grep -q 'unlisted switch MAJIK_UPDATE_NEW_TABLE' <<<"$(unlisted "$new_tree")"

# A branch from before the split (#4898): the old file is gone, the folder is rebuilt.
no_drift
drift MAJIK_REGEN_OPENAPI Majik.Server.Tests/Snapshots/openapi/document.json 'rebuilt\n'
export MAJIK_REGEN_OPENAPI=1  # left in the shell: the guards must not see it
run --branch pr-old-snapshot
unset MAJIK_REGEN_OPENAPI
check "a conflict in the old OpenAPI file is regenerated" line "REGENERATED pr-old-snapshot*"
check "by its generator" grep -q '^MAJIK_REGEN_OPENAPI .*OpenApiContractDriftTests' "$FAKE_GH/dotnet-calls"
check "the old file stays deleted" test -z "$(git -C "$T/origin.git" ls-tree pr-old-snapshot Majik.Server.Tests/Snapshots/openapi.v1.json)"
check "the folder is the rebuilt one" test "$(file pr-old-snapshot Majik.Server.Tests/Snapshots/openapi/document.json)" == rebuilt
check "and the guard run had no switch" grep -q '^check .*OpenApiContractDriftTests' "$FAKE_GH/dotnet-calls"

check "main was never pushed to" test "$(tip main)" == "$main_before"

# ---- rows only: what CI does after main moves (#4897) ----------------------------

low() { sed -i "s/^S	$1	.*/S	$1	$2/" Majik.Core/BannedApiBaseline.tsv; }
# A driver of the pull request's own, which must never run.
own_driver() { sed -i "1a open(r'$T/pr-code-ran', 'w').close()" scripts/merge-rows.py; }
branch rows-first 'low a.cs 4; growth k'
branch rows-second 'low b.cs 2; own_driver'
branch rows-clean 'echo c >rows-clean.txt'
branch rows-source 'low b.cs 2; echo "class Source { int a = 4; }" >Majik.Core/Source.cs'
branch rows-same 'printf "r	k	0	1	other
" >>Majik.TestSupport/ratchet-growth.tsv'
branch rows-sneak 'echo "Majik.Core/Source.cs merge=majik-rows" >>.gitattributes; echo "class Source { int a = 5; }" >Majik.Core/Source.cs'
branch rows-refused 'low c.cs 1; low b.cs 3'
branch rows-dry 'low b.cs 1'
printf '#!/bin/sh
[ "$1" != refs/heads/rows-refused ]
' >"$T/origin.git/hooks/update"
chmod +x "$T/origin.git/hooks/update"
# The first pull request lands, and main also changes the source.
git merge -q --ff-only rows-first
echo 'class Source { int a = 6; }' >Majik.Core/Source.cs
git commit -qam 'after the first' && git push -q origin main
main_before=$(git rev-parse main)

check "the second conflicts for a text merge, as on GitHub"     bash -c '! git merge-tree --write-tree main rows-second'
run --rows-only rows-second
check "neighbouring rows are merged and pushed" line "REFRESHED rows-second (rows merged: Majik.Core/BannedApiBaseline.tsv)"
check "with both counts" test "$(file rows-second Majik.Core/BannedApiBaseline.tsv)" ==     "$(printf '# symbol	file	count
S	a.cs	4
S	b.cs	2
S	c.cs	3')"
check "as a merge of main on the branch head" test "$(git -C "$T/origin.git" rev-parse rows-second^1 rows-second^2)" ==     "$(git rev-parse rows-second main)"
check "signed off" grep -q 'Signed-off-by: Tester' <<<"$(git -C "$T/origin.git" log -1 --format=%B rows-second)"
check "no code of the pull request ran" test ! -e "$T/pr-code-ran"

run --rows-only rows-clean
check "a branch with no conflict is left alone" line "SKIPPED rows-clean (no conflict with main)"
check "untouched" untouched rows-clean

run --rows-only rows-source
check "a source conflict beside a table is left alone" line "SKIPPED rows-source (conflicts outside*Majik.Core/Source.cs*"
check "untouched" untouched rows-source
check "and is no failure of the run" test "$CODE" == 0

run --rows-only rows-same
check "a row both sides changed is left alone" line "SKIPPED rows-same (both sides changed a row*"
check "untouched" untouched rows-same

run --rows-only rows-sneak
check "the branch's own .gitattributes does not count" line "SKIPPED rows-sneak (conflicts outside*Majik.Core/Source.cs*"
check "untouched" untouched rows-sneak

run --rows-only rows-refused
check "a refused push is a failure" line "NEEDS-AGENT rows-refused push refused*"
check "exit code 1" test "$CODE" == 1

run --dry-run --rows-only rows-dry
check "a dry run says what it would do" line "REFRESHED rows-dry (rows merged:*dry run: nothing pushed)"
check "and pushes nothing" untouched rows-dry

run --rows-only main
check "main is never pushed to" line "SKIPPED main *"
check "nor was it moved" test "$(tip main)" == "$main_before"
check "no merge file is left" test -z "$(git status --porcelain)"
check "no worktree, ref or temporary folder is left" no_leftovers

# ---- two source-only PRs lower the same ratchet (#5974) -----------------------
BASELINE=Majik.Core/BannedApiBaseline.tsv
GROWTH=Majik.TestSupport/ratchet-growth.tsv
echo '5' >Majik.Core/a.cs
echo '4' >Majik.Core/b.cs
git add Majik.Core
git commit -qm 'source uses match the allowances' && git push -q origin main
branch pr-lower-first 'echo 4 >Majik.Core/a.cs'
branch pr-lower-second 'echo 3 >Majik.Core/b.cs'
no_drift

# Simulate GitHub's two squash merges with the ordinary text merge. The branch
# tips remain unchanged and neither PR writes a baseline or a growth row.
first=$(tip pr-lower-first)
second=$(tip pr-lower-second)
git merge -q --squash pr-lower-first >/dev/null && git commit -qm 'first reduction' && git push -q origin main
run --rows-only pr-lower-second
check "the second reduction needs no refresh after the first merges" line "SKIPPED pr-lower-second (no conflict with main)"
git merge -q --squash pr-lower-second >/dev/null && git commit -qm 'second reduction'
check "both reductions merge on their original branch heads" test "$(tip pr-lower-first) $(tip pr-lower-second)" == "$first $second"
check "the two independent reductions both landed" test "$(cat Majik.Core/a.cs Majik.Core/b.cs | paste -sd' ')" == "4 3"
check "neither merge changes the allowances" git diff --quiet HEAD~2 HEAD -- "$BASELINE" "$GROWTH"
check "no banned-API generator ran" test ! -f "$FAKE_GH/banned-calls"
git push -q origin main
main_before=$(git rev-parse main)

# ---- an UNMERGEABLE queue entry (#5831) -------------------------------------------

git pull -q --ff-only origin main
branch q-tables 'record theirs-q'
branch q-source 'record theirs-q; echo "class Source { int a = 7; }" >Majik.Core/Source.cs'
branch q-clean 'echo q >q-clean.txt'
for name in fail stuck moved gone hand refused; do branch "q-$name" 'record theirs-q'; done
record from-main-q
echo 'class Source { int a = 8; }' >Majik.Core/Source.cs
git commit -qam 'main moves under the queue' && git push -q origin main
main_before=$(git rev-parse main)
# shellcheck disable=SC2016  # the hook's own $1
printf '#!/bin/sh\n[ "$1" != refs/heads/q-refused ]\n' >"$T/origin.git/hooks/update"
RECORD=Majik.Core/CardData/Records/a-card.tsv
queued() { pr OPEN "$1" CONFLICTING "${2:-UNMERGEABLE}" false -; }
# after <branch> <queue entry or -> [last removal reason]: what the second read of
# the pull request says
after() {
    printf 'OPEN\tfalse\tmain\t%s\t%s\tCONFLICTING\t%s\tfalse\t%s\tPR_node\n' "$1" "$(tip "$1")" "$2" "${3:--}" >"$FAKE_GH/pr-after"
}
not_dequeued() { ! grep -q '^dequeue ' "$FAKE_GH/calls" 2>/dev/null; }
no_drift
rm -f "$FAKE_GH/uses"  # the ban tests' build report
drift MAJIK_UPDATE_CARD_RECORDS $RECORD "$(a_drift regenerated-q)"

queued q-tables
run --dry-run 7
check "a dry run of an unmergeable entry says what it would do" line "REGENERATED 7 (would re-enqueue)(dry run: still queued*"
check "and dequeues and enqueues nothing" not_called
check "and pushes nothing" untouched q-tables

queued q-tables
run 7
check "an unmergeable entry in conflict in tables only is refreshed and queued again" line "REGENERATED 7 (re-enqueued)*"
check "taken out of the queue by its node id" called '^dequeue .*id=PR_node'
check "before anything was pushed" called "^dequeue $(git rev-parse q-tables) "
check "and put back after it" test "$(grep -oE '^(dequeue|pr merge)' "$FAKE_GH/calls" | paste -sd'|' -)" == "dequeue|pr merge"
check "with auto-merge" called '^pr merge 7 -R .* --auto$'
check "the pushed record is the regenerated one" test "$(file q-tables $RECORD)" == "$(a_record regenerated-q)"
check "it holds main" merged q-tables

queued q-source
rm -f "$FAKE_GH/dotnet-calls"
run 7
check "a conflict outside the tables needs an agent, naming it" line "NEEDS-AGENT 7 conflicts with main outside the generated tables: Majik.Core/Source.cs"
check "nothing is built" test ! -f "$FAKE_GH/dotnet-calls"
check "it stays in the queue" not_called
check "and the branch is untouched" untouched q-source

queued q-clean
run 7
check "no conflict with main: left to the queue" line "QUEUED 7 (unmergeable, no conflict with main)"
check "nothing is called" not_called
check "and the branch is untouched" untouched q-clean

queued q-fail
FAKE_DOTNET=fail run 7
check "a regeneration that fails needs an agent" line "NEEDS-AGENT 7 *regeneration failed*"
check "and the entry stays in the queue" not_called
check "and the branch is untouched" untouched q-fail

queued q-stuck
: >"$FAKE_GH/dequeue-fails"
run 7
check "a dequeue that fails is tried again later" line "SKIPPED 7 (could not take it out of the merge queue*"
check "nothing is enqueued" not_called
check "and the branch is untouched" untouched q-stuck

queued q-moved
after q-moved AWAITING_CHECKS
run 7
check "an entry the queue is building again is left there" line "SKIPPED 7 (could not refresh: the queue entry is awaiting_checks now)"
check "not dequeued" not_called
check "and the branch is untouched" untouched q-moved

queued q-gone
after q-gone - MERGE_CONFLICT
run 7
check "one the queue removed meanwhile is refreshed and queued again" line "REGENERATED 7 (re-enqueued)*"
check "without a dequeue" not_dequeued

queued q-hand
after q-hand - MANUAL
run 7
check "one a person took out meanwhile is left out" line "SKIPPED 7 (could not refresh: it was taken out of the merge queue by hand)"
check "nothing is enqueued" not_called
check "and the branch is untouched" untouched q-hand

queued q-refused
run 7
check "a push refused after the dequeue needs an agent" line "NEEDS-AGENT 7 taken out of the merge queue, then: push rejected*"
check "and it is not enqueued" test "$(grep -c '^pr merge' "$FAKE_GH/calls")" == 0

queued q-tables QUEUED
run 7
check "a healthy queue entry is still left alone" line "SKIPPED 7 (in the merge queue)"
check "main was not pushed to" test "$(tip main)" == "$main_before"
check "no worktree or ref of those is left" no_leftovers

# The scheduled publisher uses a separate branch and leaves an existing PR alone.
publish() {
    GITHUB_REPOSITORY=Owner/Repo GITHUB_RUN_ID=42 GITHUB_RUN_ATTEMPT=1 bash "$here/publish-ratchet-pr.sh"
}
check "a clean scheduled run does not open a PR" publish
git switch -q -c scheduled-fixture main
low a.cs 3
printf 'https://example.invalid/ratchet-pr\n' >"$FAKE_GH/open-ratchet-pr"
check "an open maintenance PR is left alone" publish
check "the open PR short circuit did not commit" test "$(git rev-parse HEAD)" == "$main_before"
rm "$FAKE_GH/open-ratchet-pr"
check "a scheduled reduction publishes a PR branch" publish
check "the maintenance commit is signed off" grep -q '^Signed-off-by:' <<<"$(git log -1 --format=%B)"
check "PR creation targets main from the maintenance branch" grep -q '^pr create .*--head automation/lower-ratchets/42-1 --base main' "$FAKE_GH/calls"
check "the maintenance branch holds the reduction" test "$(file automation/lower-ratchets/42-1 "$BASELINE" | grep '^S.a.cs.')" == $'S\ta.cs\t3'
check "scheduled maintenance never pushes main" test "$(tip main)" == "$main_before"

# ---- Catalog cutover and independent whole-line families (#5973) ---------------

git switch -q main
CATALOG=Majik.Core/CardData/Catalog
FACTS=$CATALOG/Facts
READERS=Majik.Core/CardText/Families
PROOFS=Majik.Core.Api.Tests/Families
TESTS=Majik.Core.Api.Tests/Catalog
mkdir -p "$CATALOG" "$TESTS"
printf 'metric\tdone\ttotal\nfamilies\t0\t10\n' >"$CATALOG/summary.tsv"
printf 'key\towner\n' >"$CATALOG/catalog-owners.tsv"
git add -A && git commit -qm 'before owner declarations' && git push -q origin main
branch legacy-owners 'printf "family:unknown\t#13\n" >>"$CATALOG/catalog-owners.tsv"'
echo 'class CatalogOwnerAttribute;' >"$TESTS/CatalogOwnerAttribute.cs"
git add -A && git commit -qm 'owner declarations'
branch legacy-summary 'printf "families\t1\t10\n" >>"$CATALOG/summary.tsv"'
branch pre-cutover-main 'printf "families\t2\t10\n" >>"$CATALOG/summary.tsv"'
branch catalog-cutover 'git rm -q "$CATALOG/"*.tsv; echo "class CatalogFactGuardTests;" >"$TESTS/CatalogFactGuardTests.cs"'
git merge -q --ff-only pre-cutover-main && git push -q origin main

no_drift
run --no-regenerate --branch catalog-cutover
check "refreshing the cutover itself drops views edited on main" line "REGENERATED catalog-cutover*"
check "the merge deleted the view despite main's later edit" test -z "$(git -C "$T/origin.git" ls-tree catalog-cutover "$CATALOG/summary.tsv")"
git fetch -q origin catalog-cutover && git merge -q --ff-only FETCH_HEAD && git push -q origin main

run --branch legacy-owners
check "legacy owner data must be migrated to declarations" line "NEEDS-AGENT legacy-owners migrate hand-written catalog owners*"
check "the legacy owner branch was preserved" untouched legacy-owners
queued legacy-owners
run 7
check "queued legacy owner data also needs migration" line "NEEDS-AGENT 7 migrate hand-written catalog owners*"
check "the legacy owner branch stays queued" not_dequeued

run --branch legacy-summary
check "a modify/delete conflict in a legacy report is refreshed" line "REGENERATED legacy-summary*"
check "the legacy report stays deleted" test -z "$(git -C "$T/origin.git" ls-tree legacy-summary "$CATALOG/summary.tsv")"
check "cutover uses the fact writer" grep -q '^MAJIK_UPDATE_CATALOG .*CatalogFactGuardTests.TheCatalog_IsCurrent' "$FAKE_GH/dotnet-calls"

family_branch() { # family_branch <family> <issue>
    mkdir -p "$READERS" "$PROOFS" "$FACTS"
    printf 'public sealed class %sFamily;\n' "$1" >"$READERS/$1.cs"
    printf '[PlaysFamily("%s")]\n[CatalogOwner(%s, "family:%s")]\npublic sealed class %sProof;\n' \
        "$1" "$2" "$1" "$1" >"$PROOFS/$1.cs"
    record_of "$1" "family:$1" >"Majik.Core/CardData/Records/$1.tsv"
    printf 'family\tstanding\tcells\texclusions\tblocks\n%s\tfamily proved\t15/15\t0\t-\n' "$1" >"$FACTS/family-$1.tsv"
}

branch alpha 'family_branch alpha 11'
branch beta 'family_branch beta 12'
branch duplicate-family 'mkdir -p "$FACTS"; printf "family\tstanding\tcells\texclusions\tblocks\nalpha\tper-card games\t3/15\t0\t-\n" >"$FACTS/family-alpha.tsv"'
branch restore-report 'mkdir -p "$CATALOG"; echo restored >"$CATALOG/pairs.tsv"'

text_merge() {
    git -c merge.majik-rows.driver='git merge-file %A %O %B' merge-tree --write-tree --no-messages "$@"
}
forward=$(text_merge alpha beta); status=$?
check "independent family facts merge as ordinary text" test "$status" == 0
reverse=$(text_merge beta alpha); status=$?
check "the reverse text merge also succeeds" test "$status" == 0
check "both merge orders produce the identical tree" test "$forward" == "$reverse"
text_merge alpha duplicate-family >/dev/null; status=$?
check "different edits to the same family's fact still conflict" test "$status" == 1

git merge -q --ff-only alpha && git push -q origin main
no_drift
rm -f "$FAKE_GH/dotnet-calls"
run --rows-only beta
check "rows-only skips the independent merge" line "SKIPPED beta (no conflict with main)"
check "rows-only never pushes beta" untouched beta
export MAJIK_CATALOG_OUT=ignored MAJIK_CATALOG_EVIDENCE=ignored
run --branch beta
unset MAJIK_CATALOG_OUT MAJIK_CATALOG_EVIDENCE
check "an explicit merge needs no fact regeneration" line "REFRESHED beta"
check "catalog equality ran without the writer" grep -q '^check .*CatalogFactGuardTests' "$FAKE_GH/dotnet-calls"
no_catalog_writer() { ! grep -q '^MAJIK_UPDATE_CATALOG ' "$FAKE_GH/dotnet-calls"; }
check "the writer was never called" no_catalog_writer
check "the pushed merge has the ordinary merged tree" test "$(git -C "$T/origin.git" rev-parse 'beta^{tree}')" == "$forward"
for name in alpha beta; do
    check "the merged reader $name is present" grep -Fxq "public sealed class ${name}Family;" \
        <<<"$(file beta "$READERS/$name.cs")"
    check "the merged proof $name is present" grep -Fxq "[PlaysFamily(\"$name\")]" \
        <<<"$(file beta "$PROOFS/$name.cs")"
    check "the merged fact of $name is present" grep -q "^$name"$'\t'"family proved" \
        <<<"$(file beta "$FACTS/family-$name.tsv")"
done
no_reports() {
    local found
    found=$(git -C "$T/origin.git" ls-tree --name-only "$1:$CATALOG") &&
        [[ $found == Facts ]]
}
check "the merged commit tracks facts only" no_reports beta
run --branch beta
check "the second refresh is current" line "SKIPPED beta (up to date with main)"
run --branch restore-report
check "a clean merge may not revive a report" line "NEEDS-AGENT restore-report retired generated tables are tracked:*pairs.tsv"
check "the branch trying to revive a report is untouched" untouched restore-report

no_drift
drift MAJIK_UPDATE_CATALOG "$FACTS/family-beta.tsv" 'family\tstanding\tcells\texclusions\tblocks\nbeta\tper-card games\t3/15\t0\t-\n'
run --regenerate --branch beta
check "forced refresh writes facts from the current tree" line "REGENERATED beta*family-beta.tsv*"
check "forced refresh still tracks no reports" no_reports beta
check "forced refresh rechecks catalog facts" grep -q '^check .*CatalogFactGuardTests' "$FAKE_GH/dotnet-calls"
check "the family refresh leaves no worktree or ref" no_leftovers

# Two branches raise one family's count from the same base to the same value (#6990 and #6991: 48 to 54, together
# 60). The text merge is clean and keeps a count that is neither side's sum, so the merge that runs nothing leaves such
# a branch to the refresh that has the generator. The neighbouring table rows make the branch conflict with main, which
# is what hands it to the merge by row.
count_fact() { # count_fact <file> <passing>
    printf 'family\tstanding\tcells\texclusions\tblocks\ngamma\tper-card games\t%s/70\t0\t-\n' "$2" >"$FACTS/$1.tsv"
}
no_drift
git switch -q main
count_fact family-gamma 48
git add -A && git commit -qm 'a family with 48 cells' && git push -q origin main
branch count-first 'count_fact family-gamma 54; low a.cs 3'
branch count-second 'count_fact family-gamma 54; low b.cs 1'
branch count-partition 'count_fact partition-gamma--6162 1; low b.cs 1'
branch count-other 'count_fact family-delta 2; low b.cs 1'
git merge -q --ff-only count-first && git push -q origin main
run --rows-only count-second
check "a count both sides raised alike is not merged by row" line "SKIPPED count-second (*catalog facts*gamma*"
check "so no stale count is pushed" untouched count-second
check "and it is no failure of the run" test "$CODE" == 0
run --rows-only count-partition
check "a partition and the family it belongs to count as the same facts" line "SKIPPED count-partition (*catalog facts*gamma*"
run --rows-only count-other
check "different families on each side still merge by row" line "REFRESHED count-other (rows merged:*"
drift MAJIK_UPDATE_CATALOG "$FACTS/family-gamma.tsv" 'family\tstanding\tcells\texclusions\tblocks\ngamma\tper-card games\t60/70\t0\t-\n'
run --branch count-second
check "the refresh that has the generator regenerates it" line "REGENERATED count-second*family-gamma.tsv*"
check "and the merged branch gets the generator's number" grep -q $'\t60/70\t' <<<"$(file count-second "$FACTS/family-gamma.tsv")"
no_drift

# The cutover to one fact file for each partition of a family: main splits a family's file, and a branch from before
# still raises the counts in the one file. It is never merged by row; the refresh takes main's file and regenerates.
no_drift
git switch -q main
split_fact() { printf 'family\tstanding\tcells\texclusions\tblocks\nsplit\tfamily proved\t%s\t%s\t-\n' "$1" "$2" >"$FACTS/family-split.tsv"; }
part_fact() { printf 'family\tpartition\tscenario\tresult\tgames\texclusions\nsplit\t%s\tBaseline\tpassed\t%s\t-\n' "$1" "$2"; }
part_file() { printf '%s/partition-split--%s.tsv' "$FACTS" "$1"; }
split_fact 6/6 0
git add -A && git commit -qm 'a family in one file' && git push -q origin main
branch before-split 'split_fact 12/12 0'
split_fact 'per partition' 'per partition'
part_fact a One.Game >"$(part_file 61)"
git add -A && git commit -qm 'a file for each partition' && git push -q origin main
run --rows-only before-split
check "a branch from before the split is not merged by row" line "SKIPPED before-split (*family-split.tsv*"
check "and nothing is pushed" untouched before-split
drift MAJIK_UPDATE_CATALOG "$FACTS/family-split.tsv" 'family\tstanding\tcells\texclusions\tblocks\nsplit\tfamily proved\tper partition\tper partition\t-\n'
drift MAJIK_UPDATE_CATALOG "$(part_file 62)" 'family\tpartition\tscenario\tresult\tgames\texclusions\nsplit\tb\tBaseline\tpassed\tTwo.Game\t-\n'
run --branch before-split
check "the refresh regenerates a branch from before the split" line "REGENERATED before-split*"
check "the old counts are gone" grep -q $'\tper partition\tper partition\t' <<<"$(file before-split "$FACTS/family-split.tsv")"
check "main's partition file stays" grep -q One.Game <<<"$(file before-split "$(part_file 61)")"
check "the branch's partition gets its own file" grep -q Two.Game <<<"$(file before-split "$(part_file 62)")"
check "the refresh across the split leaves no worktree or ref" no_leftovers
no_drift

# The cutover of #6560: main keeps one fact file per family and drops the per-row ones. A branch that edited one old row
# fact and added another is refreshed across it: the conflict is regenerated and neither file stays.
no_drift
git switch -q main
printf 'row id\tfamily\towner\tproof\n111111111111\t-\t-\tfamily proved\n' >"$FACTS/row-111111111111.tsv"
git add -A && git commit -qm 'a per-row fact' && git push -q origin main
branch old-rows 'printf "row id\tfamily\towner\tproof\n111111111111\t-\t-\t#1 / per-card games\n" >"$FACTS/row-111111111111.tsv"
    printf "row id\tfamily\towner\tproof\n222222222222\t-\t-\tfamily proved\n" >"$FACTS/row-222222222222.tsv"'
git rm -q "$FACTS/row-111111111111.tsv" && git commit -qm 'facts: one file per family' && git push -q origin main
mkdir -p "$FAKE_GH/prune"
printf '%s\n' "$FACTS/row-222222222222.tsv" >"$FAKE_GH/prune/MAJIK_UPDATE_CATALOG"
run --branch old-rows
check "a branch with per-row facts is regenerated across the cutover" line "REGENERATED old-rows*"
no_row_facts() { ! git -C "$T/origin.git" ls-tree --name-only "$1" "$FACTS/" | grep -q '/row-'; }
check "neither the edited nor the added per-row fact is left" no_row_facts old-rows
check "the cutover ran the fact writer" grep -q '^MAJIK_UPDATE_CATALOG .*CatalogFactGuardTests.TheCatalog_IsCurrent' "$FAKE_GH/dotnet-calls"
check "the cutover refresh leaves no worktree or ref" no_leftovers
no_drift

# A branch that edited the old rules map crosses its removal without a writer.
rules_map=Majik.Core.Api.Tests/RulesMap/rules-map.tsv
mkdir -p "$(dirname "$rules_map")"
printf 'rule\tstatus\n704.5a\tnot started\n' >"$rules_map"
sed -i '/^rulesmap\t/d' scripts/generated-tables.tsv
printf '%s\n' "rulesmap	$rules_map	1	-	MAJIK_UPDATE_LEGACY_MAP	Majik.Core.Api.Tests	OldRulesMapTests	OldRulesMapTests	-	2	permanent" >>scripts/generated-tables.tsv
git add -A && git commit -qm 'before rules map cutover'
branch legacy-rules-map 'printf "704.5b\timplemented\n" >>"$rules_map"'
git rm -q "$rules_map"
sed -i '/^rulesmap\t/d' scripts/generated-tables.tsv
grep '^rulesmap	' "$repo/scripts/generated-tables.tsv" >>scripts/generated-tables.tsv
git add -A && git commit -qm 'retire rules map'
branch restore-rules-map 'mkdir -p "$(dirname "$rules_map")"; echo restored >"$rules_map"'
git push -q origin main
no_drift
run --no-regenerate --branch restore-rules-map
check "an up-to-date branch may not revive the rules map" line "NEEDS-AGENT restore-rules-map retired generated tables are tracked:*$rules_map"
echo unrelated >unrelated
git add unrelated && git commit -qm 'advance main' && git push -q origin main

no_drift
run --no-regenerate --branch legacy-rules-map
check "the old rules map conflict refreshes" line "REGENERATED legacy-rules-map*"
check "the pushed merge contains main" git -C "$T/origin.git" merge-base --is-ancestor main legacy-rules-map
check "the pushed merge tracks no rules map" test -z "$(git -C "$T/origin.git" ls-tree legacy-rules-map "$rules_map")"
check "the cutover runs no dotnet" test ! -f "$FAKE_GH/dotnet-calls"

run --no-regenerate --branch restore-rules-map
check "a clean merge may not revive the rules map" line "NEEDS-AGENT restore-rules-map retired generated tables are tracked:*$rules_map"
check "the branch trying to revive the map is untouched" untouched restore-rules-map
restored_tree=$T/restored-rules-map
git init -q "$restored_tree"
mkdir -p "$restored_tree/$(dirname "$rules_map")"
touch "$restored_tree/$rules_map"
git -C "$restored_tree" add .
found=$(unlisted "$restored_tree"); code=$?
check "the CI registry check rejects a tracked rules map" test "$code" == 1
check "the CI registry check names the rules map" grep -Fxq "$rules_map" <<<"$found"
check "the rules map refresh leaves no worktree or ref" no_leftovers

# ---- prepare, publish and merge-only (#6178) ---------------------------------------
#
# --prepare makes the merge commit and keeps it, --publish pushes it if nothing moved,
# --merge-only is the holder's merge. None of them calls GitHub except --merge-only,
# once, to read the pull request.

git switch -q main
git pull -q --ff-only origin main
JOBS=$T/jobs
OTHER=$T/other
git clone -q "$T/origin.git" "$OTHER" 2>/dev/null
tip_now() { git -C "$T/origin.git" rev-parse "refs/heads/$1"; }
prep() { OUT=$(tools/pr-refresh.sh --jobs-dir "$JOBS" --prepare "$@" 2>"$T/stderr"); CODE=$?; echo "     > $OUT"; }
pub() { OUT=$(tools/pr-refresh.sh --jobs-dir "$JOBS" --publish "$@" 2>"$T/stderr"); CODE=$?; echo "     > $OUT"; }
disc() { OUT=$(tools/pr-refresh.sh --jobs-dir "$JOBS" --discard "$@" 2>"$T/stderr"); CODE=$?; echo "     > $OUT"; }
field() { awk -F'\t' -v k="$2" '$1 == k { print $2 }' "$JOBS/$1/result"; }  # field <job> <key>
job_ref() { git rev-parse -q --verify "refs/pr-refresh-jobs/$1"; }
parents_of() { git rev-list --parents -n 1 "$1"; }
no_gh_call() { [[ ! -e $FAKE_GH/forbidden-calls ]]; }
builder_push() { # builder_push <branch>: the builder pushes a commit of its own to origin
    git -C "$OTHER" fetch -q origin &&
        git -C "$OTHER" switch -q -C "$1" "origin/$1" &&
        echo builder >>"$OTHER/builder-$1.txt" && git -C "$OTHER" add -A &&
        git -C "$OTHER" commit -qm "builder $1" && git -C "$OTHER" push -q origin "$1"
}
# A script the stand-in dotnet runs while the tests run: the world moves on.
cat >"$T/during-push.sh" <<DURING
#!/usr/bin/env bash
[[ ! -e "$T/during-done" ]] || exit 0
: >"$T/during-done"
cd "$OTHER" && git fetch -q origin && git switch -q -C "\$DURING_BRANCH" "origin/\$DURING_BRANCH" &&
    echo during >>"during-\$DURING_BRANCH.txt" && git add -A && git commit -qm "during" && git push -q origin "\$DURING_BRANCH"
DURING
cat >"$T/during-rewind.sh" <<DURING
#!/usr/bin/env bash
[[ ! -e "$T/during-done" ]] || exit 0
: >"$T/during-done"
git -C "$T/origin.git" update-ref "refs/heads/\$DURING_BRANCH" "\$(git -C "$T/origin.git" rev-parse "refs/heads/\$DURING_BRANCH^")"
DURING
cat >"$T/during-slow.sh" <<DURING
#!/usr/bin/env bash
: >"$T/slow-started"
sleep 3
DURING

# One-line records: control characters never reach the line format (hostile file names).
one_line_works() ( source "$here/pr-refresh.sh"; [[ $(one_line $'a\nb\tc\001d') == 'a?b?c?d' ]] )
check "a result field has no line break or control character" one_line_works

branch j-clean 'echo j >j-clean.txt'
branch j-gen 'record theirs-j'
branch j-src 'record theirs-j; echo "class Source { int a = 20; }" >Majik.Core/Source.cs'
branch j-rows 'sed -i "s/^Ape\t#8 ours/Ape\t#9 theirs-j/" $NOT_YET'
branch j-regress 'echo regress >j-regress.txt'
branch j-fail 'record theirs-j'
branch j-weird 'printf "branch\n" >"sp ace.cs"; printf "branch\n" >"é -dash.cs"'
branch j-two-a 'echo a >j-two-a.txt'
branch j-two-b 'echo b >j-two-b.txt'
branch j-red 'echo red >j-red.txt'
branch j-slow 'record theirs-j'
branch j-refused 'echo refused >j-refused.txt'
branch j-race 'echo race >j-race.txt'
branch j-stale 'echo stale >j-stale.txt'
branch j-del 'echo del >j-del.txt'
branch j-rew 'echo rew >j-rew.txt'
branch j-main-moves 'echo mm >j-mm.txt'
branch j-tamper 'echo tamper >j-tamper.txt'
branch j-old 'echo old >j-old.txt'
for name in mo mo-queue mo-unmergeable mo-auto mo-dropped mo-fork mo-moved mo-dry mo-source; do
    branch "j-$name" "echo $name >j-$name.txt"
done
branch j-mo-race 'record theirs-j'
branch j-mo-rew 'record theirs-j'
mk_newline_file() { printf 'branch\n' >$'we\nird.cs'; }
newline_files=0
if printf x >"$T/probe"$'\n'x 2>/dev/null; then
    rm -f "$T/probe"$'\n'x
    newline_files=1
    branch j-newline mk_newline_file
fi

record from-main-j
echo 'class Source { int a = 21; }' >Majik.Core/Source.cs
sed -i "s/^Ape\t#8 ours/Ape\t#10 main-j/" $NOT_YET
printf 'main\n' >"sp ace.cs"
printf 'main\n' >"é -dash.cs"
[[ $newline_files == 0 ]] || printf 'main\n' >$'we\nird.cs'
echo moved >j-moved.txt
git add -A && git commit -qm 'main moves for the job tests' && git push -q origin main
B=$(git rev-parse main)

# -- a clean merge
no_drift
rm -f "$FAKE_GH/forbidden-calls"
H=$(tip_now j-clean)
GH_FORBID=1 prep job-clean 41 j-clean "$H" "$B"
check "a clean merge is prepared" line "PREPARED 41 (refreshed; *"
check "it calls GitHub for nothing" no_gh_call
check "and pushes nothing" test "$(tip_now j-clean)" == "$H"
check "the candidate is kept by a private ref of the job" test "$(job_ref job-clean)" == "$(field job-clean candidate)"
check "as the merge of exactly the head and the pinned main" test "$(parents_of "$(job_ref job-clean)")" == "$(job_ref job-clean) $H $B"
check "signed off without the operator identity, branch name or a local path" test \
    "$(git log -1 --format=%B "$(job_ref job-clean)")" == \
    $'Merge main with tools/pr-refresh.sh\n\nSigned-off-by: Majik pr-refresh <pr-refresh@example.invalid>'
check "the result is versioned and says what it is for" test "$(field job-clean version)/$(field job-clean pr)/$(field job-clean branch)/$(field job-clean head)/$(field job-clean main)/$(field job-clean outcome)" == "1/41/j-clean/$H/$B/prepared"
check "no worktree, per-process ref or temporary folder is left" no_leftovers
check "the generators were asked, not run (nothing drifted)" test -z "$(ran_switches)"

PR_REFRESH_EXPECT_ORIGIN=Majik-Gaming/majik GH_FORBID=1 prep job-wrong-origin 41 j-clean "$H" "$B"
check "a watched prepare refuses a different fetch origin" line "SKIPPED 41 (origin does not match the repository of the pull request)"
check "a refused prepare leaves no job or branch change" test ! -e "$JOBS/job-wrong-origin" -a "$(tip_now j-clean)" == "$H"
PR_REFRESH_EXPECT_ORIGIN=Majik-Gaming/majik GH_FORBID=1 pub job-clean 41 j-clean "$H"
check "a watched publish also refuses a different origin" line "SKIPPED 41 (origin does not match the repository of the pull request)"
check "the prepared candidate and branch are unchanged" test "$(field job-clean outcome)/$(tip_now j-clean)" == "prepared/$H"
check_origin() (
    # shellcheck disable=SC1091
    source "$here/pr-refresh.sh"
    ROOT=$T/verify-origin URL=https://github.com/Majik-Gaming/majik.git
    git init -q "$ROOT" && git -C "$ROOT" remote add origin "$URL" || exit 1
    PR_REFRESH_EXPECT_ORIGIN=Majik-Gaming/majik
    verify_job_origin || exit 1
    export GIT_CONFIG_COUNT=1 GIT_CONFIG_KEY_0=url.https://example.invalid/.pushInsteadOf
    export GIT_CONFIG_VALUE_0=https://github.com/
    ! verify_job_origin
)
check "a matching origin is accepted, but a push rewrite to another server is refused" check_origin

GH_FORBID=1 pub job-clean 41 j-clean "$H"
cand=$(field job-clean candidate)
check "a prepared candidate is published" line "REFRESHED 41 (published $cand)"
check "to the branch, as a fast-forward" test "$(tip_now j-clean)" == "$cand"
check "the job's ref is gone" test -z "$(job_ref job-clean)"
check "and the result says so" test "$(field job-clean outcome)" == published
check "publishing called GitHub for nothing" no_gh_call
pub job-clean 41 j-clean "$H"
check "a published job is not published again" line "SKIPPED 41 (job job-clean ended as published*"

# -- CRLF from the generator, LF in the commit
no_drift
drift MAJIK_UPDATE_CARD_RECORDS $RECORD "$(a_drift_crlf regenerated-j)"
H=$(tip_now j-gen)
prep job-gen 42 j-gen "$H" "$B"
check "a table in conflict is regenerated into the candidate" line "PREPARED 42 (regenerated; *"
check "with LF line ends" test "$(git show "$(job_ref job-gen):$RECORD" | od -c)" == "$(a_record regenerated-j | od -c)"
check "as a merge of the head and the pinned main" test "$(parents_of "$(job_ref job-gen)")" == "$(job_ref job-gen) $H $B"
check "the result names what was rewritten" grep -q "Records/a-card.tsv" <<<"$(field job-gen files)"
check "nothing was pushed" test "$(tip_now j-gen)" == "$H"
crlf_blob=$(git rev-parse "$(job_ref job-gen):$RECORD")
drift MAJIK_UPDATE_CARD_RECORDS $RECORD "$(a_drift regenerated-j)"
prep job-gen-lf 42 j-gen "$H" "$B"
check "CRLF and LF writers stage the same blob" test "$(git rev-parse "$(job_ref job-gen-lf):$RECORD")" == "$crlf_blob"
disc job-gen-lf
drift MAJIK_UPDATE_CARD_RECORDS $RECORD "$(a_drift different-j)"
prep job-gen-diff 42 j-gen "$H" "$B"
different_blob=$(git rev-parse --verify "$(job_ref job-gen-diff):$RECORD")
check "a different row produces a different staged blob" test -n "$different_blob" -a "$different_blob" != "$crlf_blob"
disc job-gen-diff
pub job-gen 42 j-gen "$H"
check "and it is published" line "REGENERATED 42 (published *"
check "the branch holds main" git -C "$T/origin.git" merge-base --is-ancestor "$B" j-gen

# -- what leaves the branch alone and a record that says why
reason_of() { printf '%s/%s/%s' "$(field "$1" outcome)" "$(field "$1" reason)" "$(field "$1" candidate)"; }
leaves_nothing() { # leaves_nothing <job> <branch> <head>
    [[ -z $(job_ref "$1") && $(tip_now "$2") == "$3" ]]
}
no_drift
H=$(tip_now j-src)
prep job-src 43 j-src "$H" "$B"
check "a source conflict needs an agent, naming the path" line "NEEDS-AGENT 43 *Majik.Core/Source.cs*"
check "with exit code 1" test "$CODE" == 1
check "the result says a conflict in source, and keeps no candidate" test "$(reason_of job-src)" == "conflict/source/-"
check "the branch is untouched and no ref is kept" leaves_nothing job-src j-src "$H"
pub job-src 43 j-src "$H"
check "a conflict is not published" line "SKIPPED 43 (job job-src ended as conflict*"

H=$(tip_now j-rows)
prep job-rows 44 j-rows "$H" "$B"
check "the same row edited on both sides needs an agent" line "NEEDS-AGENT 44 *"
check "recorded as a row conflict" test "$(reason_of job-rows)" == "conflict/rows/-"
check "leaving the branch alone" leaves_nothing job-rows j-rows "$H"

H=$(tip_now legacy-owners)
prep job-legacy 45 legacy-owners "$H" "$B"
check "a change of catalog owners by hand needs an agent" line "NEEDS-AGENT 45 migrate hand-written catalog owners*"
check "recorded as that" test "$(reason_of job-legacy)" == "conflict/legacy-owner/-"
check "leaving the branch alone" leaves_nothing job-legacy legacy-owners "$H"

H=$(tip_now restore-report)
prep job-retired 46 restore-report "$H" "$B"
check "a branch that brings a retired table back needs an agent" line "NEEDS-AGENT 46 retired generated tables are tracked:*pairs.tsv"
check "recorded as that" test "$(reason_of job-retired)" == "conflict/retired/-"
check "leaving the branch alone" leaves_nothing job-retired restore-report "$H"

no_drift
drift MAJIK_UPDATE_DECK_COVERAGE $COVERAGE 'deck\tlist\tcard\tcopies\tstatus\tdetail\nBurn\tmain\tBolt\t4\tcannot be cast\t\n'
H=$(tip_now j-regress)
prep job-regress 47 j-regress "$H" "$B"
check "a regeneration that makes a card worse needs an agent" line "NEEDS-AGENT 47 *regression*Bolt*"
check "recorded as a failed regeneration" test "$(reason_of job-regress)" == "conflict/regeneration/-"
check "leaving the branch alone" leaves_nothing job-regress j-regress "$H"
no_drift
H=$(tip_now j-fail)
FAKE_DOTNET=fail prep job-fail 48 j-fail "$H" "$B"
check "a generator that fails needs an agent" line "NEEDS-AGENT 48 *regeneration failed*"
local_logs_only() { [[ $OUT != *"$TMPDIR"* && $(field job-fail what) != *"$TMPDIR"* ]]; }
check "local log paths stay out of the new summary and result" local_logs_only
check "recorded as a failed regeneration" test "$(reason_of job-fail)" == "conflict/regeneration/-"
check "leaving the branch alone" leaves_nothing job-fail j-fail "$H"
no_drift
FAKE_DOTNET=checkfail prep job-guard 49 j-old "$(tip_now j-old)" "$B"
check "a guard that fails after regeneration is not published either" line "NEEDS-AGENT 49 *"
check "and keeps no candidate" test -z "$(job_ref job-guard)"

H=$(tip_now j-weird)
no_drift
prep job-weird 50 j-weird "$H" "$B"
check "paths with a space, a dash and an accent are named in the line" line "NEEDS-AGENT 50 *sp ace.cs*é -dash.cs*"
check "and in one line of the result" test "$(grep -c . "$JOBS/job-weird/result")" == 13
if [[ $newline_files == 1 ]]; then
    H=$(tip_now j-newline)
    prep job-newline 51 j-newline "$H" "$B"
    check "a path with a line break in it needs an agent" line "NEEDS-AGENT 51 *"
    check "and cannot break the line format of the result" test "$(grep -c . "$JOBS/job-newline/result")" == 13
    check "or be read back as a result" bash -c 'source "$1"; read_result "$2"' _ "$here/pr-refresh.sh" "$JOBS/job-newline/result"
else
    echo "skip a path with a line break (this file system refuses it)"
fi

# -- a red run, or none, says nothing about a merge that only brings main in
no_drift
pr OPEN j-red CONFLICTING - false -
failed_run Majik.Core.Tests.Rules.RealTests.Breaks
H=$(tip_now j-red)
GH_FORBID=1 prep job-red 52 j-red "$H" "$B"
check "a draft whose last run is red is still prepared" line "PREPARED 52 (refreshed; *"
check "without asking GitHub about it" no_gh_call
check "and without pushing" test "$(tip_now j-red)" == "$H"
check "a new head is still judged by its own CI (the watcher's part): nothing is enqueued" not_called
disc job-red

# -- the world moves while the build runs
no_drift
H=$(tip_now j-main-moves)
rm -f "$T/during-done"
cat >"$T/during-main.sh" <<DURING
#!/usr/bin/env bash
[[ ! -e "$T/during-done" ]] || exit 0
: >"$T/during-done"
cd "$OTHER" && git fetch -q origin && git switch -q -C main origin/main && echo again >main-again.txt && git add -A && git commit -qm 'main moves again' && git push -q origin main
DURING
FAKE_DURING=$T/during-main.sh prep job-main-moves 53 j-main-moves "$H" "$B"
check "main moves during the build: the candidate is still prepared" line "PREPARED 53 *"
check "main did move" test "$(tip_now main)" != "$B"
check "it merges the main it was given, not the newer one" test "$(parents_of "$(job_ref job-main-moves)")" == "$(job_ref job-main-moves) $H $B"
check "that main is an ancestor of the new one, so the watcher can trial-merge the candidate" git -C "$T/origin.git" merge-base --is-ancestor "$B" main
git pull -q --ff-only origin main
B2=$(git rev-parse main)
prep job-main-gone 54 j-clean "$(tip_now j-clean)" 0123456789abcdef0123456789abcdef01234567
check "a main that is no commit of main is refused" line "SKIPPED 54 (the main to merge, *"
check "and nothing is kept" test -z "$(job_ref job-main-gone)"
pub job-main-moves 53 j-main-moves "$H"
check "publishing after main moved pushes the candidate as it is" line "REFRESHED 53 (published *"
H=$(tip_now j-old)
prep job-pinned 71 j-old "$H" "$B"
check "a main older than the newest is merged as it was given" test "$(parents_of "$(job_ref job-pinned)")" == "$(job_ref job-pinned) $H $B"
check "though main has moved on since" test "$B" != "$B2"
disc job-pinned

# -- the builder pushes while the build runs, or before it starts
no_drift
H=$(tip_now j-race)
rm -f "$T/during-done"
DURING_BRANCH=j-race FAKE_DURING=$T/during-push.sh prep job-race 55 j-race "$H" "$B2"
check "the builder pushes during the build: the candidate is prepared for the old head" line "PREPARED 55 *"
check "the builder's push is there" test "$(tip_now j-race)" != "$H"
builder_head=$(tip_now j-race)
pub job-race 55 j-race "$H"
check "publishing is refused: the branch is not at the head the job was made for" line "SKIPPED 55 (the branch moved:*"
check "the builder's commit stays the head" test "$(tip_now j-race)" == "$builder_head"
check "the candidate is kept for the watcher to discard" test -n "$(job_ref job-race)"
disc job-race
check "discarding drops the ref" test -z "$(job_ref job-race)"
check "and the result" test ! -e "$JOBS/job-race"
disc job-race
check "discarding twice is no error" line "DISCARDED job-race"

H=$(tip_now j-stale)
builder_push j-stale
prep job-stale 56 j-stale "$H" "$B2"
check "a branch that moved before the fetch is not prepared" line "SKIPPED 56 (the branch moved: it was at $H*"
check "the result says stale" test "$(field job-stale outcome)" == stale
check "no candidate is kept" test -z "$(job_ref job-stale)"

# a fork's branch of the same name is no head of this repository's
prep job-fork 57 j-clean "$(git rev-parse HEAD)" "$B2"
check "a head that is not the branch's is refused as one that moved" line "SKIPPED 57 (the branch moved*"

# -- deleted and rewound branches
H=$(tip_now j-del)
prep job-del 58 j-del "$H" "$B2"
git push -q origin :j-del
pub job-del 58 j-del "$H"
check "a branch deleted meanwhile is refused" line "SKIPPED 58 (the branch moved:*"
check "and not made again" test -z "$(git ls-remote "$T/origin.git" refs/heads/j-del)"
disc job-del
H=$(tip_now j-rew)
prep job-rew 59 j-rew "$H" "$B2"
git -C "$T/origin.git" update-ref refs/heads/j-rew "$(git -C "$T/origin.git" rev-parse "$H^")"
pub job-rew 59 j-rew "$H"
check "a branch rewound meanwhile is refused, though the candidate would fast-forward it" line "SKIPPED 59 (the branch moved*"
check "and stays where it was rewound to" test "$(tip_now j-rew)" == "$(git -C "$T/origin.git" rev-parse "$H^")"
disc job-rew

# -- two drafts that both conflict with main are independent
no_drift
HA=$(tip_now j-two-a)
HB=$(tip_now j-two-b)
prep job-two-a 60 j-two-a "$HA" "$B2"
prep job-two-b 61 j-two-b "$HB" "$B2"
check "each candidate holds its own branch only" test "$(parents_of "$(job_ref job-two-a)")|$(parents_of "$(job_ref job-two-b)")" == "$(job_ref job-two-a) $HA $B2|$(job_ref job-two-b) $HB $B2"
pub job-two-a 60 j-two-a "$HA"
check "one is published" line "REFRESHED 60 *"
check "and the other is untouched by it" test "$(tip_now j-two-b)" == "$HB"
pub job-two-b 61 j-two-b "$HB"
check "and published in its turn" line "REFRESHED 61 *"

# A real receive-pack refusal against the bare origin sends no follow-up transport.
mkdir -p "$T/observe-bin"
real_git=$(command -v git)
cat >"$T/observe-bin/git" <<'GIT'
#!/usr/bin/env bash
args=("$@")
while [[ $1 == -C || $1 == -c ]]; do shift 2; done
case $1 in
    push|fetch|ls-remote) echo "$1" >>"$TRANSPORT_CALLS" ;;
    update-ref)
        if [[ ${PAUSE_AT_REF:-} == "${2:-}" ]]; then
            "$REAL_GIT" "${args[@]}" || exit
            : >"$PAUSE_STARTED"
            for _ in $(seq 1200); do [[ ! -f $PAUSE_RELEASE ]] || break; sleep 0.1; done
            exit 0
        fi ;;
esac
exec "$REAL_GIT" "${args[@]}"
GIT
chmod +x "$T/observe-bin/git"
H=$(tip_now j-refused)
prep job-refused 63 j-refused "$H" "$B2"
cat >"$T/origin.git/hooks/pre-receive" <<'HOOK'
#!/usr/bin/env bash
echo 'You have exceeded a secondary rate limit' >&2
exit 1
HOOK
chmod +x "$T/origin.git/hooks/pre-receive"
PATH="$T/observe-bin:$PATH" REAL_GIT="$real_git" TRANSPORT_CALLS="$T/publish-calls" \
    GH_FORBID=1 pub job-refused 63 j-refused "$H"
check "a server refusal is reported without another remote call" test "$(cat "$T/publish-calls")" == push
check "the failure is left for the caller to handle" line "SKIPPED 63 (push refused*"
check "the refusal diagnostic is available to the caller" grep -q 'secondary rate limit' "$T/stderr"
check "the refused publish makes no GitHub API call" no_gh_call
check "the refused push keeps the prepared candidate and branch" test \
    "$(field job-refused outcome)/$(job_ref job-refused)/$(tip_now j-refused)" == "prepared/$(field job-refused candidate)/$H"
rm "$T/origin.git/hooks/pre-receive"
git push -q origin "$(job_ref job-refused):refs/heads/j-refused"  # remote acceptance before recording the result
pub job-refused 63 j-refused "$H"
check "a candidate already accepted is recorded without changing the branch again" line "REFRESHED 63 (published *"

# -- a candidate or a result that is not what was prepared is not published
H=$(tip_now j-tamper)
prep job-tamper 62 j-tamper "$H" "$B2"
cand=$(job_ref job-tamper)
tree=$(git rev-parse "$cand^{tree}")
pub job-tamper 62 j-tamper "$(git rev-parse HEAD)"
check "the wrong head is refused" line "SKIPPED 62 (the result of job job-tamper is for another*"
pub job-tamper 63 j-tamper "$H"
check "the wrong pull request is refused" line "SKIPPED 63 (the result of job job-tamper is for another*"
pub job-tamper 62 j-clean "$H"
check "the wrong branch is refused" line "SKIPPED 62 (the result of job job-tamper is for another*"
REFRESH_NOW=$(($(date +%s) + 3601)) pub job-tamper 62 j-tamper "$H"
check "a result over an hour old is refused" line "SKIPPED 62 (the result of job job-tamper is 36* s old: prepare it again)"
REFRESH_NOW=1 pub job-tamper 62 j-tamper "$H"
check "a result from the future is refused" line "SKIPPED 62 (the result of job job-tamper is -* s old*"
git update-ref -d refs/pr-refresh-jobs/job-tamper
pub job-tamper 62 j-tamper "$H"
check "a candidate that is gone is refused" line "SKIPPED 62 (the candidate of job job-tamper is gone)"
fake=$(git commit-tree "$tree" -p "$H" -m one-parent)
git update-ref refs/pr-refresh-jobs/job-tamper "$fake"
sed -i "s/^candidate\t.*/candidate\t$fake/" "$JOBS/job-tamper/result"
pub job-tamper 62 j-tamper "$H"
check "a candidate that is not a merge of the main is refused" line "SKIPPED 62 (the candidate of job job-tamper is not the merge*"
fake=$(git commit-tree "$tree" -p "$H" -p "$B2" -p "$B" -m three-parents)
git update-ref refs/pr-refresh-jobs/job-tamper "$fake"
sed -i "s/^candidate\t.*/candidate\t$fake/" "$JOBS/job-tamper/result"
pub job-tamper 62 j-tamper "$H"
check "so is one with a third parent" line "SKIPPED 62 (the candidate of job job-tamper is not the merge*"
fake=$(git commit-tree "$tree" -p "$H" -p "$B" -m other-main)
git update-ref refs/pr-refresh-jobs/job-tamper "$fake"
sed -i "s/^candidate\t.*/candidate\t$fake/" "$JOBS/job-tamper/result"
pub job-tamper 62 j-tamper "$H"
check "and one of another main than the result names" line "SKIPPED 62 (the candidate of job job-tamper is not the merge*"
fake=$(git commit-tree "$tree" -p "$H" -p "$B2" -m unsigned)
git update-ref refs/pr-refresh-jobs/job-tamper "$fake"
sed -i "s/^candidate\t.*/candidate\t$fake/" "$JOBS/job-tamper/result"
pub job-tamper 62 j-tamper "$H"
check "a two-parent candidate without the automation sign-off is refused" line "SKIPPED 62 (the candidate of job job-tamper lacks the signed automation message)"
sed -i "s/^candidate\t.*/candidate\t$cand/" "$JOBS/job-tamper/result"
printf 'extra\tkey\n' >>"$JOBS/job-tamper/result"
pub job-tamper 62 j-tamper "$H"
check "a result with a key it does not know is no result" line "SKIPPED 62 (job job-tamper has no readable result)"
sed -i '$d' "$JOBS/job-tamper/result"
printf 'pr\t62\n' >>"$JOBS/job-tamper/result"
pub job-tamper 62 j-tamper "$H"
check "nor one with a key twice" line "SKIPPED 62 (job job-tamper has no readable result)"
sed -i '$d' "$JOBS/job-tamper/result"
sed -i '$d' "$JOBS/job-tamper/result"
pub job-tamper 62 j-tamper "$H"
check "nor one that lacks a key" line "SKIPPED 62 (job job-tamper has no readable result)"
check "none of it moved the branch" test "$(tip_now j-tamper)" == "$H"
pub job-nothing 62 j-tamper "$H"
check "a job that was never prepared has no result" line "SKIPPED 62 (job job-nothing has no readable result)"
prep job-tamper 62 j-tamper "$H" "$B2"
check "a job name is used once" line "SKIPPED 62 (job job-tamper already exists*"
check "and its first ref is still there" test "$(job_ref job-tamper)" == "$fake"
disc job-tamper

# -- the arguments are checked
for bad in '../x' '-x' 'a/b' 'a b' ''; do
    prep "$bad" 70 j-old "$(tip_now j-old)" "$B2"
    check "the job name '$bad' is refused" test "$CODE" == 2 -o "$OUT" == "SKIPPED 70 (not a job name)"
done
prep job-bad 70 main "$(tip_now main)" "$B2"
check "main is never prepared for" line "SKIPPED 70 (not a branch that is pushed to)"
prep job-bad 70 gh-readonly-queue/main/pr-1-x "$B2" "$B2"
check "nor a merge queue branch" line "SKIPPED 70 (not a branch that is pushed to)"
prep job-bad 70 -x "$B2" "$B2"
check "nor a branch that looks like an option (it is read as one: a usage error)" test "$CODE" == 2
prep job-bad 70 'a b' "$B2" "$B2"
check "nor a name git would refuse" line "SKIPPED 70 (not a branch that is pushed to)"
prep job-bad 70 j-old abc "$B2"
check "a head that is not a full commit id is refused" line "SKIPPED 70 (the head and the main are full commit ids)"
prep job-bad x j-old "$(tip_now j-old)" "$B2"
check "so is a pull request that is no number" line "SKIPPED job-bad (not a pull request number)"
check "none of those made a job" test ! -e "$JOBS/job-bad" -a ! -e "$T/x"
for argv in "--prepare job j-old $B2 $B2" "--prepare --dry-run job 1 j-old $B2 $B2" "--prepare --regenerate job 1 j-old $B2 $B2" "--publish job 1 j-old" \
    "--discard" "--discard a b" "--prepare --publish job 1 j-old $B2 $B2" "--merge-only --branch j-old" "--publish --dry-run job 1 j-old $B2" \
    "--publish --no-regenerate job 1 j-old $B2" "--prepare --rerun-flaky job 1 j-old $B2 $B2"; do
    # shellcheck disable=SC2086  # the words are the point
    tools/pr-refresh.sh --jobs-dir "$JOBS" $argv >/dev/null 2>&1; code=$?
    check "a call that does not fit is a usage error: $argv" test "$code" == 2
done
tools/pr-refresh.sh --merge-only --regenerate 1 >/dev/null 2>&1; code=$?
check "merge-only cannot force a regeneration-only commit" test "$code" == 2

# -- an interrupted preparation leaves nothing half done
no_drift
drift MAJIK_UPDATE_CARD_RECORDS $RECORD "$(a_drift regenerated-j)"
H=$(tip_now j-slow)
rm -f "$T/slow-started"
FAKE_DURING=$T/during-slow.sh tools/pr-refresh.sh --jobs-dir "$JOBS" --prepare job-term 80 j-slow "$H" "$B2" >"$T/term-out" 2>&1 &
pid=$!
for _ in $(seq 150); do [[ -e $T/slow-started ]] && break; sleep 0.2; done
kill -TERM "$pid" 2>/dev/null
wait "$pid"; code=$?
check "a preparation that is stopped ends as an interrupted one" test "$code" == 130
check "it keeps no candidate" test -z "$(job_ref job-term)"
check "and no result or folder of a job" test ! -e "$JOBS/job-term"
check "and the branch is untouched" test "$(tip_now j-slow)" == "$H"
check "no worktree, ref or temporary folder is left" no_leftovers
# Hard-kill a prepare after the signed merge is reachable but before the result
# or cleanup. A concurrent prepare of the same job must leave the first alone.
PATH="$T/observe-bin:$PATH" REAL_GIT="$real_git" TRANSPORT_CALLS="$T/abandoned-calls" \
    PAUSE_AT_REF=refs/pr-refresh-jobs/job-abandoned PAUSE_STARTED="$T/job-committed" PAUSE_RELEASE="$T/job-release" \
    tools/pr-refresh.sh --jobs-dir "$JOBS" --prepare job-abandoned 81 j-slow "$H" "$B2" >"$T/kill-out" 2>&1 &
pid=$!
for _ in $(seq 150); do [[ -e $T/job-committed ]] && break; sleep 0.2; done
abandoned=$(job_ref job-abandoned)
check "the paused job has a candidate, fetch ref and registered worktree" test \
    -n "$abandoned" -a -n "$(git for-each-ref refs/pr-refresh-job-heads/job-abandoned)" -a "$(git worktree list | wc -l)" == 2
prep job-abandoned 81 j-slow "$H" "$B2"
check "a concurrent prepare of the same PR and job is refused" line "SKIPPED 81 (job job-abandoned already exists*"
check "the first job still owns the candidate" test "$(job_ref job-abandoned)" == "$abandoned"
GIT_COMMITTER_DATE=2000-01-01T00:00:00Z prep job-contender 81 j-slow "$H" "$B2"
check "a different job for the same PR can prepare independently" line "PREPARED 81 *"
check "each job keeps its own candidate" test "$(job_ref job-abandoned)" == "$abandoned" -a "$(job_ref job-contender)" != "$abandoned"
kill -KILL "$pid" 2>/dev/null
wait "$pid"; code=$?
: >"$T/job-release"
check "the interrupted job actually died before reporting" test "$code" == 137
pub job-abandoned 81 j-slow "$H"
check "a job with no result is not published" line "SKIPPED 81 (job job-abandoned has no readable result)"
disc job-abandoned
check "and discarding it clears the ref and the folder" test -z "$(job_ref job-abandoned)" -a ! -e "$JOBS/job-abandoned"
check "and clears the registered worktree and fetch ref" test \
    "$(git worktree list | wc -l)" == 1 -a -z "$(git for-each-ref refs/pr-refresh-job-heads)"
prep job-abandoned 81 j-slow "$H" "$B2"
check "the discarded job can be prepared again" line "PREPARED 81 *"
pub job-contender 81 j-slow "$H"
check "the first publication succeeds" line "REGENERATED 81 (published *"
contender=$(tip_now j-slow)
pub job-abandoned 81 j-slow "$H"
check "the competing candidate is stale after the first publication" line "SKIPPED 81 (the branch moved:*"
check "the stale candidate cannot overwrite the first" test "$(tip_now j-slow)" == "$contender"
disc job-abandoned

# -- the holder's merge: --merge-only
no_drift
pr OPEN j-mo MERGEABLE - false -
H=$(tip_now j-mo)
run --merge-only 7
check "a branch behind main with no conflict is not merged" line "SKIPPED 7 (no conflict: the queue tests the merge)"
check "nothing is pushed" test "$(tip_now j-mo)" == "$H"
check "with no queue action, build or test" test ! -e "$FAKE_GH/calls" -a ! -e "$FAKE_GH/dotnet-calls"
check "and no worktree or ref is left" no_leftovers
check "and the exit code is 0" test "$CODE" == 0
rm -f "$FAKE_GH/pr-reads"
run --merge-only --even-if-clean 7
check "--even-if-clean merges and pushes a pull request out of the queue" line "REFRESHED 7 (merge only*"
check "as the merge of its head and main" test "$(parents_of "$(tip_now j-mo)")" == "$(tip_now j-mo) $H $B2"
check "the pull request was read once" test "$(wc -l <"$FAKE_GH/pr-reads")" == 1
check "no queue action, enqueue, re-run or mutation" not_called
check "no worktree or ref is left" no_leftovers
rm -f "$FAKE_GH/pr-reads"
GH_REFUSE=1 run --merge-only 7 8
check "the holder command stops its batch on a GitHub refusal" test "$(wc -l <"$FAKE_GH/pr-reads")" == 1
check "the refusal is reflected in a single summary" test "$(wc -l <<<"$OUT")" == 1
pr OPEN j-mo MERGEABLE - false -
run --merge-only 7
check "one that holds main is left alone" line "SKIPPED 7 (up to date with main)"
check "and nothing is called" not_called

pr OPEN j-mo-queue MERGEABLE QUEUED false -
H=$(tip_now j-mo-queue)
run --merge-only 7
check "a queue entry is left alone" line "SKIPPED 7 (in the merge queue as queued: settle that first)"
pr OPEN j-mo-unmergeable CONFLICTING UNMERGEABLE false -
H2=$(tip_now j-mo-unmergeable)
run --merge-only 7
check "an unmergeable one is not taken out of the queue" line "SKIPPED 7 (in the merge queue as unmergeable*"
check "nothing is dequeued" not_called
check "and neither branch moved" test "$(tip_now j-mo-queue)/$(tip_now j-mo-unmergeable)" == "$H/$H2"
pr OPEN j-mo-auto MERGEABLE - true -
H=$(tip_now j-mo-auto)
run --merge-only 7
check "auto-merge on is left alone" line "SKIPPED 7 (auto-merge is on: turn it off first)"
check "and the branch is untouched" test "$(tip_now j-mo-auto)" == "$H"
pr OPEN j-mo-dropped MERGEABLE - false failed_checks
run --merge-only --even-if-clean 7
check "one the queue dropped is merged" line "REFRESHED 7 (merge only*"
check "and not put back: that is the holder's to decide" not_called
printf 'OPEN\ttrue\tmain\tj-mo-fork\t%s\tMERGEABLE\t-\tfalse\t-\tPR_node\n' "$(tip_now j-mo-fork)" >"$FAKE_GH/pr"
H=$(tip_now j-mo-fork)
run --merge-only 7
check "a pull request from a fork is left alone" line "SKIPPED 7 (from a fork)"
check "whatever the name of its branch" test "$(tip_now j-mo-fork)" == "$H"
printf 'OPEN\tfalse\trelease\tj-mo-fork\t%s\tMERGEABLE\t-\tfalse\t-\tPR_node\n' "$H" >"$FAKE_GH/pr"
run --merge-only 7
check "one that does not target main is left alone" line "SKIPPED 7 (base is release, not main)"
pr OPEN main MERGEABLE - false -
run --merge-only 7
check "main is never pushed to" line "SKIPPED 7 (main is never pushed to)"
pr MERGED j-mo-fork MERGEABLE - false -
run --merge-only 7
check "a merged pull request is skipped" line "SKIPPED 7 (merged)"
run --merge-only seven
check "and a name is no pull request" line "SKIPPED seven (not a pull request number)"

pr OPEN j-mo-moved MERGEABLE - false -
H=$(tip_now j-mo-moved)
builder_push j-mo-moved
run --merge-only 7
check "a branch that moved since the pull request was read is not merged" line "SKIPPED 7 (the branch moved: it was at $H*"
check "the builder's push stands" test "$(tip_now j-mo-moved)" != "$H"

no_drift
drift MAJIK_UPDATE_CARD_RECORDS $RECORD "$(a_drift regenerated-j)"
pr OPEN j-mo-race MERGEABLE - false -
H=$(tip_now j-mo-race)
rm -f "$T/during-done"
DURING_BRANCH=j-mo-race FAKE_DURING=$T/during-push.sh run --merge-only 7
check "a builder who pushes while the tables are rebuilt is not overwritten" line "SKIPPED 7 (push refused*"
check "their commit stays the head" test "$(git -C "$T/origin.git" log -1 --format=%s j-mo-race)" == during
check "and the merge was not pushed" bash -c '! git -C "$1" merge-base --is-ancestor "$2" j-mo-race' _ "$T/origin.git" "$B2"
no_drift

drift MAJIK_UPDATE_CARD_RECORDS $RECORD "$(a_drift regenerated-j)"
pr OPEN j-mo-rew MERGEABLE - false -
H=$(tip_now j-mo-rew)
rewound=$(git -C "$T/origin.git" rev-parse "$H^")
rm -f "$T/during-done"
DURING_BRANCH=j-mo-rew FAKE_DURING=$T/during-rewind.sh run --merge-only 7
check "a branch rewound while the tables are rebuilt is not pushed over, though the merge would fast-forward it" line "SKIPPED 7 (push refused*"
check "and stays where it was rewound to" test "$(tip_now j-mo-rew)" == "$rewound"
no_drift

git -C "$OTHER" fetch -q origin && git -C "$OTHER" switch -q -C j-mo-source origin/j-mo-source &&
    echo "class Source { int a = 30; }" >"$OTHER/Majik.Core/Source.cs" && git -C "$OTHER" add -A && git -C "$OTHER" commit -qm src && git -C "$OTHER" push -q origin j-mo-source
printf 'OPEN\tfalse\tmain\tj-mo-source\t%s\tCONFLICTING\t-\tfalse\t-\tPR_node\n' "$(tip_now j-mo-source)" >"$FAKE_GH/pr"
H=$(tip_now j-mo-source)
echo 'class Source { int a = 31; }' >Majik.Core/Source.cs
git commit -qam 'main moves the source' && git push -q origin main
B3=$(git rev-parse main)
run --merge-only 7
check "a conflict in source needs an agent" line "NEEDS-AGENT 7 *Majik.Core/Source.cs*"
check "and the branch is untouched" test "$(tip_now j-mo-source)" == "$H"

pr OPEN j-mo-dry MERGEABLE - false -
H=$(tip_now j-mo-dry)
run --dry-run --merge-only 7
check "a dry run of a branch with no conflict says it would not merge" line "SKIPPED 7 (no conflict: the queue tests the merge)"
run --dry-run --merge-only --even-if-clean 7
check "a dry run says what it would do" line "REFRESHED 7 (merge only(dry run: nothing pushed))"
check "and pushes nothing" test "$(tip_now j-mo-dry)" == "$H"
check "main was never pushed to by any of it" test "$(tip_now main)" == "$B3"
check "no job left a ref behind" test -z "$(git for-each-ref refs/pr-refresh-jobs)"
check "no worktree, ref or temporary folder is left at the end" no_leftovers

# -- --merge-only merges main in only for a reason (356290883, slice S5). The judge is
# git's own trial merge, which is what GitHub and the queue see.
git switch -q main
git pull -q --ff-only origin main
branch j-why-rows 'growth why-branch'
branch j-why-clean 'echo why >j-why.txt'
git switch -q --orphan j-why-orphan && git commit -q --allow-empty -m orphan && git push -q origin j-why-orphan && git switch -q main
growth why-main
git commit -qam 'main adds a row beside the branch' && git push -q origin main
B4=$(git rev-parse main)

pr OPEN j-why-rows UNKNOWN - false -
H=$(tip_now j-why-rows)
# The clone has the row driver installed, which resolves this; GitHub does not.
git config merge.majik-rows.driver "\"$(command -v python || command -v python3)\" scripts/merge-rows.py %O %A %B %P"
check "with the row driver this clone merges the branch cleanly" git merge-tree --write-tree "$H" "$B4"
run --merge-only 7
git config --unset merge.majik-rows.driver
check "a text conflict that only the row driver resolves is merged" line "RE*ED 7 (merge only*"
check "as the merge of its head and main" test "$(parents_of "$(tip_now j-why-rows)")" == "$(tip_now j-why-rows) $H $B4"
check "with both rows" test "$(file j-why-rows Majik.TestSupport/ratchet-growth.tsv | grep -c 'why-')" == 2

pr OPEN j-why-clean UNKNOWN - false -
H=$(tip_now j-why-clean)
run --merge-only 7
check "an unknown mergeability is settled by the trial merge: clean, so not merged" line "SKIPPED 7 (no conflict: the queue tests the merge)"
pr OPEN j-why-orphan UNKNOWN - false -
H2=$(tip_now j-why-orphan)
run --merge-only 7
check "an unknown mergeability is not clean: a trial merge that fails says so" line "SKIPPED 7 (could not trial-merge main, see the local log)"
check "and neither branch moved" test "$(tip_now j-why-clean)/$(tip_now j-why-orphan)" == "$H/$H2"
pr OPEN j-why-clean CONFLICTING - false -
run --merge-only 7
check "a conflict GitHub reports is a reason, whatever the trial merge says" line "REFRESHED 7 (merge only*"
check "and it holds main" bash -c 'git -C "$1" merge-base --is-ancestor "$2" j-why-clean' _ "$T/origin.git" "$B4"
tools/pr-refresh.sh --even-if-clean 7 >/dev/null 2>&1; code=$?
check "--even-if-clean is for --merge-only" test "$code" == 2
check "no worktree or ref is left" no_leftovers

# -- the result is written whole or not at all (carried from the review of the first pull request, #6210)
# The writer is stopped half way through, after the first lines are in its temporary
# file, by a clock that waits; a reader looks, then the writer is killed outright.
mkdir -p "$JOBS/atomic"
half_write() { # half_write <outcome>: write_result for job "atomic", held back at its time line
    rm -f "$T/write-midway" "$T/write-release"
    (
        source "$here/pr-refresh.sh"
        JOBS_DIR=$JOBS J_JOB=atomic J_PR=90 J_BRANCH=j-old J_HEAD=$B2 J_MAIN=$B3
        # Bounded: a writer that is left behind must end, not hold the suite's output open.
        now() { : >"$T/write-midway"; for _ in $(seq 600); do [[ ! -e $T/write-release ]] || break; sleep 0.1; done; echo 1800000000; }
        write_result "$1" refreshed - "$B2" - -
    ) &
    writer=$!
    for _ in $(seq 100); do [[ -e $T/write-midway ]] && break; sleep 0.1; done
}
partial_tmp() { local f; for f in "$JOBS"/atomic/result.tmp.*; do [[ -f $f ]] && (($(grep -c . "$f") > 0 && $(grep -c . "$f") < 13)) && return 0; done; return 1; }
half_write prepared
check "the writer is half way: its temporary file holds some of the lines" partial_tmp
check "a reader sees no result while it is" test ! -e "$JOBS/atomic/result"
kill -KILL "$writer" 2>/dev/null
: >"$T/write-release"
wait "$writer" 2>/dev/null
check "a write that is killed leaves no result" test ! -e "$JOBS/atomic/result"
check "and nothing a reader could take for one" bash -c 'source "$1"; ! read_result "$2"' _ "$here/pr-refresh.sh" "$JOBS/atomic/result"
rm -f "$JOBS"/atomic/result.tmp.*
(
    source "$here/pr-refresh.sh"
    JOBS_DIR=$JOBS J_JOB=atomic J_PR=90 J_BRANCH=j-old J_HEAD=$B2 J_MAIN=$B3
    write_result prepared refreshed - "$B2" - -
)
whole=$(sha1sum <"$JOBS/atomic/result")
check "a whole write is a result a reader accepts" bash -c 'source "$1"; read_result "$2"' _ "$here/pr-refresh.sh" "$JOBS/atomic/result"
half_write published
check "a write over a result is half way too" partial_tmp
check "and the reader still sees the whole old one" test "$(sha1sum <"$JOBS/atomic/result")" == "$whole"
kill -KILL "$writer" 2>/dev/null
: >"$T/write-release"
wait "$writer" 2>/dev/null
check "a killed rewrite leaves the old result as it was" test "$(sha1sum <"$JOBS/atomic/result")" == "$whole"
check "still readable" bash -c 'source "$1"; read_result "$2"' _ "$here/pr-refresh.sh" "$JOBS/atomic/result"
rm -rf "$JOBS/atomic" "$T/write-midway" "$T/write-release"

# -- the pre-push guard, clause by clause (the same hook and environment as the publish)
# Each case breaks one clause only, so that a hook without it lets the push through.
GUARD_ORIGIN=$T/guard-origin.git
GUARD_CLONE=$T/guard-clone
git init -q "$GUARD_CLONE"
git -C "$GUARD_CLONE" commit -q --allow-empty -m one && g1=$(git -C "$GUARD_CLONE" rev-parse HEAD)
git -C "$GUARD_CLONE" commit -q --allow-empty -m two && g2=$(git -C "$GUARD_CLONE" rev-parse HEAD)
git -C "$GUARD_CLONE" commit -q --allow-empty -m three && g3=$(git -C "$GUARD_CLONE" rev-parse HEAD)
mkdir -p "$T/guard-hook"
( source "$here/pr-refresh.sh"; push_guard "$T/guard-hook" )
guard_origin() { # guard_origin: both branches at the first commit
    rm -rf "$GUARD_ORIGIN"
    git init -q --bare "$GUARD_ORIGIN"
    git -C "$GUARD_CLONE" push -q "$GUARD_ORIGIN" "$g1:refs/heads/guarded" "$g1:refs/heads/other"
}
guard_push() { # guard_push <refspec> <branch> <old> <new>: the push guarded_push makes, with those answers
    env LC_ALL=C "PR_REFRESH_GUARD_BRANCH=$2" "PR_REFRESH_GUARD_OLD=$3" "PR_REFRESH_GUARD_NEW=$4" \
        GIT_CONFIG_COUNT=1 GIT_CONFIG_KEY_0=core.hooksPath "GIT_CONFIG_VALUE_0=$T/guard-hook" \
        git -C "$GUARD_CLONE" push --porcelain "$GUARD_ORIGIN" "$1" >"$T/guard-out" 2>&1
}
guarded_at() { [[ $(git -C "$GUARD_ORIGIN" rev-parse refs/heads/guarded) == "$1" && $(git -C "$GUARD_ORIGIN" rev-parse refs/heads/other) == "$2" ]]; }
guard_origin
guard_push "$g2:refs/heads/guarded" guarded "$g1" "$g2"; code=$?
check "all three answers right: the push goes through" test "$code" == 0
check "and moves the branch" guarded_at "$g2" "$g1"
guard_origin
guard_push "$g2:refs/heads/other" guarded "$g1" "$g2"; code=$?
check "another destination than the guarded branch is refused (the remote is at the right head)" test "$code" != 0
check "with the guard's message" grep -q 'guarded push found an unexpected ref or head' "$T/guard-out"
check "and neither branch moved" guarded_at "$g1" "$g1"
guard_origin
guard_push "$g3:refs/heads/guarded" guarded "$g1" "$g2"; code=$?
check "another commit than the guarded one is refused (the branch and the head are right)" test "$code" != 0
check "with the guard's message too" grep -q 'guarded push found an unexpected ref or head' "$T/guard-out"
check "and the branch did not move" guarded_at "$g1" "$g1"
guard_origin
guard_push "$g2:refs/heads/guarded" guarded "$g2" "$g2"; code=$?
check "a remote that is not at the head the guard expects is refused" test "$code" != 0
check "and the branch did not move" guarded_at "$g1" "$g1"
PR_REFRESH_GUARD_URL=https://github.com/Majik-Gaming/majik.git guard_push "$g2:refs/heads/guarded" guarded "$g1" "$g2"; code=$?
check "the actual destination URL is checked before any ref moves" test "$code" != 0
check "and neither branch moved when only the URL differs" guarded_at "$g1" "$g1"
guard_origin
rm -rf "$GUARD_ORIGIN" "$T/guard-hook" "$GUARD_CLONE"

# -- publishing with the main of the moment: the candidate must still merge with it
git switch -q main
git pull -q --ff-only origin main
echo base >pm-shared.txt
git add -A && git commit -qm 'a shared file' && git push -q origin main
branch j-pm-clean 'echo pm >j-pm-clean.txt'
branch j-pm-conf 'echo branch-side >pm-shared.txt'
branch j-pm-same 'echo same >j-pm-same.txt'
branch j-pm-fork 'echo fork >j-pm-fork.txt'
echo p >pm-base-move.txt
git add -A && git commit -qm 'main moves after the branches were cut' && git push -q origin main
Bp=$(git rev-parse main)
no_drift
Hc=$(tip_now j-pm-clean); Hx=$(tip_now j-pm-conf); Hs=$(tip_now j-pm-same)
git -C "$T/clone" fetch -q origin
prep job-pm-clean 100 j-pm-clean "$Hc" "$Bp"
prep job-pm-conf 101 j-pm-conf "$Hx" "$Bp"
prep job-pm-same 102 j-pm-same "$Hs" "$Bp"
check "the three are prepared" test "$(job_ref job-pm-clean)$(job_ref job-pm-conf)$(job_ref job-pm-same)" != ""
git -C "$OTHER" fetch -q origin && git -C "$OTHER" switch -q -C main origin/main &&
    echo main-side >"$OTHER/pm-shared.txt" && echo more >"$OTHER/pm-main-more.txt" && git -C "$OTHER" add -A &&
    git -C "$OTHER" commit -qm 'main moves while they wait' && git -C "$OTHER" push -q origin main
Bq=$(git -C "$T/origin.git" rev-parse main)
rm -f "$T/publish-moved"
PATH="$T/observe-bin:$PATH" REAL_GIT="$real_git" TRANSPORT_CALLS="$T/publish-moved" pub job-pm-clean 100 j-pm-clean "$Hc" "$Bq"
check "main moved and the candidate still merges with it: published" line "REFRESHED 100 (published *"
check "a main that moved costs one fetch, then the push" test "$(paste -sd' ' "$T/publish-moved")" == "fetch push"
pub job-pm-conf 101 j-pm-conf "$Hx" "$Bq"
check "main moved and the candidate conflicts with it: refused, naming the file" line "SKIPPED 101 (main moved: the candidate of job job-pm-conf conflicts with it in pm-shared.txt)"
check "the branch is untouched" test "$(tip_now j-pm-conf)" == "$Hx"
check "and the candidate is kept for the watcher to discard" test -n "$(job_ref job-pm-conf)"
rm -f "$T/publish-fetches"
PATH="$T/observe-bin:$PATH" REAL_GIT="$real_git" TRANSPORT_CALLS="$T/publish-fetches" pub job-pm-same 102 j-pm-same "$Hs" "$Bp"
echo "     > transport calls: $(paste -sd' ' "$T/publish-fetches")"
check "the main the candidate holds costs no fetch: the push is the only transport call" test "$(paste -sd' ' "$T/publish-fetches")" == "push"
check "and is published" line "REFRESHED 102 (published *"
prep job-pm-fork 103 j-pm-fork "$(tip_now j-pm-fork)" "$Bp"
pub job-pm-fork 103 j-pm-fork "$(tip_now j-pm-fork)" 0123456789abcdef0123456789abcdef01234567
check "a main that is no commit of main is refused" line "SKIPPED 103 (main moved: 0123456789abcdef0123456789abcdef01234567 is no commit of main)"
pub job-pm-fork 103 j-pm-fork "$(tip_now j-pm-fork)" "$Bp^"
check "a main that is not a full commit id is refused" line "SKIPPED 103 (the current main is a full commit id)"
pub job-pm-fork 103 j-pm-fork "$(tip_now j-pm-fork)" "$(git rev-parse "$Bp^")"
check "a main older than the candidate's is refused" line "SKIPPED 103 (main moved: it does not hold the main of job job-pm-fork)"
tools/pr-refresh.sh --jobs-dir "$JOBS" --publish job-pm-fork 103 j-pm-fork "$(tip_now j-pm-fork)" "$Bq" extra >/dev/null 2>&1; code=$?
check "a sixth argument is a usage error" test "$code" == 2
for job in job-pm-clean job-pm-conf job-pm-same job-pm-fork; do disc "$job"; done
check "no worktree, ref or temporary folder is left" no_leftovers

# ---- a merge that completes a card gets the card's generated definition ----------
# Each branch of the pair proves one line: only the merge has both, and only then
# is the card admitted, so only then does it need its definition.
GENERATED=Majik.Core/CardData/Defined/Generated
card_record() { # card_record <name> <file> <proof of line 1> <proof of line 2>
    record_of "$1" "${3:--}" "${4:--}" >"Majik.Core/CardData/Records/$2.tsv"
}
# A third, proved line between the two keeps their changes apart: git merges it.
apart_record() { # apart_record <proof of line 1> <proof of line 3>
    record_of 'Apart Card' "${1:--}" family:c "${2:--}" >Majik.Core/CardData/Records/apart-card.tsv
}
git switch -q main
git pull -q --ff-only origin main
apart_record '' ''
card_record 'Merge Card' merge-card '' ''
card_record 'Refused Card' refused-card '' ''
card_record 'Factory Card' factory-card '' ''
card_record 'Half Card' half-card '' ''
card_record 'Silent Card' silent-card '' ''
card_record 'Text Card' text-card '' ''
card_record 'Named Card' named-card '' ''
card_record 'Rows Card' rows-card '' ''
card_record 'Guard Card' guard-card '' ''
check "the fixtures are records as the generator writes them" records_read Majik.Core/CardData/Records
mkdir -p Majik.Core/CardData/Factories
# A constant of the card's name that declares nothing: another file's [CardName(CardName)] is not its definition.
printf 'public const string CardName = "Named Card";\n' >Majik.Core/CardData/Factories/NamesACard.cs
printf '[CardName(CardName)]\npublic const string CardName = "Other Card";\n' >Majik.Core/CardData/Factories/OtherCardFactory.cs
# The name through a constant, as PayXLifeSpellsFactory declares it.
printf 'public const string Factory = "Factory Card";\n[CardName(Factory)]\n' >Majik.Core/CardData/Factories/FactoryCardFactory.cs
git add -A && git commit -qm 'partial records' && git push -q origin main
branch pr-completes "card_record 'Merge Card' merge-card family:a ''"
branch pr-completes-dry "card_record 'Merge Card' merge-card family:a ''"
branch pr-completes-off "card_record 'Merge Card' merge-card family:a ''"
branch pr-apart "apart_record family:a ''"
branch pr-apart-off "apart_record family:a ''"
branch pr-silent "card_record 'Silent Card' silent-card family:a ''"
branch pr-refused "card_record 'Refused Card' refused-card family:a ''"
branch pr-factory "card_record 'Factory Card' factory-card family:a ''"
branch pr-half "card_record 'Half Card' half-card family:a ''"
branch pr-text-built "card_record 'Text Card' text-card family:a ''"
branch pr-named "card_record 'Named Card' named-card family:a ''"
branch pr-rows-completes "card_record 'Rows Card' rows-card family:a ''"
branch pr-guard-completes "card_record 'Guard Card' guard-card family:a ''"
apart_record '' family:b
card_record 'Merge Card' merge-card '' family:b
card_record 'Refused Card' refused-card '' family:b
card_record 'Factory Card' factory-card '' family:b
card_record 'Silent Card' silent-card '' family:b
card_record 'Text Card' text-card '' family:b
card_record 'Named Card' named-card '' family:b
card_record 'Rows Card' rows-card '' family:b
card_record 'Guard Card' guard-card '' family:b
git add -A && git commit -qm 'main proves the other lines' && git push -q origin main
generated() { git -C "$T/origin.git" ls-tree --name-only "$1" "$GENERATED/"; }
asked() { grep '^generate ' "$FAKE_GH/dotnet-calls" 2>/dev/null | cut -c10- | paste -sd, -; }
records_after_generate() { sed -n '/^generate /,$p' "$FAKE_GH/dotnet-calls" | grep -q '^MAJIK_UPDATE_CARD_RECORDS '; }
# One run of a test project has the switches of all its writers on its line.
enters_after_generate() { sed -n '/^generate /,$p' "$FAKE_GH/dotnet-calls" | grep -q '^MAJIK_.*MAJIK_UPDATE_ENTERS_INVENTORY '; }

# Rows alone complete it, and the rows-only merge cannot generate: it pushes nothing.
no_drift
# Records merge by row, as the repository's own .gitattributes says.
echo 'Majik.Core/CardData/Records/*.tsv merge=majik-rows' >.git/info/attributes
run --rows-only pr-rows-completes
rm .git/info/attributes
check "a rows-only merge that completes a card is left to the full refresh" line "SKIPPED pr-rows-completes (the merge completes Rows Card, run tools/pr-refresh.sh)"
check "and nothing is pushed" untouched pr-rows-completes

# A guard that asks for games by hand fails after the regeneration: say for which card.
no_drift
FAKE_DOTNET=checkfail run --branch pr-guard-completes
check "a failed guard names the card the merge completes" line "NEEDS-AGENT pr-guard-completes *the merge completes Guard Card, and then: *TheUnprovedCount_OnlyFalls*"
check "and nothing is pushed" untouched pr-guard-completes

no_drift
run --branch pr-completes
check "a merge that completes a card generates its definition" line "REGENERATED pr-completes*MergeCard.cs*"
check "for that card only" test "$(asked)" == 'Merge Card'
check "and pushes it" test "$(generated pr-completes)" == "$GENERATED/MergeCard.cs"
check "the records are written again after it" records_after_generate
check "and the enters inventory" enters_after_generate

no_drift
echo 'line 2: not read whole' >"$FAKE_GH/refuse"
: >"$FAKE_GH/unbuilt"
run --branch pr-refused
check "a refused card needs an agent, with the reason" line "NEEDS-AGENT pr-refused *Refused Card: line 2: not read whole*UnbuiltLineGuardTests does not pass*"
check "and nothing is pushed" untouched pr-refused

# The generator refuses it, but the binders build every line: nothing is missing.
no_drift
rm -f "$FAKE_GH/unbuilt"
run --branch pr-text-built
rm -f "$FAKE_GH/refuse"
check "a refused card that is built from its text is refreshed" line "RE*ED pr-text-built*"
check "after the guard judged it" grep -q '^unbuilt-guard' "$FAKE_GH/dotnet-calls"
check "and no definition is pushed" test -z "$(generated pr-text-built)"

no_drift
: >"$FAKE_GH/generates-nothing"
: >"$FAKE_GH/unbuilt"
run --branch pr-silent
rm -f "$FAKE_GH/generates-nothing" "$FAKE_GH/unbuilt"
check "a card left without a definition needs an agent" line "NEEDS-AGENT pr-silent *Silent Card*"
check "and nothing is pushed" untouched pr-silent

# No conflict and every guard green: only the completion check can see it.
no_drift
run --branch pr-apart
check "a clean text merge that completes a card generates its definition" line "REGENERATED pr-apart*ApartCard.cs*"
check "and pushes it" test "$(generated pr-apart)" == "$GENERATED/ApartCard.cs"

no_drift
run --no-regenerate --branch pr-completes-off
check "--no-regenerate with a conflicted record still pushes the definition" line "REGENERATED pr-completes-off*MergeCard.cs*"

no_drift
run --no-regenerate --branch pr-apart-off
check "--no-regenerate never pushes a clean merge that lacks a definition" line "NEEDS-AGENT pr-apart-off *Apart Card*without --no-regenerate*"
check "the branch is untouched" untouched pr-apart-off

no_drift
run --branch pr-factory
check "a card with a factory needs no definition" line "RE*ED pr-factory*"
check "and none is asked for" test -z "$(asked)"

no_drift
run --branch pr-named
check "a constant that only names the card is no definition" test "$(asked)" == 'Named Card'

no_drift
run --branch pr-half
check "a card that stays partial needs no definition" line "RE*ED pr-half*"
check "and none is asked for" test -z "$(asked)"

no_drift
run --dry-run --branch pr-completes-dry
check "a dry run generates and pushes nothing to the branch" line "REGENERATED pr-completes-dry (dry run*MergeCard.cs*"
check "the branch is untouched" untouched pr-completes-dry
check "no worktree, ref or temporary folder is left" no_leftovers

# -- the branches merge-rows.yml refreshes after a push to main: no draft, no hold, no fork
if command -v python3 >/dev/null 2>&1; then py=python3; else py=python; fi
check "the merge-rows branch filter passes its own cases" "$py" "$here/merge-rows-branches.py" --self-test

if ((failures)); then
    echo "pr-refresh: $failures check(s) failed"
    exit 1
fi
echo "pr-refresh: every check passed"
