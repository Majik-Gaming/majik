#!/usr/bin/env bash
# Brings open pull requests up to date without an agent (#4925): merges main in,
# regenerates every generated table from the merged tree (#5085; they drift with
# no conflict), re-runs known flaky failures and re-enqueues. Git Bash; needs
# git, gh, python and dotnet.
#
#   tools/pr-refresh.sh [--rerun-flaky] [--dry-run] <PR>...
#   tools/pr-refresh.sh [--dry-run] --branch <branch>...   (a branch with no PR)
#   tools/pr-refresh.sh [--dry-run] --rows-only <branch>... (what CI does, #4897)
#   tools/pr-refresh.sh --check-only <PR>...    (reads only, for watcher loops)
#   tools/pr-refresh.sh [--dry-run] --merge-only [--even-if-clean] <PR>...   (the holder's merge, no queue action)
#   tools/pr-refresh.sh [--no-regenerate] [--jobs-dir D] --prepare <job> <PR> <branch> <head> <main>
#   tools/pr-refresh.sh [--jobs-dir D] --publish <job> <PR> <branch> <head> [<current main>]
#   tools/pr-refresh.sh [--jobs-dir D] --discard <job>
#   --regenerate      also rewrite the tables of a branch that already holds main
#                     (done without it when CI failed on generated tables only)
#   --no-regenerate   rewrite only the generated files that conflict
#   --merge-only      for the holder of a pull request (a reviewer's hold, #6178): reads
#                     the pull request once, and merges main in and pushes only when it
#                     is open, from this repository, on main and neither in the merge
#                     queue nor set to auto-merge. No queue action: it never takes the
#                     pull request out of the queue, never sets auto-merge, never
#                     re-runs a check. The push is refused when the branch is not at
#                     the head that was read. A branch with no conflict is not merged
#                     (356290883): the merge queue tests the combination. It has one
#                     when GitHub reports CONFLICTING or a text trial merge with main
#                     conflicts, also where only the row driver resolves it. A
#                     mergeability GitHub has not computed is settled by the trial
#                     merge, and one that cannot be made is not clean: nothing is pushed.
#   --even-if-clean   --merge-only also merges a branch with no conflict: when a check
#                     is red for something main fixed, or the change must use something
#                     that just landed.
#   --prepare, --publish, --discard (the watcher's, #6178): the merge in two steps with
#                     no GitHub API call. --prepare merges the pinned main (full SHA) into the
#                     pinned head (full SHA) of the branch in a throwaway worktree, regenerates
#                     as above, signs the merge commit and does not push; the candidate is
#                     kept by the private ref refs/pr-refresh-jobs/<job> and a versioned result
#                     (one key and value to a line) is written atomically to
#                     <jobs dir>/<job>/result. The jobs dir is --jobs-dir, else PR_REFRESH_JOBS,
#                     else pr-refresh-jobs under the temporary folder. --publish pushes that
#                     candidate to the branch, with an ordinary push that a pre-push guard
#                     refuses unless the branch is still at the head, and only when the
#                     candidate is the merge of exactly that head and that main and the result
#                     is under an hour old. --discard drops the ref, result and any abandoned
#                     worktree after the preparing process has stopped. Publish attempts one Git
#                     push and leaves the result for the caller to reconcile if the push fails.
#                     With a current main (a full SHA of main, the watcher's) --publish first
#                     fetches main and refuses unless the candidate's main is an ancestor of it and
#                     a text merge of the candidate with it is clean ("main moved"); a main that
#                     did not move costs no fetch.
#                     A job name starts with a letter or digit and can also contain dots, dashes
#                     and underscores. None of the three
#                     takes --dry-run or --regenerate; --merge-only also takes no --regenerate.
#                     --prepare asks for no CI result: a red
#                     run on the head does not veto a merge that only brings main in.
#
# A merge can prove the last open line of a card: each side proved another line, so
# only the merged tree admits it. Such a card with no definition and no factory
# gets its definition from generate-definitions after the records are written, and
# the records and tables that list cards are written again. A card left without a
# definition (the generator refuses it) is kept only when UnbuiltLineGuardTests
# shows the game builds every line from its text; else NEEDS-AGENT with the
# reason, and nothing is pushed.
#
# The tables and their generators are listed in scripts/generated-tables.tsv. A
# conflicted table is first merged by row, so a ban the branch adds keeps its
# baseline rows (#5184), and two branches that drop different entries of a test's
# exception list (name "exceptions", #5828) both keep their removal. Ratchets
# merge by row only, with their writers reserved for the scheduled run.
# A regeneration is committed only when no row got worse and the
# guard tests of the tables pass. It costs less when nothing drifted: the guards run first and the
# generators only when one fails (not for a conflicted table or --regenerate),
# and nothing is built when one side of a clean merge changed only documents,
# workflows or tools/.
#
# One summary line per pull request on stdout (progress goes to stderr):
#   REFRESHED <PR>               main merged and pushed
#   REGENERATED <PR>             generated files conflicted or drifted: rebuilt and pushed
#                                --merge-only adds (merge only...) to either line.
#                                With no conflict and no --even-if-clean, --merge-only
#                                prints SKIPPED (no conflict: the queue tests the merge).
#                                --publish adds (published <sha>) to either line.
#   RERAN <PR>                   a known flaky failure, or a job that ran into its time
#                                limit (timeout-minutes, no test failed), run again
#   DISCARDED <job>              --discard dropped a job
#   NEEDS-AGENT <PR> <what>      a source conflict, a real failure or a regeneration
#                                that is worse (with its diff): branch untouched
#   PREPARED <PR> (<kind>; <sha>) --prepare made a candidate (kind: refreshed or
#                                regenerated) and pushed nothing
#   SKIPPED <PR> (reason)
#   QUEUED <PR> (why)            left in the merge queue, see below
#   WORKFLOW-BROKEN <PR> <file>  a required check cannot report: fix the workflow
#                                file; nothing is merged, re-run or enqueued
# --check-only prints WORKFLOW-BROKEN, SKIPPED or one of:
#   MERGED <PR>, CLOSED <PR>
#   QUEUED <PR> (state)          it has a merge queue entry (GitHub clears the
#                                auto-merge flag then: that is not a drop)
#   DROPPED <PR> (reason)        the queue removed it
#   WAITING <PR> (why)           open, not queued, not dropped
# --rows-only (.github/workflows/merge-rows.yml, after each push to main) acts
# only on a branch whose conflicts with main are all in tables .gitattributes
# gives merge=majik-rows: it merges main in by row and pushes, without checking
# the branch out or running anything of it. Needs git and python only. Prints
# REFRESHED, SKIPPED or NEEDS-AGENT (the push was refused). A branch where both
# sides changed the catalog facts of one family is SKIPPED even so: a count both
# raised to the same value merges clean and wrong, and only the refresh that runs
# the generator (the watcher's, or a plain run) can write it.
# Exit code: 3 when any line is WORKFLOW-BROKEN, else 1 when any line is
# NEEDS-AGENT, else 0; 2 for a call it does not understand.
#
# A pull request in the merge queue is left alone, unless its entry is
# UNMERGEABLE (#5831). Then main is trial-merged (git merge-tree):
#   no conflict          QUEUED: it conflicts with the entries ahead of it
#   anything but tables  NEEDS-AGENT naming the files, still queued
#   tables only          refreshed as above; taken out of the queue just before
#                        the push, and auto-merge is set again after it. One a
#                        person took out meanwhile is left as it is
# When the merged tree has tools/covering-tests/, rows the branch added to the old
# tools/covering-tests.tsv are moved there in the merge commit.
# It never pushes to main, never force-pushes and never merges around the queue.
# Tests: tools/pr-refresh.tests.sh
set -uo pipefail

# Tests that fail now and then for no fault of the change, as Class.Method.
# Add one only with an open issue; remove it when the issue is fixed.
FLAKY_TESTS=(
)
MAX_ATTEMPTS=3  # a flaky run that failed this often is not run or enqueued again
REFRESH_SLEEP=${REFRESH_SLEEP:-sleep}
ENQUEUE_WAIT=${ENQUEUE_WAIT:-3}  # seconds before auto-merge is read back after setting it
FETCH_WAITS=(1 2 3)  # seconds between the tries of a fetch that another fetch crossed
# What git says when it could not take a ref's lock, or the ref moved under it.
# tools/status-page/fetch-retry.mjs and the umbrella's tools/fetch-retry.mjs hold
# the same rule.
FETCH_RACE="cannot lock ref '[^']+': (is at [0-9a-f]+ but expected|reference already exists|Unable to create '.*\.lock': File exists)"

# What git says when a transfer stood still and was ended (GIT_HTTP_LOW_SPEED_*, which the
# workflows set). No checkout step repeats the fetches and pushes of this script.
STALLED="Operation too slow"

# The required checks of main, each with the workflow file that reports it.
REQUIRED_CHECKS=(
    build-test:.github/workflows/ci.yml
    dco:.github/workflows/dco.yml
)

# ---- the generated files ----------------------------------------------------

SCRIPT_DIR=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
TABLE_FORMAT=1

# load_tables [folder] — reads the list of the generated tables in that folder
# (scripts/, beside this script by default). SCRIPTS is the folder read, ROWS its
# rows with "|" for the tabs:
# name|path|key|judge|switch|project|write|check|also|stage|end
# Sets TABLES_PROBLEM on failure.
load_tables() {
    SCRIPTS=${1:-$SCRIPT_DIR/../scripts}
    LIST=$SCRIPTS/generated-tables.tsv
    ROWS=()
    local line tabs row stage name version width=''
    TABLES_PROBLEM="could not read scripts/generated-tables.tsv"
    while IFS= read -r line || [[ -n $line ]]; do
        line=${line%$'\r'}
        case $line in
            '') continue ;;
            "# format: $TABLE_FORMAT")
                if [[ -n $width ]]; then
                    TABLES_PROBLEM="misplaced or duplicate format line in scripts/generated-tables.tsv"
                    return 1
                fi
                width=10
                continue ;;
            '# format:'*)
                version=${line#\# format:}
                version=${version# }
                TABLES_PROBLEM="scripts/generated-tables.tsv uses format ${version:-<empty>}; this tools/pr-refresh.sh supports $TABLE_FORMAT. Use the script from the tree being refreshed."
                return 1 ;;
            \#*) continue ;;
        esac
        tabs=${line//[^$'\t']/}
        name=${line%%$'\t'*}
        # Older, unversioned trees can lack the end column. All rows use the same width.
        if [[ -z $width && ${#tabs} == 9 ]]; then width=9; fi
        width=${width:-10}
        if [[ ${#tabs} != "$width" ]]; then
            TABLES_PROBLEM="unsupported column count in scripts/generated-tables.tsv for $name. Use the script from the tree being refreshed."
            return 1
        fi
        row=${line//$'\t'/|}
        if [[ $line == *'|'* || $row == '|'* || $row == *'||'* || $row == *'|' ]]; then
            TABLES_PROBLEM="malformed row in scripts/generated-tables.tsv for $name: empty field or literal pipe"
            return 1
        fi
        if [[ $name == *[!a-zA-Z0-9_-]* ]]; then
            TABLES_PROBLEM="invalid generator name '$name' in scripts/generated-tables.tsv"
            return 1
        fi
        IFS='|' read -r _ _ _ _ _ _ _ _ _ stage _ <<<"$row"
        if [[ $stage != [12] ]]; then
            TABLES_PROBLEM="invalid stage '$stage' in scripts/generated-tables.tsv for ${row%%|*}. Use the script from the tree being refreshed."
            return 1
        fi
        ROWS+=("$row")
    done <"$LIST" || return 1
    if ((${#ROWS[@]} == 0)); then
        TABLES_PROBLEM="no rows in scripts/generated-tables.tsv"
        return 1
    fi
    TABLES_PROBLEM=''
    # Split once: classify_path runs for thousands of files.
    PATHS=() KINDS=() RATCHET_PATHS=()
    local path key judge switch
    for line in "${ROWS[@]}"; do
        IFS='|' read -r name path key judge switch _ <<<"$line"
        # A "manual" switch is never run here; its rows still merge by row.
        if [[ $judge == manual ]]; then
            [[ $key != - ]] || continue
            switch=-
        fi
        if ratchet_table "$judge"; then
            RATCHET_PATHS+=("$path")
            switch=-
        fi
        [[ $switch != - ]] || name=rows
        PATHS+=("$path") KINDS+=("$name")
    done
}

table_rows() { printf '%s\n' "${ROWS[@]}"; }

ratchet_table() { [[ $1 == count || $1 == total || $1 == ratchet ]]; }

# classify_path <path> — sets KIND: the name of its generator, "rows" for a table
# kept by hand (merged by row), or "source".
classify_path() {
    local i
    for i in "${!PATHS[@]}"; do
        # shellcheck disable=SC2053  # the path of the list is a pattern
        [[ $1 == ${PATHS[i]} ]] || continue
        KIND=${KINDS[i]}
        return
    done
    KIND=source
}

kind_of() { classify_path "$1"; echo "$KIND"; }

# Whether a generator may stage the path: a table, or a hand-kept listing that
# one removes stale entries from.
writable() {
    local pattern
    for pattern in "${RATCHET_PATHS[@]}"; do
        # shellcheck disable=SC2053  # registry glob
        [[ $1 == $pattern ]] && return 1
    done
    classify_path "$1"
    [[ $KIND == source ]] || return 0
    local row also
    for row in "${ROWS[@]}"; do
        IFS='|' read -r _ _ _ _ _ _ _ _ also _ <<<"$row"
        [[ $1 != "$also" ]] || return 0
    done
    return 1
}

# Shrink-only allowances whose guard a refresh asks all the same, and never
# writes: a merge can complete a card that nothing plays whole.
CHECKED_ALLOWANCES=' wholecardlist '

# Every generator, every hand-kept table that has a check, and those allowances.
all_generators() {
    local row name judge switch check
    for row in "${ROWS[@]}"; do
        IFS='|' read -r name _ _ judge switch _ _ check _ <<<"$row"
        [[ $judge != manual && ($switch != - || $check != -) ]] || continue
        if ! ratchet_table "$judge" || [[ $CHECKED_ALLOWANCES == *" $name "* ]]; then
            echo "$name"
        fi
    done | sort -u
}

# only_drift <tests> — whether every one of them is a guard of a generated table.
only_drift() {
    local test class row judge switch check found
    [[ -n $1 ]] || return 1
    for test in $1; do
        class=${test%.*}
        class=${class##*.}
        found=0
        for row in "${ROWS[@]}"; do
            IFS='|' read -r _ _ _ judge switch _ _ check _ <<<"$row"
            ! ratchet_table "$judge" && [[ $judge != manual && $switch == MAJIK_* && ",$check," == *",$class,"* ]] || continue
            found=1
        done
        [[ $found == 1 ]] || return 1
    done
}

# test_run <worktree> <project> <filter> [VAR=value...] — builds the project and
# runs those tests in a slot. Non-zero when it fails or matches no test; sets
# REGEN_PROBLEM then.
test_run() {
    local wt=$1 project=$2 filter=$3 out=$LOG.test status=0 failed
    shift 3
    (cd "$wt" &&
        tools/test-slot.sh -- dotnet build "$project" -m:1 -nodeReuse:false &&
        env "$@" tools/test-slot.sh --full "pr-refresh.sh table writers and guards" -- \
            dotnet test "$project" --no-build --filter "$filter") </dev/null >"$out" 2>&1 || status=1
    # A filter that matches nothing exits 0 and would keep the file as it was.
    grep -qE 'Passed: +[1-9]' "$out" || status=1
    if [[ $status != 0 ]]; then
        failed=$(sed -nE 's/^ +Failed ([A-Za-z_][A-Za-z0-9_.+]*).*\[[^]]*\]\r?$/\1/p' "$out" | sort -u | head -6 | paste -sd' ' -)
        REGEN_PROBLEM="regeneration failed: ${failed:-$project did not build or ran no test}"
    fi
    cat "$out" >>"$LOG"
    rm -f "$out"
    return $status
}

# writers_at <stage> <names> — the requested generators routed to a test stage.
# A named switch can cover several paths, some with no writing test of their own.
writers_at() {
    local stage=$1 wanted=$2 row name judge switch at
    for row in "${ROWS[@]}"; do
        IFS='|' read -r name _ _ judge switch _ _ _ _ at _ <<<"$row"
        # Definitions run first in their own build, before the records that depend on them.
        if ! ratchet_table "$judge" && [[ $at == "$stage" && $judge != manual && $switch != - && $name != definitions &&
            $wanted == *" $name "* ]]; then
            printf '%s\n' "$name"
        fi
    done | sort -u | paste -sd' ' -
}

# write_tables <worktree> <ratchet base> <stage> <names> — runs the writing tests
# of those generators, one run for each test project. Every name must match.
write_tables() {
    local wt=$1 base=$2 stage=$3 wanted=$4 project row name judge switch p write at filter switches
    local missing=$wanted matching=()
    for row in "${ROWS[@]}"; do
        IFS='|' read -r name _ _ judge switch p write _ _ at _ <<<"$row"
        ! ratchet_table "$judge" && [[ $at == "$stage" && $judge != manual && $switch != - && $p != - && $write != - && $wanted == *" $name "* ]] || continue
        missing=${missing/" $name "/ }
        matching+=("$row")
    done
    if [[ $missing != ' ' || ${#matching[@]} == 0 ]]; then
        REGEN_PROBLEM="regeneration failed: no writing row in scripts/generated-tables.tsv for stage $stage (missing:${missing% })"
        say "$REGEN_PROBLEM"
        return 1
    fi
    while IFS= read -r project; do
        filter='' switches=()
        for row in "${matching[@]}"; do
            IFS='|' read -r name _ _ _ switch p write _ <<<"$row"
            [[ $p == "$project" ]] || continue
            switches+=("$switch=1")
            filter+="${filter:+|}FullyQualifiedName~${write//,/|FullyQualifiedName~}"
            say "regenerating $name"
        done
        test_run "$wt" "$project" "$filter" "MAJIK_RATCHET_BASE=$base" "${switches[@]}" || return 1
    done < <(printf '%s\n' "${matching[@]}" | cut -d'|' -f6 | sort -u)
}

# check_tables <worktree> <ratchet base> <names> — the guard classes of those
# tables, with no switch set: they judge what was written and what is hand-kept.
check_tables() {
    local wt=$1 base=$2 wanted=$3 project row name p check one filter
    for project in $(table_rows | cut -d'|' -f6 | sort -u); do
        filter=''
        for row in "${ROWS[@]}"; do
            IFS='|' read -r name _ _ _ _ p _ check _ <<<"$row"
            [[ $p == "$project" && $check != - && $wanted == *" $name "* ]] || continue
            for one in ${check//,/ }; do filter+="${filter:+|}FullyQualifiedName~.$one."; done
        done
        [[ -z $filter ]] || { say "checking the tables of $project"; test_run "$wt" "$project" "$filter" "MAJIK_RATCHET_BASE=$base"; } || return 1
    done
}

# Files no table is made from: a merge in which one side changed only these has
# the inputs, and so the tables, of the other side.
no_table_input() { # no_table_input <paths, one a line>
    local path
    while IFS= read -r path; do
        case $path in
            '' | *.md | LICENSE | docs/* | .github/* | tools/*) ;;
            *) return 1 ;;
        esac
    done <<<"$1"
}

# text_conflicts <commit> <commit> — the paths a text merge of the two conflicts
# in, one a line: what GitHub and the merge queue see, whatever merge driver this
# clone has installed. Returns git merge-tree's status (0 none, 1 conflicts).
text_conflicts() {
    local out status=0
    out=$(git -C "$ROOT" -c core.quotePath=false -c merge.majik-rows.driver='git merge-file %A %O %B' \
        merge-tree --write-tree --name-only --no-messages "$1" "$2" 2>>"$LOG") || status=$?
    ((status != 1)) || tail -n +2 <<<"$out"  # the first line is the tree
    return $status
}

# A branch based before #5960 may still have hand-written owner changes. Resolve
# them into declarations before the old export can be dropped from its merge.
legacy_catalog_owner_changed() {
    local main=$1 head=$2 base registry=Majik.Core.Api.Tests/Catalog/CatalogOwnerAttribute.cs
    git -C "$ROOT" cat-file -e "$main:Majik.Core.Api.Tests/Catalog/CatalogFactGuardTests.cs" 2>/dev/null || return 1
    base=$(git -C "$ROOT" merge-base "$main" "$head") || return 1
    ! git -C "$ROOT" cat-file -e "$base:$registry" 2>/dev/null &&
        ! git -C "$ROOT" diff --quiet "$base" "$head" -- Majik.Core/CardData/Catalog/catalog-owners.tsv
}

LEGACY_OWNER_MESSAGE='migrate hand-written catalog owners to CatalogOwner declarations before refreshing'

retired_paths() {
    table_rows | awk -F'|' '($1 == "catalog" || $1 == "rulesmap") && $4 == "old" { print $2 }'
}

# Retired tables must stay deleted even across a conflict-free merge.
tracked_retired_paths() {
    local repo=$1 tree=${2:-} paths=()
    mapfile -t paths < <(retired_paths)
    (("${#paths[@]}")) || return 0
    if [[ -n $tree ]]; then
        git -C "$repo" ls-tree -r --name-only "$tree" -- "${paths[@]}"
    else
        git -C "$repo" ls-files -- "${paths[@]}"
    fi
}

# inputs_from_one_side <worktree> <main commit> — whether that holds for HEAD
# and main. Non-zero when git cannot say.
inputs_from_one_side() {
    local base side changed
    base=$(git -C "$1" merge-base HEAD "$2") || return 1
    for side in HEAD "$2"; do
        changed=$(git -C "$1" -c core.quotePath=false diff --name-only --no-renames "$base" "$side") || return 1
        ! no_table_input "$changed" || return 0
    done
    return 1
}

# ---- cards a merge completes ------------------------------------------------

RECORDS=Majik.Core/CardData/Records

# complete_record <tree-ish> <path> — prints the card's name when its record there
# proves every line; nothing for a partial or a missing one. scripts/card_records.py
# reads it, as CardRecords does; a file it cannot read is a failure, not "no card".
complete_record() {
    git -C "$REPOSITORY" cat-file blob "$1:$2" 2>/dev/null |
        "${PYTHON:-$(command -v python || command -v python3)}" "$SCRIPT_DIR/../scripts/card_records.py" proved
}

# has_definition <tree> <card> — whether a factory or a definition there declares
# the card's name (or its front face's). Exit 2 means the tree could not be read.
has_definition() {
    definition_query has-definition "$REPOSITORY" "$1" "$2"
}

definition_query() {
    "${PYTHON:-$(command -v python || command -v python3)}" -EB "$SCRIPT_DIR/../scripts/card_definitions.py" "$@"
}

# Older branches have neither the helper nor its page, so this says the whole command.
MIGRATION_REQUIRED='main holds the card definitions in another form. In a clean worktree of this branch run: git fetch origin main && git show origin/main:tools/migrate-definitions.sh | bash -s -- origin/main (docs/reference/definition-cutover.md on main)'

# completed_cards <repository> <tree> <head> <main> — the cards, one a line, whose
# record is complete in the tree and in neither parent, and that have no definition
# or factory there: admitted by the merge, with nothing that builds them.
# Non-zero when git cannot say, which is not "no such card".
completed_cards() {
    local REPOSITORY=$1 tree=$2 head=$3 main=$4 path card changed parent status from=()
    # Records the tree holds (a deleted one completes nothing), so each can be read.
    for parent in "$head" "$main"; do
        from+=("$(git -C "$REPOSITORY" -c core.quotePath=false diff --name-only --no-renames --diff-filter=d \
            "$parent" "$tree" -- "$RECORDS")") || return 1
    done
    changed=$(comm -12 <(sort <<<"${from[0]}") <(sort <<<"${from[1]}")) || return 1
    while IFS= read -r path; do
        [[ -n $path ]] || continue
        card=$(complete_record "$tree" "$path") || return 1
        [[ -n $card ]] || continue
        [[ -z $(complete_record "$head" "$path") && -z $(complete_record "$main" "$path") ]] || continue
        status=0
        has_definition "$tree" "$card" || status=$?
        ((status < 2)) || return 1
        if ((status == 1)); then printf '%s\n' "$card"; fi
    done <<<"$changed"
}

# merged_completions <worktree> <main commit> — completed_cards of the merge as the
# worktree holds it now. Stages the records.
merged_completions() {
    local tree
    git -C "$1" add -A -- "$RECORDS" >>"$LOG" 2>&1 || return 1
    tree=$(git -C "$1" write-tree 2>>"$LOG") || return 1
    completed_cards "$1" "$tree" HEAD "$2"
}

# define_cards <worktree> <cards, one a line> — writes their definitions with
# generate-definitions. Sets REFUSED to the cards it refuses, with the reasons;
# non-zero with REGEN_PROBLEM when it did not run through.
define_cards() {
    local wt=$1 cards card out=$LOG.define status=0 args=()
    cards=$(paste -sd';' - <<<"$2")
    while IFS= read -r card; do args+=(--card "$card"); done <<<"$2"
    say "the merge completes $cards: generating"
    (cd "$wt" &&
        tools/test-slot.sh -- dotnet build Majik.Console -m:1 -nodeReuse:false &&
        dotnet run --project Majik.Console --no-build -- generate-definitions "${args[@]}") </dev/null >"$out" 2>&1 || status=1
    cat "$out" >>"$LOG"
    REFUSED=$(sed -nE 's/^refused\t([^\t]*)\t([^\r]*)\r?$/\1: \2/p' "$out" | head -4 | paste -sd'|' -)
    REFUSED=${REFUSED//|/ | }
    rm -f "$out"
    [[ $status == 0 ]] || REGEN_PROBLEM="the merge completes $cards, and generate-definitions failed${REFUSED:+: $REFUSED}"
    return $status
}

stage_definitions() {
    local wt=$1 folder=Majik.Core/CardData/Defined/Generated files
    files=$(git -C "$wt" ls-files --cached --others --exclude-standard -- "$folder") || return 1
    [[ -z $files ]] || git -C "$wt" add -A -- "$folder"
}

# built_from_text <worktree> <main commit> <cards, one a line> — a card with no
# definition can still be whole: many are built from their printed text by the
# binders. UnbuiltLineGuardTests judges that, over every playable card, as CI
# does. Non-zero with REGEN_PROBLEM when it does not pass.
built_from_text() {
    local cards
    cards=$(paste -sd';' - <<<"$3")
    say "no definition for $cards: checking that the game builds every line"
    test_run "$1" Majik.Core.Api.Tests 'FullyQualifiedName~.UnbuiltLineGuardTests.EveryLineOfAPlayableCard_IsBuilt' \
        "MAJIK_RATCHET_BASE=$2" && return 0
    REGEN_PROBLEM="the merge completes $cards, which has no definition (${REFUSED:-generate-definitions wrote none}), and UnbuiltLineGuardTests does not pass, so the game may not build every printed line ($REGEN_PROBLEM)"
    return 1
}

# regenerate <worktree> <main commit> <name>... — rewrites those tables from the
# tree, stages them and proves the result. Sets REGEN_FILES to what changed;
# non-zero with REGEN_PROBLEM when a generator or guard fails or a row got worse.
regenerate() {
    local wt=$1 main=$2 before rsp='' status=0 path worse judged judge_status judge_error
    shift 2
    local wanted=" $* "
    REGEN_FILES='' REGEN_PROBLEM='' REFUSED=''
    before=$(git -C "$wt" write-tree 2>>"$LOG") || { REGEN_PROBLEM="regeneration failed: the merge is not resolved"; return 1; }

    # One MSBuild node and no build server left behind holding the worktree.
    if [[ ! -e $wt/Directory.Build.rsp ]]; then
        rsp=$wt/Directory.Build.rsp
        printf -- '-m:1\n-nodeReuse:false\n' >"$rsp"
    fi

    # The guards compare each table with what the tree gives, so when they pass
    # there is nothing to write: half the test runs of a refresh without drift.
    # A card the merge completes needs a definition no guard here asks for, so the
    # writers run although every table may be current.
    local current=0 completed='' newly=''
    completed=$(merged_completions "$wt" "$main") || { status=1; REGEN_PROBLEM="regeneration failed: could not read the merged records"; }
    newly=$completed
    if [[ $status == 0 && ${CHECK_FIRST:-0} == 1 && -z $completed ]]; then
        if check_tables "$wt" "$main" "$wanted"; then
            current=1
        else
            say "a table is not current: regenerating"
            REGEN_PROBLEM=''
        fi
    fi
    if [[ $current == 0 ]]; then
        local stage names
        # First: Majik.Core compiles them and the records are read from them.
        if [[ $status == 0 && $wanted == *" definitions "* ]]; then
            write_tables "$wt" "$main" 1 " definitions " && stage_definitions "$wt" >>"$LOG" 2>&1 || status=1
        fi
        for stage in 1 2; do
            [[ $status == 0 ]] || break
            names=$(writers_at "$stage" "$wanted")
            [[ -z $names ]] || write_tables "$wt" "$main" "$stage" " $names " || status=1
            [[ $status == 0 && $stage == 1 ]] || continue
            # Asked again: the records written just now can complete a card too.
            completed=$(merged_completions "$wt" "$main") || { status=1; REGEN_PROBLEM="regeneration failed: could not read the merged records"; break; }
            [[ -n $completed ]] || continue
            newly=$completed
            define_cards "$wt" "$completed" || { status=1; break; }
            stage_definitions "$wt" >>"$LOG" 2>&1 || { status=1; break; }
            # The records and the tables that list cards, now that they are built this way.
            [[ $wanted == *" records "* ]] || wanted+="records "
            [[ $wanted == *" enters "* ]] || wanted+="enters "
            [[ $wanted == *" definitions "* ]] || wanted+="definitions "
            write_tables "$wt" "$main" 1 " records " || { status=1; break; }
            completed=$(merged_completions "$wt" "$main") || { status=1; REGEN_PROBLEM="regeneration failed: could not read the merged records"; break; }
            [[ -z $completed ]] || built_from_text "$wt" "$main" "$completed" || { status=1; break; }
        done
    fi
    [[ -z $rsp ]] || rm -f "$rsp"

    # Stage the tables only: nothing else a run leaves behind is committed.
    while IFS= read -r path; do
        [[ -n $path ]] || continue
        if writable "$path"; then
            git -C "$wt" add -A -- "$path" >>"$LOG" 2>&1 || status=1
        else
            say "not staged, no table: $path"
        fi
    done < <({ git -C "$wt" -c core.quotePath=false diff --name-only "$before"
               git -C "$wt" -c core.quotePath=false ls-files --others --exclude-standard; } | sort -u)
    REGEN_FILES=$(git -C "$wt" -c core.quotePath=false diff --cached --name-only "$before")

    # Judged: what was rewritten, and what the merge made that neither side has.
    judged=$({ printf '%s\n' "$REGEN_FILES"
               comm -12 <(git -C "$wt" -c core.quotePath=false diff --cached --name-only HEAD | sort) \
                        <(git -C "$wt" -c core.quotePath=false diff --cached --name-only "$main" | sort); } | grep . | sort -u)
    if [[ $status == 0 && -n $judged ]]; then
        judge_status=0
        worse=$(cd "$wt" && "$PYTHON" "$SCRIPTS/merge-rows.py" --worse \
            "$(git -C "$wt" merge-base HEAD "$main")" HEAD "$main" <<<"$judged" 2>"$LOG.judge") || judge_status=$?
        if ((judge_status)); then
            status=1
            # A judge that died is no regression. An older tree's script dies with
            # exit 1, after some rows or none: its traceback tells it apart.
            if ((judge_status == 1)) && [[ -n $worse ]] && ! grep -q '^Traceback ' "$LOG.judge"; then
                REGEN_PROBLEM="regeneration shows a regression: $(head -4 <<<"$worse" | tr '\t' ' ' | paste -sd';' -)"
            else
                judge_error=$(tr -d '\r' <"$LOG.judge" | grep . | tail -n 1)
                REGEN_PROBLEM="regeneration failed: the regression judge crashed: ${judge_error:-exit $judge_status, with nothing said}"
            fi
        fi
        cat "$LOG.judge" >>"$LOG"
        rm -f "$LOG.judge"
    fi
    if [[ $status == 0 && $current == 0 ]]; then
        # Majik.Core embeds some tables, so the guards run on a fresh build.
        check_tables "$wt" "$main" "$wanted" || status=1
    fi

    if [[ $status != 0 ]]; then
        REGEN_PROBLEM=${REGEN_PROBLEM:-regeneration failed}
        # A guard's name alone does not say why it fails now: a card the merge
        # completes may still owe the games a guard asks for, by hand.
        [[ -z $newly || $REGEN_PROBLEM == *"the merge completes "* ]] ||
            REGEN_PROBLEM="the merge completes $(paste -sd';' - <<<"$newly"), and then: $REGEN_PROBLEM"
        git -C "$wt" diff --cached "$before" >"$LOG.diff" 2>>"$LOG"
        REGEN_PROBLEM+="; diff: $LOG.diff ; log: $LOG"
        say "$REGEN_PROBLEM"
    fi
    return $status
}

# The first few of a list of files, for the summary line.
some_files() {
    local count
    count=$(grep -c . <<<"$1")
    printf '%s' "$(head -5 <<<"$1" | paste -sd' ' -)"
    ((count <= 5)) || printf ' and %s more' $((count - 5))
}

# ---- output -----------------------------------------------------------------

say() { echo "pr-refresh: $ID: $*" >&2; }

FAILED_ANY=0 BROKEN_ANY=0
report() { # report <WORD> [detail]
    [[ $1 != NEEDS-AGENT ]] || FAILED_ANY=1
    [[ $1 != WORKFLOW-BROKEN ]] || BROKEN_ANY=1
    echo "$1 $ID${2:+ $2}"
}

# ---- CI ----------------------------------------------------------------------

is_flaky() {
    local flaky
    for flaky in "${FLAKY_TESTS[@]}"; do
        [[ $1 == "$flaky" || $1 == *".$flaky" ]] && return 0
    done
    return 1
}

# The log of a job, without colour codes. gh refuses a log that has them unless
# told otherwise; an older gh has no such option.
job_log() {
    local path=repos/$SLUG/actions/jobs/$1/logs
    { gh api --allow-escape-sequences "$path" </dev/null 2>/dev/null || gh api "$path" </dev/null 2>>"$LOG"; } |
        sed $'s/\x1b\\[[0-9;]*m//g; s/\r$//'
}

# timed_out_job <job id> <annotation pattern> — GitHub and the guards wrapper
# emit distinct annotations when they end a job at its time limit (#6111).
timed_out_job() {
    local messages
    messages=$(gh api "repos/$SLUG/check-runs/$1/annotations?per_page=100" -q '.[].message' </dev/null 2>>"$LOG") || return 1
    grep -qE "$2" <<<"$messages"
}

# classify_run <run id> <run conclusion> — "flaky <what>" for known flaky tests
# and timeouts, "cancelled" for an ordinary run cancellation, or "real <what>".
classify_run() {
    local jobs job name conclusion step_failed log tests test counted read_count
    local only=1 timeouts=0 cancelled_jobs=() failed=()
    jobs=$(gh api "repos/$SLUG/actions/runs/$1/jobs?per_page=100" \
        -q '.jobs[] | select(.conclusion != "success" and .conclusion != "skipped") | [.id, .name, .conclusion, (any(.steps[]?; .conclusion == "failure"))] | @tsv') ||
        { echo "real run $1 could not be read"; return; }
    log=$(mktemp "${TMPDIR:-/tmp}/pr-refresh-job.XXXXXX")
    while IFS=$'\t' read -r job name conclusion step_failed; do
        # build-test only repeats the result of the test jobs.
        [[ -n $job && $name != build-test ]] || continue
        local limit=0 readable=1
        if [[ $conclusion == cancelled ]]; then
            if [[ $step_failed == true ]]; then
                only=0
            elif timed_out_job "$job" '^The job has exceeded the maximum execution time'; then
                limit=1
            else
                cancelled_jobs+=("$name")
                continue
            fi
        fi
        job_log "$job" >"$log" || readable=0
        # The failed tests, without theory arguments, and how many there are by
        # the log's own summary.
        tests=$(sed -nE 's/^.*Z +Failed ([A-Za-z_][A-Za-z0-9_.+]*)(\(.*\))? \[[^]]*\]$/\1/p' "$log")
        # Tests can fail before a later guard project or cleanup hits the limit.
        if [[ $readable == 1 && -z $tests ]] &&
            ! grep -qE 'Failed: *[1-9][0-9]*|\[FAIL\]|Test Run Aborted|Z +(FAIL[: ]|not ok [0-9]|✖ )|Z FAILED \(|Z ci-job-summary: (UNFINISHED-RUN|never finished:)' "$log" &&
            { [[ $limit == 1 ]] ||
              { [[ $conclusion == failure && $name == 'bot-server-gate (guards-'* ]] &&
                timed_out_job "$job" '^guards-[[:alnum:]-]+ exceeded the build and test deadline'; }; }; then
            failed+=("$name (time limit)")
            timeouts=$((timeouts + 1))
            continue
        fi
        read_count=$(grep -c . <<<"$tests")
        counted=$(sed -nE 's/^.*Z +Failed: +([0-9]+)$/\1/p' "$log" | awk '{s+=$1} END {print s+0}')
        # Something else failed too (build, crash, timeout), or a failure whose
        # name was not read.
        if [[ $conclusion != failure || -z $tests || $counted != "$read_count" ]] ||
            grep -q 'Test Run Aborted' "$log"; then
            only=0
            failed+=("$name")
        fi
        while IFS= read -r test; do
            [[ -n $test ]] || continue
            is_flaky "$test" || only=0
            failed+=("$test")
        done <<<"$tests"
    done <<<"$jobs"
    rm -f "$log"

    if ((${#cancelled_jobs[@]})) && [[ ${2:-} != cancelled || $only == 0 || $timeouts != 0 ]]; then
        only=0
        failed+=("${cancelled_jobs[@]}")
    fi
    local what
    what=$(printf '%s\n' "${failed[@]-}" | sort -u | head -8 | paste -sd' ' -)
    if [[ ${2:-} == cancelled && $only == 1 && $timeouts == 0 ]]; then
        echo cancelled
    elif [[ $only == 1 && ${#failed[@]} -gt 0 ]]; then
        echo "flaky $what"
    else
        echo "real ${what:-run $1}"
    fi
}

# head_runs <commit> — the workflow runs on it, newest first:
# id, name, status, conclusion, attempt, workflow file.
head_runs() {
    gh api "repos/$SLUG/actions/runs?head_sha=$1&per_page=100" \
        -q '.workflow_runs | sort_by(.created_at) | reverse | .[] | [.id, .name, .status, .conclusion // "-", .run_attempt, .path] | @tsv' </dev/null
}

# broken_workflows <head commit> — the workflow files, space separated, that
# cannot report a required check on that commit: the check has no check run
# there, a run of its workflow ended as a startup failure or failed with no jobs
# (a file GitHub cannot parse; that run is named by its path), and none is still
# going. Prints nothing when none is. Non-zero when GitHub could not be read.
broken_workflows() {
    local checks runs required file path id status conclusion jobs broken pending found=()
    checks=$(gh api "repos/$SLUG/commits/$1/check-runs?per_page=100" -q '.check_runs[].name' </dev/null 2>>"$LOG") || return 1
    runs=$(head_runs "$1" 2>>"$LOG") || return 1
    for required in "${REQUIRED_CHECKS[@]}"; do
        ! grep -qxF "${required%%:*}" <<<"$checks" || continue
        file=${required#*:} broken=0 pending=0
        while IFS=$'\t' read -r id _ status conclusion _ path; do
            [[ ${path%%@*} == "$file" ]] || continue
            if [[ $status != completed ]]; then
                pending=1
            elif [[ $conclusion == startup_failure ]]; then
                broken=1
            elif [[ $conclusion == failure ]]; then
                jobs=$(gh api "repos/$SLUG/actions/runs/$id/jobs?per_page=1" -q .total_count </dev/null 2>>"$LOG") || return 1
                [[ $jobs != 0 ]] || broken=1
            fi
        done <<<"$runs"
        [[ $broken == 0 || $pending == 1 ]] || found+=("$file")
    done
    echo "${found[*]-}"
}

# Sets CHECKS (ok|pending|flaky|real|cancelled), CHECKS_WHAT and RERUN_IDS from
# the CI and DCO runs of a commit.
head_checks() {
    local runs id name status conclusion attempt verdict seen=" "
    CHECKS=ok CHECKS_WHAT='' RERUN_IDS=()
    runs=$(head_runs "$1") || { CHECKS=pending; return; }
    local pending=0 real='' flaky='' cancelled=0
    while IFS=$'\t' read -r id name status conclusion attempt _; do
        [[ $name == CI || $name == DCO ]] || continue
        [[ $seen != *" $name "* ]] || continue  # the newest of each
        seen+="$name "
        if [[ $status != completed ]]; then
            pending=1
        elif [[ $name != CI && $conclusion == cancelled ]]; then
            cancelled=1
        elif [[ $conclusion != success && $conclusion != skipped && $conclusion != neutral ]]; then
            verdict=$(classify_run "$id" "$conclusion" </dev/null)
            if [[ $verdict == cancelled ]]; then
                cancelled=1
            elif [[ $verdict != flaky* ]]; then
                real+=" ${verdict#real }"
            elif ((attempt >= MAX_ATTEMPTS)); then
                real+=" ${verdict#flaky } (failed $attempt times)"
            else
                flaky+=" ${verdict#flaky }"
                RERUN_IDS+=("$id")
            fi
        fi
    done <<<"$runs"

    if [[ -n $real ]]; then CHECKS=real CHECKS_WHAT=${real# }
    elif [[ $pending == 1 ]]; then CHECKS=pending
    elif [[ -n $flaky ]]; then CHECKS=flaky CHECKS_WHAT=${flaky# }
    elif [[ $cancelled == 1 ]]; then CHECKS=cancelled
    fi
}

# queue_failure <PR> <head commit time> — the verdict on the merge queue run
# that last failed for this pull request, or nothing when there is none. A run
# from before the head was committed says nothing about it. The queue starts a
# new run each time, so the failed runs are counted, not a run's attempts.
queue_failure() {
    local runs count=0 verdict='' id conclusion older
    runs=$(gh api "repos/$SLUG/actions/runs?event=merge_group&per_page=100" \
        -q "[.workflow_runs[] | select((.head_branch | startswith(\"gh-readonly-queue/main/pr-$1-\")) and (.conclusion == \"failure\" or .conclusion == \"timed_out\" or (.name == \"CI\" and .conclusion == \"cancelled\")) and (.created_at | fromdateiso8601) > $2)] | sort_by(.created_at) | reverse | .[] | [.id, .conclusion] | @tsv")
    while IFS=$'\t' read -r id conclusion; do
        [[ -n $id ]] || continue
        if [[ -z $verdict ]]; then
            verdict=$(classify_run "$id" "$conclusion" </dev/null)
            [[ $verdict != cancelled ]] || break
        elif [[ $conclusion == cancelled ]]; then
            older=$(classify_run "$id" "$conclusion" </dev/null)
            [[ $older != cancelled ]] || continue
        fi
        count=$((count + 1))
        ((count < MAX_ATTEMPTS)) || break
    done <<<"$runs"
    [[ -n $verdict ]] || return 0
    if [[ $verdict == flaky* ]] && ((count >= MAX_ATTEMPTS)); then
        echo "real ${verdict#flaky } (failed $count times)"
    elif [[ $verdict == real* ]] && only_drift "${verdict#real }"; then
        # Green alone, red merged with main: a generated table drifted (#173).
        # The tables are rebuilt from the merged tree; one that keeps failing
        # after that is a real failure.
        if ((count >= MAX_ATTEMPTS)); then
            echo "real ${verdict#real } (generated tables still failing after $count regenerations)"
        else
            echo "drift ${verdict#real }"
        fi
    else
        echo "$verdict"
    fi
}

# auto_merge_state <PR> — "<node id> <set|unset>": whether the pull request has
# auto-merge or a merge queue entry (GitHub clears the flag when it queues a
# pull request, so either counts). Non-zero when GitHub could not be read.
auto_merge_state() {
    local info
    info=$(gh api graphql -F owner="${SLUG%/*}" -F name="${SLUG#*/}" -F number="$1" -f query='
        query autoMergeCheck($owner: String!, $name: String!, $number: Int!) {
          repository(owner: $owner, name: $name) {
            pullRequest(number: $number) { id autoMergeRequest { enabledAt } mergeQueueEntry { state } }
          }
        }' -q '.data.repository.pullRequest | [.id, (if .autoMergeRequest != null or .mergeQueueEntry != null then "set" else "unset" end)] | @tsv' \
        2>>"$LOG" </dev/null) || return 1
    echo "${info//$'\t'/ }"
}

# Adds a pull request to the queue (auto-merge until its checks pass) and checks
# that it took (#173). "gh pr merge --auto" on a repository with a merge queue can
# print that the queue sets the strategy and set nothing, so the result is read
# back; while auto-merge is unset the GraphQL mutation is tried (twice). Says
# "re-enqueued" only when auto-merge or a queue entry is there.
enqueue() {
    [[ $DRY_RUN == 0 ]] || { echo "would re-enqueue"; return; }
    local try id='' status=unread
    gh pr merge "$1" -R "$SLUG" --auto </dev/null >>"$LOG" 2>&1 || true
    for try in 1 2 3; do
        $REFRESH_SLEEP "$ENQUEUE_WAIT"
        id='' status=unread
        read -r id status < <(auto_merge_state "$1") || true
        if [[ $status == set ]]; then
            echo "re-enqueued"
            return
        fi
        [[ $try == 3 || -z $id ]] && break
        gh api graphql -f id="$id" -f query='
            mutation($id: ID!) {
              enablePullRequestAutoMerge(input: {pullRequestId: $id, mergeMethod: SQUASH}) { pullRequest { number } }
            }' </dev/null >>"$LOG" 2>&1 || true
    done
    echo "re-enqueue failed, auto-merge is still $status, see $LOG"
}

# ---- the merge ---------------------------------------------------------------

remove_worktree() {
    if [[ -n $WORK ]]; then
        if [[ -n $JOB_PENDING ]]; then
            remove_job_worktree "$WORK" || return 1
        elif ! git -C "$ROOT" worktree remove --force "$WORK/wt" >/dev/null 2>&1; then
            rm -rf "$WORK/wt"
            git -C "$ROOT" worktree prune >/dev/null 2>&1
        fi
        rm -rf "$WORK"
        WORK=''
    fi
    git -C "$ROOT" update-ref -d "$FETCH_REF" >/dev/null 2>&1
}

# What a run leaves behind when it ends, however it ends: its worktree and refs, a
# push guard, and a job that was begun and not recorded (no result, so no candidate
# is kept for it).
cleanup() {
    local cleaned=1
    remove_worktree || cleaned=0
    [[ -z $GUARD_DIR ]] || rm -rf "$GUARD_DIR"
    if [[ -n $JOB_PENDING && $cleaned == 1 ]]; then
        git -C "$ROOT" update-ref -d "$JOB_REF_PREFIX/$JOB_PENDING" >/dev/null 2>&1
        rm -rf "${JOBS_DIR:?}/$JOB_PENDING"
    fi
}

push() { # push <worktree> <branch> [commit]   (never forced)
    [[ $DRY_RUN == 0 ]] || { say "dry run: not pushed"; return 0; }
    local said code try
    for ((try = 0; ; try++)); do
        code=0
        said=$(git -C "$1" push "$URL" "${3:-HEAD}:refs/heads/$2" 2>&1) || code=$?
        [[ -z $said ]] || printf '%s\n' "$said" >>"$LOG"
        ((code != 0 && try < ${#FETCH_WAITS[@]})) && [[ $said == *"$STALLED"* ]] || return "$code"
        $REFRESH_SLEEP "${FETCH_WAITS[try]}"
    done
}

# fetch_retry <git fetch arguments> — git fetch in $ROOT, its output in $LOG. Other
# scripts fetch this clone too: a refused ref lock is tried again, and so is a
# transfer that stood still. Nothing else.
fetch_retry() {
    local said code try
    for ((try = 0; ; try++)); do
        code=0
        said=$(git -C "$ROOT" fetch "$@" 2>&1) || code=$?
        [[ -z $said ]] || printf '%s\n' "$said" >>"$LOG"
        ((code != 0 && try < ${#FETCH_WAITS[@]})) && [[ $said =~ $FETCH_RACE || $said == *"$STALLED"* ]] || return "$code"
        $REFRESH_SLEEP "${FETCH_WAITS[try]}"
    done
}

# fetch_tips <branch> [<expected head> [<main to merge>]] — sets the caller's main
# and head, or MERGE_WHAT. With the head, a branch that is anywhere else is MERGE
# stale. With the main, that commit is used (it must be on main) however far main
# has moved since.
fetch_tips() {
    fetch_retry --no-tags "$URL" "+refs/heads/main:refs/remotes/origin/main" ||
        { MERGE_WHAT="could not fetch main" TRANSPORT_FAILED=1; return 1; }
    main=$(git -C "$ROOT" rev-parse refs/remotes/origin/main)
    if [[ -n ${3:-} ]]; then
        if git -C "$ROOT" cat-file -e "$3^{commit}" 2>/dev/null && git -C "$ROOT" merge-base --is-ancestor "$3" "$main"; then
            main=$3
        else
            MERGE_WHAT="the main to merge, $3, is not a commit of main"
            return 1
        fi
    fi
    fetch_retry --no-tags "$URL" "+refs/heads/$1:$FETCH_REF" ||
        { MERGE_WHAT="could not fetch $1" TRANSPORT_FAILED=1; return 1; }
    head=$(git -C "$ROOT" rev-parse "$FETCH_REF")
    if [[ -n ${2:-} && $head != "$2" ]]; then
        MERGE=stale MERGE_WHAT="the branch moved: it was at $2 and is at $head"
        return 1
    fi
}

# prepare_merge <branch> <on|off|force> [<expected head> [<main to merge>]] —
# merges main and regenerates the tables (on: all of them after a merge; off: the
# conflicted ones; force: all, also when main is already in) up to the signed commit,
# and pushes nothing. Sets MERGE (current|prepared|conflict|failed|stale), MERGE_WHAT,
# MERGE_REASON (why a conflict is one: legacy-owner, registry, source, rows,
# retired, regeneration or unresolved) and MERGE_FILES (what was rewritten). With
# MERGE prepared, the commit is HEAD of the worktree PREP_WT (a merge of the head and
# the main, or, for a branch that already holds main, a commit of regenerated
# tables on the head) and MERGE_KIND says refreshed or regenerated.
prepare_merge() {
    local branch=$1 mode=$2 main head wt path views conflicted='' behind=1 form_status=0
    MERGE=failed MERGE_WHAT='' MERGE_FILES='' MERGE_REASON='' MERGE_KIND=''
    PREP_WT=''
    fetch_tips "$branch" "${3:-}" "${4:-}" || return
    definition_query same-form "$ROOT" "$head" "$main" >>"$LOG" 2>&1 || form_status=$?
    if ((form_status)); then
        MERGE=conflict MERGE_REASON=definition-form
        if ((form_status == 1)); then MERGE_WHAT=$MIGRATION_REQUIRED; else MERGE_WHAT="could not read the active definition form, see $LOG"; fi
        return
    fi
    if legacy_catalog_owner_changed "$main" "$head"; then
        MERGE=conflict MERGE_WHAT=$LEGACY_OWNER_MESSAGE MERGE_REASON=legacy-owner
        return
    fi

    ! git -C "$ROOT" merge-base --is-ancestor "$main" "$head" || behind=0
    if [[ $behind == 0 && $mode != force ]]; then
        if ! load_tables; then
            MERGE=conflict MERGE_WHAT=$TABLES_PROBLEM MERGE_REASON=registry
            return
        fi
        views=$(tracked_retired_paths "$ROOT" "$head") || return
        if [[ -n $views ]]; then
            MERGE=conflict MERGE_WHAT="retired generated tables are tracked: $(paste -sd' ' - <<<"$views")" MERGE_REASON=retired
            return
        fi
        MERGE=current
        return
    fi

    if [[ -n $JOB_PENDING ]]; then
        WORK=$JOBS_DIR/$JOB_PENDING/work
    else
        WORK=$(mktemp -d "${TMPDIR:-/tmp}/pr-refresh.XXXXXX") ||
            { MERGE_WHAT="could not make a temporary folder"; return; }
    fi
    wt=$WORK/wt
    git -C "$ROOT" worktree add --detach "$wt" "$head" >>"$LOG" 2>&1 ||
        { MERGE_WHAT="could not make a worktree, see $LOG"; return; }

    local clean=1
    if [[ $behind == 1 ]] && ! git -C "$wt" merge --no-ff --no-commit "$main" >>"$LOG" 2>&1; then
        clean=0
        conflicted=$(git -C "$wt" -c core.quotePath=false diff --name-only --diff-filter=U)
        [[ -n $conflicted ]] || { MERGE_WHAT="git merge failed, see $LOG"; return; }
    fi

    # The merged tree's own list, so that a table this branch adds is known.
    if [[ $'\n'$conflicted$'\n' == *$'\nscripts/generated-tables.tsv\n'* ]]; then
        MERGE=conflict MERGE_WHAT=$(paste -sd' ' - <<<"$conflicted") MERGE_REASON=registry
        return
    fi
    if ! load_tables "$wt/scripts"; then
        MERGE=conflict MERGE_WHAT=$TABLES_PROBLEM MERGE_REASON=registry
        return
    fi

    local generators=() source=0 retired_views unresolved
    retired_views=$(retired_paths)
    if [[ $clean == 0 ]]; then
        while IFS= read -r path; do
            classify_path "$path"
            case $KIND in
                source) source=1 ;;
                rows) ;;
                *) generators+=("$KIND") ;;
            esac
        done <<<"$conflicted"
        MERGE_WHAT=$(paste -sd' ' - <<<"$conflicted")
        if [[ $source == 1 ]]; then
            git -C "$wt" merge --abort >>"$LOG" 2>&1
            MERGE=conflict MERGE_REASON=source
            return
        fi

        # Row by row first, so that a row only one side added or lowered stays:
        # the baseline rows of a ban this branch adds are nowhere else (#5184).
        (cd "$wt" && "$PYTHON" scripts/merge-rows.py --resolve) >>"$LOG" 2>&1
        # What is left has a row both sides changed. A hand-kept table needs an
        # agent; a generated file takes main's side and is rebuilt below. The list
        # is read to its end first: a diff still running refreshes the index, and
        # its lock would make the first command of the loop fail.
        unresolved=$(git -C "$wt" -c core.quotePath=false diff --name-only --diff-filter=U)
        while IFS= read -r path; do
            [[ -n $path ]] || continue
            classify_path "$path"
            if [[ $'\n'$retired_views$'\n' == *$'\n'"$path"$'\n'* ]]; then
                git -C "$wt" rm -q --force -- "$path" >>"$LOG" 2>&1
            elif [[ $KIND == rows ]]; then
                git -C "$wt" merge --abort >>"$LOG" 2>&1
                MERGE=conflict MERGE_REASON=rows
                return
            elif git -C "$wt" cat-file -e ":3:$path" 2>/dev/null; then
                git -C "$wt" checkout --theirs -- "$path" >>"$LOG" 2>&1
                git -C "$wt" add -- "$path" >>"$LOG" 2>&1
            else
                git -C "$wt" rm -q --force -- "$path" >>"$LOG" 2>&1
            fi
        done <<<"$unresolved"
    fi

    views=$(tracked_retired_paths "$wt") || return
    if [[ -n $views ]]; then
        MERGE=conflict MERGE_WHAT="retired generated tables are tracked: $(paste -sd' ' - <<<"$views")" MERGE_REASON=retired
        return
    fi

    # Rows a branch added to the old covering-tests table move to the branch's own
    # file, so that main's next change to it cannot conflict with this branch.
    if [[ $behind == 1 ]] && grep -qs -- '--move-rows' "$wt/scripts/covering-tests.py"; then
        if ! (cd "$wt" && "$PYTHON" scripts/covering-tests.py --move-rows "$main" --name "$branch") >>"$LOG" 2>&1 ||
            ! git -C "$wt" add -A -- tools >>"$LOG" 2>&1; then
            MERGE=conflict MERGE_WHAT="could not move the rows of tools/covering-tests.tsv, see $LOG" MERGE_REASON=rows
            return
        fi
    fi

    # A generated file that conflicted holds a mix of two sides, so it has to be
    # written; otherwise the guards are asked first. A forced run always writes.
    CHECK_FIRST=0
    [[ $mode != on || ${#generators[@]} != 0 ]] || CHECK_FIRST=1
    if [[ $mode == on && $clean == 1 ]] && inputs_from_one_side "$wt" "$main"; then
        say "one side changed no input of a table: nothing to regenerate"
    elif [[ $mode != off ]]; then
        generators=($(all_generators))
    fi
    # --no-regenerate runs no generator: it must not push a card admitted without one.
    if [[ $mode == off && $behind == 1 && ${#generators[@]} == 0 ]]; then
        local completed
        completed=$(merged_completions "$wt" "$main") || { MERGE_WHAT="could not read the merged records, see $LOG"; return; }
        if [[ -n $completed ]]; then
            MERGE=conflict MERGE_WHAT="the merge completes $(paste -sd';' - <<<"$completed"): refresh without --no-regenerate"
            MERGE_REASON=regeneration
            return
        fi
    fi
    if ((${#generators[@]})); then
        if ! regenerate "$wt" "$main" "${generators[@]}"; then
            MERGE=conflict MERGE_WHAT+="${MERGE_WHAT:+ }($REGEN_PROBLEM)" MERGE_REASON=regeneration
            return
        fi
        MERGE_FILES=$REGEN_FILES
    fi
    [[ -z $(git -C "$wt" ls-files -u) ]] || { MERGE=conflict MERGE_REASON=unresolved; return; }
    views=$(tracked_retired_paths "$wt") || return
    if [[ -n $views ]]; then
        MERGE=conflict MERGE_WHAT="regeneration restored retired generated tables: $(paste -sd' ' - <<<"$views")" MERGE_REASON=retired
        return
    fi
    if [[ $behind == 0 && -z $MERGE_FILES ]]; then
        MERGE=current
        return
    fi

    if [[ -n ${3:-} ]]; then
        # Keep the operator's identity and names from the merged tree out of the public merge message.
        GIT_AUTHOR_NAME=$MERGE_AUTHOR GIT_COMMITTER_NAME=$MERGE_AUTHOR \
            GIT_AUTHOR_EMAIL=$MERGE_EMAIL GIT_COMMITTER_EMAIL=$MERGE_EMAIL \
            git -C "$wt" commit -s -m "$MERGE_SUBJECT" >>"$LOG" 2>&1 ||
            { MERGE=failed MERGE_WHAT="could not commit, see $LOG"; return; }
        if ! clean_merge_message "$wt" HEAD; then
            MERGE=failed MERGE_WHAT="the automation merge message was changed"
            return
        fi
    else
        local message=(-m "Regenerate the generated tables")
        [[ $behind == 0 ]] || message=(-m "Merge branch 'main' into $branch")
        local rewritten
        rewritten=$({ [[ $clean == 1 ]] || printf '%s\n' "$conflicted"; printf '%s\n' "$MERGE_FILES"; } | grep . | sort -u)
        [[ -z $rewritten ]] ||
            message+=(-m "Regenerated from the merged tree (tools/pr-refresh.sh):"$'\n'"$(head -60 <<<"$rewritten")")
        git -C "$wt" commit -s "${message[@]}" >>"$LOG" 2>&1 ||
            { MERGE=failed MERGE_WHAT="could not commit, see $LOG"; return; }
    fi
    MERGE=prepared MERGE_KIND=refreshed
    [[ $clean == 1 && -z $MERGE_FILES ]] || MERGE_KIND=regenerated
    PREP_WT=$wt
}

# merge_main <branch> <on|off|force> [<expected head> [<main to merge>]] — the
# merge pushed: prepare_merge, then (the caller's BEFORE_PUSH first, which sets
# MERGE_WHAT when it refuses) the push, ordinary, or guarded by PUSH_EXPECT when that
# names the head the branch must still be at. Sets MERGE as prepare_merge does, but
# refreshed or regenerated instead of prepared.
merge_main() {
    local branch=$1
    prepare_merge "$@"
    [[ $MERGE == prepared ]] || return 0
    [[ -z $BEFORE_PUSH ]] || "$BEFORE_PUSH" || { MERGE=failed; return; }
    if [[ -n $PUSH_EXPECT ]]; then
        guarded_push "$PREP_WT" "$branch" "$(git -C "$PREP_WT" rev-parse HEAD)" "$PUSH_EXPECT" ||
            { MERGE=failed MERGE_WHAT="push refused (did the branch move?)"; return; }
    else
        push "$PREP_WT" "$branch" ||
            { MERGE=failed MERGE_WHAT="push rejected (did the branch move?), see $LOG"; return; }
    fi
    MERGE=$MERGE_KIND
    [[ -z $MERGE_FILES ]] || say "rewrote: $(paste -sd' ' - <<<"$MERGE_FILES")"
}

# Whether the branch head is itself a merge of main: a refresh already tried.
head_merges_main() {
    local second
    fetch_retry --no-tags "$URL" "+refs/heads/main:refs/remotes/origin/main" "+refs/heads/$1:refs/pr-refresh/$$" || return 1
    second=$(git -C "$ROOT" rev-parse -q --verify "refs/pr-refresh/$$^2") || return 1
    git -C "$ROOT" merge-base --is-ancestor "$second" refs/remotes/origin/main
}

protected_branch() {
    [[ $1 == main || $1 == master || $1 == refs/* || $1 == gh-readonly-queue/* ]]
}

# ---- prepare and publish (#6178) ---------------------------------------------------
#
# The watcher merges a draft in two steps so that its poll never waits for a build:
# --prepare makes the merge commit in a throwaway worktree and records it, --publish
# pushes it later if nothing moved. Everything passes as quoted arguments and one
# key and value to a line; nothing read from a result is ever evaluated.

JOB_REF_PREFIX=refs/pr-refresh-jobs
JOB_HEAD_PREFIX=refs/pr-refresh-job-heads
MERGE_AUTHOR='Majik pr-refresh'
MERGE_EMAIL=pr-refresh@example.invalid
MERGE_SUBJECT='Merge main with tools/pr-refresh.sh'
RESULT_VERSION=1
RESULT_MAX_AGE=${RESULT_MAX_AGE:-3600}  # seconds a prepared candidate may wait to be published

now() { echo "${REFRESH_NOW:-$(date +%s)}"; }

# one_line <text> — the text on one line with no control character, cut short.
one_line() { printf '%s' "$1" | tr '\000-\037\177' '?' | cut -c1-2000; }

job_summary() {
    local summary=${1//"$LOG.diff"/the local diff}
    one_line "${summary//"$LOG"/the local log}"
}

clean_merge_message() {
    [[ $(git -C "$1" show -s --format=%B "$2" 2>>"$LOG") == "$MERGE_SUBJECT"$'\n\n'"Signed-off-by: $MERGE_AUTHOR <$MERGE_EMAIL>" ]]
}

full_sha() { [[ $1 =~ ^[0-9a-f]{40}$ ]]; }
valid_job() {
    [[ $1 =~ ^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$ ]] && git check-ref-format "$JOB_REF_PREFIX/$1"
}
# valid_branch <name> — a name a pull request branch can have and a refresh may push to.
valid_branch() {
    [[ -n $1 && $1 != -* ]] && ! protected_branch "$1" && git check-ref-format "refs/heads/$1" 2>/dev/null
}

# The watcher supplies the repository from its GitHub read. Check the effective
# fetch and push URLs (including Git rewrites). A watched push uses this named
# remote, with the hook checking the actual URL again.
verify_job_origin() {
    [[ -n ${PR_REFRESH_EXPECT_ORIGIN:-} ]] || return 0
    local expected="https://github.com/${PR_REFRESH_EXPECT_ORIGIN,,}"
    JOB_PUSH_URL=$(git -C "$ROOT" remote get-url --push --all origin) || return 1
    [[ ${URL,,} == "$expected" || ${URL,,} == "$expected.git" ]] &&
        [[ ${JOB_PUSH_URL,,} == "$expected" || ${JOB_PUSH_URL,,} == "$expected.git" ]]
}

# A killed prepare leaves a job-specific worktree and fetch ref that discard can find.
remove_job_worktree() {
    git -C "$ROOT" worktree remove --force "$1/wt" >>"$LOG" 2>&1 || [[ ! -e $1/wt/.git ]]
}

# write_result <outcome> <kind> <reason> <candidate> <files> <what> — the result of
# the job in J_JOB, J_PR, J_BRANCH, J_HEAD and J_MAIN, atomically: a reader sees the
# whole file or none.
write_result() {
    local dir=$JOBS_DIR/$J_JOB tmp
    tmp=$dir/result.tmp.$$
    {
        printf 'version\t%s\n' "$RESULT_VERSION"
        printf 'job\t%s\n' "$J_JOB"
        printf 'pr\t%s\n' "$J_PR"
        printf 'branch\t%s\n' "$J_BRANCH"
        printf 'head\t%s\n' "$J_HEAD"
        printf 'main\t%s\n' "$J_MAIN"
        printf 'time\t%s\n' "$(now)"
        printf 'outcome\t%s\n' "$1"
        printf 'kind\t%s\n' "${2:--}"
        printf 'reason\t%s\n' "${3:--}"
        printf 'candidate\t%s\n' "${4:--}"
        printf 'files\t%s\n' "$(one_line "${5:--}")"
        printf 'what\t%s\n' "$(one_line "${6:--}")"
    } >"$tmp" || { rm -f "$tmp"; return 1; }
    mv -f "$tmp" "$dir/result" || { rm -f "$tmp"; return 1; }
}

# read_result <file> — sets R_version R_job R_pr R_branch R_head R_main R_time
# R_outcome R_kind R_reason R_candidate R_files R_what. Non-zero for a file that is
# missing, has a key it does not know or twice, or lacks one.
read_result() {
    local line key value seen=' ' count=0
    R_version='' R_job='' R_pr='' R_branch='' R_head='' R_main='' R_time='' R_outcome='' R_kind='' R_reason='' R_candidate='' R_files='' R_what=''
    [[ -f $1 ]] || return 1
    while IFS= read -r line || [[ -n $line ]]; do
        [[ $line == *$'\t'* ]] || return 1
        key=${line%%$'\t'*} value=${line#*$'\t'}
        [[ -n $value && $value != *[[:cntrl:]]* ]] || return 1
        [[ $seen != *" $key "* ]] || return 1
        seen+="$key "
        count=$((count + 1))
        case $key in
            version) R_version=$value ;;
            job) R_job=$value ;;
            pr) R_pr=$value ;;
            branch) R_branch=$value ;;
            head) R_head=$value ;;
            main) R_main=$value ;;
            time) R_time=$value ;;
            outcome) R_outcome=$value ;;
            kind) R_kind=$value ;;
            reason) R_reason=$value ;;
            candidate) R_candidate=$value ;;
            files) R_files=$value ;;
            what) R_what=$value ;;
            *) return 1 ;;
        esac
    done <"$1"
    ((count == 13))  # every key once: no key is unknown or repeated
}

# push_guard <dir> — writes the pre-push hook of guarded_push into the folder: the
# push goes through only when it updates the one branch it was made for, from the
# head it must still be at (what the remote advertised) to the commit it was made
# for. A branch that was deleted, rewound or moved reads as another head.
push_guard() {
    cat >"$1/pre-push" <<'HOOK'
#!/bin/sh
if [ -n "$PR_REFRESH_GUARD_URL" ] && [ "$2" != "$PR_REFRESH_GUARD_URL" ]; then
    echo "pr-refresh: guarded push found an unexpected ref or head" >&2
    exit 1
fi
count=0
while read -r local_ref local_oid remote_ref remote_oid; do
    count=$((count + 1))
    if [ "$remote_ref" != "refs/heads/$PR_REFRESH_GUARD_BRANCH" ] ||
        [ "$remote_oid" != "$PR_REFRESH_GUARD_OLD" ] ||
        [ "$local_oid" != "$PR_REFRESH_GUARD_NEW" ]; then
        echo "pr-refresh: guarded push found an unexpected ref or head" >&2
        exit 1
    fi
done
[ "$count" -le 1 ] # Git also calls the hook when there is no update to send.
HOOK
    chmod +x "$1/pre-push"
}

# guarded_push <repository> <branch> <commit> <head the branch must be at> [guard folder parent] — the
# ordinary push, never forced, that fails unless the branch is still at that head.
guarded_push() {
    PUSH_MOVED=0
    [[ $DRY_RUN == 0 ]] || { say "dry run: not pushed"; return 0; }
    local n=${GIT_CONFIG_COUNT:-0} status=0
    GUARD_DIR=$(mktemp -d "${5:-${TMPDIR:-/tmp}}/pr-refresh-guard.XXXXXX") || return 1
    push_guard "$GUARD_DIR" || { rm -rf "$GUARD_DIR"; GUARD_DIR=''; return 1; }
    env LC_ALL=C "PR_REFRESH_GUARD_BRANCH=$2" "PR_REFRESH_GUARD_OLD=$4" "PR_REFRESH_GUARD_NEW=$3" \
        "PR_REFRESH_GUARD_URL=${JOB_PUSH_URL:-}" \
        "GIT_CONFIG_COUNT=$((n + 1))" "GIT_CONFIG_KEY_$n=core.hooksPath" "GIT_CONFIG_VALUE_$n=$GUARD_DIR" \
        git -C "$1" -c push.followTags=false push --porcelain "$URL" "$3:refs/heads/$2" >>"$LOG" 2>&1 || status=$?
    rm -rf "$GUARD_DIR"
    GUARD_DIR=''
    if ((status)); then
        if grep -qE '^pr-refresh: guarded push found an unexpected ref or head$|^![[:space:]].*\[rejected\] \((fetch first|non-fast-forward|stale info)\)' "$LOG"; then
            PUSH_MOVED=1
        else
            TRANSPORT_FAILED=1
            tail -n 5 "$LOG" >&2
        fi
    fi
    return $status
}

# prepare_job <job> <PR> <branch> <head> <main> — see the header.
prepare_job() {
    local job=$1 pr=$2 branch=$3 head=$4 main=$5 candidate=- outcome
    ID=$pr
    [[ $pr =~ ^[0-9]+$ ]] || { ID=$job; report SKIPPED "(not a pull request number)"; return; }
    valid_job "$job" || { report SKIPPED "(not a job name)"; return; }
    valid_branch "$branch" || { report SKIPPED "(not a branch that is pushed to)"; return; }
    if ! full_sha "$head" || ! full_sha "$main"; then report SKIPPED "(the head and the main are full commit ids)"; return; fi
    J_JOB=$job J_PR=$pr J_BRANCH=$branch J_HEAD=$head J_MAIN=$main
    if ! mkdir -p "$JOBS_DIR" || ! JOBS_DIR=$(cd -- "$JOBS_DIR" && pwd -P) || ! mkdir "$JOBS_DIR/$job" 2>/dev/null; then
        report SKIPPED "(job $job already exists or the jobs directory cannot be written)"
        return
    fi
    JOB_PENDING=$job
    FETCH_REF=$JOB_HEAD_PREFIX/$job

    prepare_merge "$branch" "$REGEN" "$head" "$main"
    if [[ $MERGE == prepared ]]; then
        if ! candidate=$(git -C "$PREP_WT" rev-parse HEAD) || ! git -C "$ROOT" update-ref "$JOB_REF_PREFIX/$job" "$candidate"; then
            MERGE=failed MERGE_WHAT="could not keep the candidate, see $LOG" candidate=-
        fi
    fi
    outcome=$MERGE
    remove_worktree || { report SKIPPED "(could not clean up job $job)"; return; }
    FETCH_REF=refs/pr-refresh/$$
    MERGE_WHAT=$(job_summary "$MERGE_WHAT")
    write_result "$outcome" "$MERGE_KIND" "$MERGE_REASON" "$candidate" "$(paste -sd' ' - <<<"$MERGE_FILES")" "$MERGE_WHAT" ||
        { report SKIPPED "(could not write the result of job $job)"; return; }
    JOB_PENDING=''
    case $outcome in
        prepared) report PREPARED "($MERGE_KIND; $candidate)" ;;
        current) report SKIPPED "(up to date with main)" ;;
        conflict) report NEEDS-AGENT "$MERGE_WHAT" ;;
        *) report SKIPPED "(${MERGE_WHAT:-could not prepare the merge})" ;;
    esac
}

# publish_job <job> <PR> <branch> <head> [<current main>] — pushes the candidate of a
# prepared job.
publish_job() {
    local job=$1 pr=$2 branch=$3 head=$4 current=${5:-} parents age dir conflicts status=0
    ID=$pr
    [[ $pr =~ ^[0-9]+$ ]] || { ID=$job; report SKIPPED "(not a pull request number)"; return; }
    valid_job "$job" || { report SKIPPED "(not a job name)"; return; }
    valid_branch "$branch" || { report SKIPPED "(not a branch that is pushed to)"; return; }
    full_sha "$head" || { report SKIPPED "(the head is a full commit id)"; return; }
    read_result "$JOBS_DIR/$job/result" || { report SKIPPED "(job $job has no readable result)"; return; }
    [[ $R_version == "$RESULT_VERSION" && $R_job == "$job" && $R_pr == "$pr" && $R_branch == "$branch" && $R_head == "$head" ]] ||
        { report SKIPPED "(the result of job $job is for another pull request, branch or head)"; return; }
    case $R_outcome in
        prepared) ;;
        current|conflict|failed|stale|published) report SKIPPED "(job $job ended as $R_outcome: nothing to publish)"; return ;;
        *) report SKIPPED "(the result of job $job is damaged)"; return ;;
    esac
    full_sha "$R_main" && full_sha "$R_candidate" && [[ $R_time =~ ^(0|[1-9][0-9]{0,11})$ && $R_kind =~ ^(refreshed|regenerated)$ ]] ||
        { report SKIPPED "(the result of job $job is damaged)"; return; }
    age=$(($(now) - R_time))
    ((age >= 0 && age <= RESULT_MAX_AGE)) || { report SKIPPED "(the result of job $job is $age s old: prepare it again)"; return; }
    [[ $(git -C "$ROOT" rev-parse -q --verify "$JOB_REF_PREFIX/$job" 2>/dev/null) == "$R_candidate" ]] ||
        { report SKIPPED "(the candidate of job $job is gone)"; return; }
    parents=$(git -C "$ROOT" rev-list --parents -n 1 "$R_candidate" 2>/dev/null) || parents=''
    [[ $parents == "$R_candidate $head $R_main" ]] ||
        { report SKIPPED "(the candidate of job $job is not the merge of that head and that main)"; return; }
    clean_merge_message "$ROOT" "$R_candidate" ||
        { report SKIPPED "(the candidate of job $job lacks the signed automation message)"; return; }
    dir=$(cd -- "$JOBS_DIR/$job" && pwd -P) || { report SKIPPED "(could not open job $job)"; return; }
    if [[ -n $current && $current != "$R_main" ]]; then
        # Main moved while the candidate was waiting: it may go out only if it still merges.
        full_sha "$current" || { report SKIPPED "(the current main is a full commit id)"; return; }
        fetch_retry --no-tags "$URL" "+refs/heads/main:refs/remotes/origin/main" ||
            { TRANSPORT_FAILED=1; report SKIPPED "(could not fetch main to check the candidate against it)"; return; }
        git -C "$ROOT" cat-file -e "$current^{commit}" 2>/dev/null && git -C "$ROOT" merge-base --is-ancestor "$current" refs/remotes/origin/main ||
            { report SKIPPED "(main moved: $current is no commit of main)"; return; }
        git -C "$ROOT" merge-base --is-ancestor "$R_main" "$current" ||
            { report SKIPPED "(main moved: it does not hold the main of job $job)"; return; }
        if ! definition_query same-form "$ROOT" "$R_candidate" "$current" >>"$LOG" 2>&1; then
            report SKIPPED "(main moved: $MIGRATION_REQUIRED, or the active form could not be read)"
            return
        fi
        conflicts=$(text_conflicts "$R_candidate" "$current") || status=$?
        if ((status == 1)); then
            report SKIPPED "(main moved: the candidate of job $job conflicts with it in $(one_line "$(paste -sd' ' - <<<"$conflicts")"))"
            return
        elif ((status != 0)); then
            report SKIPPED "(main moved: the candidate of job $job could not be checked against it)"
            return
        fi
    fi

    J_JOB=$job J_PR=$pr J_BRANCH=$branch J_HEAD=$head J_MAIN=$R_main
    if ! guarded_push "$ROOT" "$branch" "$R_candidate" "$head" "$dir"; then
        if [[ $PUSH_MOVED == 1 ]]; then
            report SKIPPED "(the branch moved: the job was made for $head)"
        else
            report SKIPPED "(push refused; see the local log)"
        fi
        return
    fi
    if write_result published "$R_kind" "$R_reason" "$R_candidate" "$R_files" "$R_what"; then
        git -C "$ROOT" update-ref -d "$JOB_REF_PREFIX/$job" "$R_candidate" >>"$LOG" 2>&1
    else
        say "could not mark the job published"
    fi
    report "${R_kind^^}" "(published $R_candidate)"
}

# discard_job <job> — drops the candidate and the result of a job, whatever state it is in.
discard_job() {
    local job=$1
    ID=$job
    valid_job "$job" || { report SKIPPED "(not a job name)"; return; }
    if [[ -d $JOBS_DIR/$job ]]; then
        local dir base
        base=$(cd -- "$JOBS_DIR" && pwd -P) && dir=$(cd -- "$JOBS_DIR/$job" && pwd -P) &&
            [[ $dir == "${base%/}/$job" && ! -L $dir/work && ! -L $dir/work/wt ]] && remove_job_worktree "$dir/work" ||
            { report SKIPPED "(could not remove the worktree of job $job)"; return; }
    fi
    git -C "$ROOT" update-ref --stdin >>"$LOG" 2>&1 <<REFS || { report SKIPPED "(could not remove the refs of job $job)"; return; }
delete $JOB_REF_PREFIX/$job
delete $JOB_HEAD_PREFIX/$job
REFS
    rm -rf "${JOBS_DIR:?}/$job" || { report SKIPPED "(could not remove job $job)"; return; }
    report DISCARDED
}

# refresh_merge_only <PR> — the holder's merge: the pull request is read once and
# main is merged in with no queue action.
refresh_merge_only() {
    local pr=$1 state fork base branch oid mergeable queue auto last id dry='' note
    read_pr "$pr" || { TRANSPORT_FAILED=1; report SKIPPED "(could not read the pull request; see the local log)"; return; }
    [[ $state == OPEN ]] || { report SKIPPED "(${state,,})"; return; }
    [[ $fork == false ]] || { report SKIPPED "(from a fork)"; return; }
    [[ $base == main ]] || { report SKIPPED "(base is $base, not main)"; return; }
    valid_branch "$branch" || { report SKIPPED "($branch is never pushed to)"; return; }
    [[ $queue == - ]] || { report SKIPPED "(in the merge queue as ${queue,,}: settle that first)"; return; }
    [[ $auto == false ]] || { report SKIPPED "(auto-merge is on: turn it off first)"; return; }
    full_sha "$oid" || { report SKIPPED "(could not read its head)"; return; }

    # Main is merged in only for a reason. A branch that holds main goes on: it
    # has its own answer.
    if [[ $EVEN_IF_CLEAN == 0 && $mergeable != CONFLICTING ]]; then
        local main head trial=0
        fetch_tips "$branch" "$oid" || { report SKIPPED "($MERGE_WHAT)"; return; }
        if ! git -C "$ROOT" merge-base --is-ancestor "$main" "$head"; then
            text_conflicts "$head" "$main" >/dev/null || trial=$?
            ((trial != 0)) || { report SKIPPED "(no conflict: the queue tests the merge)"; return; }
            ((trial == 1)) || { report SKIPPED "(could not trial-merge main, see the local log)"; return; }
        fi
    fi

    PUSH_EXPECT=$oid
    merge_main "$branch" "$REGEN" "$oid"
    PUSH_EXPECT=''
    MERGE_WHAT=$(job_summary "$MERGE_WHAT")
    [[ $DRY_RUN == 0 ]] || dry="(dry run: nothing pushed)"
    case $MERGE in
        conflict) report NEEDS-AGENT "$MERGE_WHAT" ;;
        current) report SKIPPED "(up to date with main)" ;;
        refreshed | regenerated)
            note="(merge only$dry"
            [[ -z $MERGE_FILES ]] || note+="; rewrote $(some_files "$MERGE_FILES")"
            report "${MERGE^^}" "$note)"
            ;;
        *) report SKIPPED "(${MERGE_WHAT:-could not merge main})" ;;
    esac
}

# ---- one pull request ----------------------------------------------------------

refresh_branch() {
    if protected_branch "$1"; then report SKIPPED "($1 is never pushed to)"; return; fi
    merge_main "$1" "$REGEN"
    local dry=''
    [[ $DRY_RUN == 0 ]] || dry="(dry run: nothing pushed)"
    case $MERGE in
        current) report SKIPPED "(up to date with main)" ;;
        refreshed) report REFRESHED "$dry" ;;
        regenerated) report REGENERATED "$dry${MERGE_FILES:+(rewrote $(some_files "$MERGE_FILES"))}" ;;
        conflict) report NEEDS-AGENT "$MERGE_WHAT" ;;
        failed) report SKIPPED "($MERGE_WHAT)" ;;
    esac
}

# The catalog facts count what is proved (cells 48/60). Two sides that each raise
# one count to the same value merge as text with no conflict, and the file keeps
# that value, not the total; only the generator gives it. So a merge that runs
# nothing is not for a branch where both sides changed the facts of one family
# (its family- file or one of its partition- files).
FACTS=Majik.Core/CardData/Catalog/Facts

# fact_families <from> <to> — the families, one a line and sorted, whose facts differ.
fact_families() {
    local paths
    paths=$(git -C "$ROOT" diff --name-only --no-renames "$1" "$2" -- "$FACTS") || return 1
    sed -nE 's#^.*/(family-([a-z0-9-]+)|partition-([a-z0-9-]+)--[0-9a-f]+)\.tsv$#\2\3#p' <<<"$paths" | LC_ALL=C sort -u
}

# families_both_changed <main> <head> — the families whose facts both changed since their merge base.
families_both_changed() {
    local base ours theirs
    base=$(git -C "$ROOT" merge-base "$1" "$2") && ours=$(fact_families "$base" "$2") &&
        theirs=$(fact_families "$base" "$1") || return 1
    LC_ALL=C comm -12 <(printf '%s\n' "$ours") <(printf '%s\n' "$theirs") | grep . || true
}

# The rows-only merge (#4897). It works on git objects alone (git merge-tree):
# the branch is never checked out, and the attributes and the merge driver are
# those of this checkout (main's in CI), so nothing of the branch is run.
refresh_rows() {
    local branch=$1 main head status=0 conflicted path outside='' files tree views who commit dry='' families
    if protected_branch "$branch"; then report SKIPPED "($branch is never pushed to)"; return; fi
    fetch_tips "$branch" || { report SKIPPED "($MERGE_WHAT)"; return; }
    if ! definition_query same-form "$ROOT" "$head" "$main" >>"$LOG" 2>&1; then
        report SKIPPED "($MIGRATION_REQUIRED, or the active form could not be read)"
        return
    fi
    ! git -C "$ROOT" merge-base --is-ancestor "$main" "$head" || { report SKIPPED "(up to date with main)"; return; }

    conflicted=$(text_conflicts "$head" "$main") || status=$?
    ((status != 0)) || { report SKIPPED "(no conflict with main)"; return; }
    ((status == 1)) || { report SKIPPED "(git merge-tree failed, see $LOG)"; return; }

    while IFS= read -r path; do
        [[ $(git -C "$ROOT" -c core.quotePath=false check-attr merge -- "$path") == *": merge: majik-rows" ]] ||
            outside+=" $path"
    done <<<"$conflicted"
    [[ -z $outside ]] || { report SKIPPED "(conflicts outside the generated tables:$outside)"; return; }
    files=$(paste -sd' ' - <<<"$conflicted")
    families=$(families_both_changed "$main" "$head") ||
        { report SKIPPED "(could not compare the catalog facts, see $LOG)"; return; }
    [[ -z $families ]] ||
        { report SKIPPED "(both sides changed the catalog facts of $(some_files "$families"), run tools/pr-refresh.sh)"; return; }

    # The paths go through the environment: Git Bash would rewrite them inside -c.
    tree=$(MAJIK_PYTHON=$PYTHON MAJIK_ROWS=$ROOT/scripts/merge-rows.py git -C "$ROOT"         -c merge.majik-rows.driver='"$MAJIK_PYTHON" -I "$MAJIK_ROWS" %O %A %B %P'         merge-tree --write-tree --no-messages "$head" "$main" 2>>"$LOG") ||
        { report SKIPPED "(both sides changed a row, run tools/pr-refresh.sh locally: $files)"; return; }
    load_tables || { report NEEDS-AGENT "$TABLES_PROBLEM"; return; }
    views=$(tracked_retired_paths "$ROOT" "$tree") || { report NEEDS-AGENT "could not inspect merged retired paths"; return; }
    [[ -z $views ]] || { report NEEDS-AGENT "retired generated tables are tracked: $(paste -sd' ' - <<<"$views")"; return; }
    # Rows alone can complete a card, and nothing here can generate its definition.
    local completed
    completed=$(completed_cards "$ROOT" "$tree" "$head" "$main") ||
        { report SKIPPED "(could not read the merged records, see $LOG)"; return; }
    [[ -z $completed ]] ||
        { report SKIPPED "(the merge completes $(paste -sd';' - <<<"$completed"), run tools/pr-refresh.sh)"; return; }

    who=$(git -C "$ROOT" var GIT_COMMITTER_IDENT) &&
        commit=$(git -C "$ROOT" commit-tree "$tree" -p "$head" -p "$main" -m "Merge branch 'main' into $branch"             -m "Generated tables merged row by row: $files" -m "Signed-off-by: ${who%>*}>" 2>>"$LOG") ||
        { report NEEDS-AGENT "could not commit, see $LOG"; return; }

    [[ $DRY_RUN == 0 ]] || dry="(dry run: nothing pushed)"
    if push "$ROOT" "$branch" "$commit"; then
        report REFRESHED "(rows merged: $files)${dry:+ $dry}"
    elif [[ $(git -C "$ROOT" ls-remote "$URL" "refs/heads/$branch" 2>>"$LOG" | cut -f1) != "$head" ]]; then
        report SKIPPED "(the branch moved while merging)"
    else
        tail -n 5 "$LOG" >&2  # the only copy of the reason on a CI runner
        report NEEDS-AGENT "push refused, see $LOG"
    fi
}

# read_pr <PR> — sets the caller's state, fork, base, branch, oid, mergeable,
# queue (the state of its merge queue entry, "-" when it has none), auto,
# last (why the queue last removed it, "-" when it was not removed since) and
# id (its GraphQL node id).
read_pr() {
    local info
    info=$(gh api graphql -F owner="${SLUG%/*}" -F name="${SLUG#*/}" -F number="$1" -f query='
        query($owner: String!, $name: String!, $number: Int!) {
          repository(owner: $owner, name: $name) {
            pullRequest(number: $number) {
              id state isCrossRepository baseRefName headRefName headRefOid mergeable
              mergeQueueEntry { state }
              autoMergeRequest { enabledAt }
              timelineItems(last: 1, itemTypes: [ADDED_TO_MERGE_QUEUE_EVENT, REMOVED_FROM_MERGE_QUEUE_EVENT]) {
                nodes { __typename ... on RemovedFromMergeQueueEvent { reason } }
              }
            }
          }
        }' -q '.data.repository.pullRequest | [.state, .isCrossRepository, .baseRefName, .headRefName, .headRefOid,
            .mergeable, (.mergeQueueEntry.state // "-"), (.autoMergeRequest != null),
            (.timelineItems.nodes[0] | if . == null or .__typename == "AddedToMergeQueueEvent" then "-" else (.reason // "unknown") end), .id] | @tsv' 2>>"$LOG") ||
        return 1
    IFS=$'\t' read -r state fork base branch oid mergeable queue auto last id <<<"$info"
}

# Dropped by the queue, not taken out by hand. Only the queue's own reasons
# count: a reason not known here must not undo a person's removal.
queue_dropped() { # queue_dropped <removal reason>
    case ${1,,} in
        *fail* | *conflict* | *timeout* | *timed_out*) return 0 ;;
    esac
    return 1
}

check_pr() {
    local state fork base branch oid mergeable queue auto last id broken
    read_pr "$1" || { report SKIPPED "(could not read the pull request, see $LOG)"; return; }
    [[ $state == OPEN ]] || { report "$state"; return; }
    [[ $queue == - ]] || { report QUEUED "(${queue,,})"; return; }
    broken=$(broken_workflows "$oid") || { report SKIPPED "(could not read its checks, see $LOG)"; return; }
    if [[ -n $broken ]]; then report WORKFLOW-BROKEN "$broken"
    elif [[ $auto == true ]]; then report WAITING "(auto-merge on)"
    elif queue_dropped "$last"; then report DROPPED "(${last,,})"
    else report WAITING "(not queued, auto-merge off)"
    fi
}

# Takes QUEUE_PR out of the merge queue just before the push that refreshes it:
# a merge or a regeneration that fails leaves it where it was. Sets DEQUEUED when
# it did; non-zero with MERGE_WHAT when the push must not happen, as when a person
# took it out while its tables were rebuilt.
leave_queue() {
    [[ $DRY_RUN == 0 ]] || { say "dry run: not taken out of the merge queue"; return 0; }
    local state fork base branch oid mergeable queue auto last id
    read_pr "$QUEUE_PR" || { MERGE_WHAT="could not read the pull request, see $LOG"; return 1; }
    [[ $state == OPEN && $oid == "$QUEUE_OID" ]] ||
        { MERGE_WHAT="could not refresh: the pull request changed while its tables were rebuilt"; return 1; }
    if [[ $queue == - ]]; then
        # Removed meanwhile. By the queue: still wanted there. By hand: not undone.
        queue_dropped "$last" && return 0
        MERGE_WHAT="could not refresh: it was taken out of the merge queue by hand"
        return 1
    fi
    [[ $queue == UNMERGEABLE ]] || { MERGE_WHAT="could not refresh: the queue entry is ${queue,,} now"; return 1; }
    # shellcheck disable=SC2016  # $id is a GraphQL variable, not a shell one
    gh api graphql -f id="$id" -f query='
        mutation($id: ID!) { dequeuePullRequest(input: {id: $id}) { mergeQueueEntry { state } } }' \
        </dev/null >>"$LOG" 2>&1 ||
        { MERGE_WHAT="could not take it out of the merge queue, see $LOG"; return 1; }
    DEQUEUED=1
}

# refresh_unmergeable <PR> — a queue entry in state UNMERGEABLE (#5831). A trial
# merge with main says why. Uses refresh_pr's branch and oid.
refresh_unmergeable() {
    local pr=$1 main head conflicted status=0 path outside='' note
    fetch_tips "$branch" || { report SKIPPED "($MERGE_WHAT)"; return; }
    if legacy_catalog_owner_changed "$main" "$head"; then
        report NEEDS-AGENT "$LEGACY_OWNER_MESSAGE"
        return
    fi
    conflicted=$(text_conflicts "$head" "$main") || status=$?
    ((status != 0)) || { report QUEUED "(unmergeable, no conflict with main)"; return; }
    ((status == 1)) || { report SKIPPED "(could not trial-merge main, see $LOG)"; return; }
    load_tables || { report NEEDS-AGENT "$TABLES_PROBLEM"; return; }
    while IFS= read -r path; do
        classify_path "$path"
        [[ $KIND != source ]] || outside+=" $path"
    done <<<"$conflicted"
    [[ -z $outside ]] || { report NEEDS-AGENT "conflicts with main outside the generated tables:$outside"; return; }

    QUEUE_PR=$pr QUEUE_OID=$oid DEQUEUED=0 BEFORE_PUSH=leave_queue
    merge_main "$branch" "$REGEN"
    BEFORE_PUSH=''
    case $MERGE in
        refreshed | regenerated)
            # It was in the queue, so it is wanted there again.
            note="($(enqueue "$pr"))"
            [[ $DRY_RUN == 0 ]] || note+="(dry run: still queued, nothing pushed)"
            [[ -z $MERGE_FILES ]] || note+="(rewrote $(some_files "$MERGE_FILES"))"
            report "${MERGE^^}" "$note"
            ;;
        conflict) report NEEDS-AGENT "$MERGE_WHAT" ;;  # before the push: still queued
        *)
            # Out of the queue with nothing pushed: nothing else would pick it up.
            if [[ $DEQUEUED == 1 ]]; then
                report NEEDS-AGENT "taken out of the merge queue, then: $MERGE_WHAT"
            else
                report SKIPPED "(${MERGE_WHAT:-could not refresh: the branch moved})"
            fi
            ;;
    esac
}

refresh_pr() {
    local pr=$1 state fork base branch oid mergeable queue auto last id broken
    read_pr "$pr" || { report SKIPPED "(could not read the pull request, see $LOG)"; return; }

    [[ $state == OPEN ]] || { report SKIPPED "(${state,,})"; return; }
    [[ $fork == false ]] || { report SKIPPED "(from a fork)"; return; }
    [[ $base == main ]] || { report SKIPPED "(base is $base, not main)"; return; }
    ! protected_branch "$branch" || { report SKIPPED "($branch is never pushed to)"; return; }
    [[ $queue != UNMERGEABLE ]] || { refresh_unmergeable "$pr"; return; }
    [[ $queue == - ]] || { report SKIPPED "(in the merge queue)"; return; }

    # No merge, re-run or enqueue can make a broken workflow file report. If
    # GitHub cannot be read here, carry on as before.
    broken=$(broken_workflows "$oid") || broken=''
    [[ -z $broken ]] || { report WORKFLOW-BROKEN "$broken"; return; }

    local dropped=0 wanted=0
    ! queue_dropped "$last" || dropped=1
    [[ $auto == false && $dropped == 0 ]] || wanted=1

    head_checks "$oid"
    local note=''
    if [[ $CHECKS == flaky && $RERUN_FLAKY == 1 && $mergeable != CONFLICTING ]]; then
        local run
        for run in "${RERUN_IDS[@]}"; do
            [[ $DRY_RUN == 1 ]] || gh run rerun "$run" --failed -R "$SLUG" </dev/null >>"$LOG" 2>&1 ||
                { report SKIPPED "(could not re-run $run, see $LOG)"; return; }
        done
        [[ $wanted == 0 ]] || note="; $(enqueue "$pr")"
        report RERAN "($CHECKS_WHAT$note)"
        return
    fi

    # A failure on generated tables alone is the script's to fix (#5085).
    local mode=$REGEN
    load_tables || { report NEEDS-AGENT "$TABLES_PROBLEM"; return; }
    if [[ $CHECKS == real && $mode != off ]] && only_drift "$CHECKS_WHAT"; then
        mode=force
    fi

    # Failed for real although it already merged main: merging again fixes nothing.
    if [[ $CHECKS == real && $mergeable != CONFLICTING && $mode != force ]] && head_merges_main "$branch"; then
        report NEEDS-AGENT "failed: $CHECKS_WHAT"
        return
    fi

    merge_main "$branch" "$mode"
    case $MERGE in
        conflict) report NEEDS-AGENT "$MERGE_WHAT" ;;
        failed) report SKIPPED "($MERGE_WHAT)" ;;
        refreshed | regenerated)
            [[ $wanted == 0 ]] || note="($(enqueue "$pr"))"
            [[ $DRY_RUN == 0 ]] || note+="(dry run: nothing pushed)"
            [[ -z $MERGE_FILES ]] || note+="(rewrote $(some_files "$MERGE_FILES"))"
            report "${MERGE^^}" "$note"
            ;;
        current)
            case $CHECKS in
                real) report NEEDS-AGENT "failed: $CHECKS_WHAT" ;;
                flaky) report SKIPPED "(known flaky failure: $CHECKS_WHAT; run with --rerun-flaky)" ;;
                cancelled) report SKIPPED "(up to date; its CI run was cancelled)" ;;
                *)
                    local verdict=''
                    [[ $dropped == 0 || $CHECKS == pending ]] ||
                        verdict=$(queue_failure "$pr" "$(git -C "$ROOT" log -1 --format=%ct "refs/pr-refresh/$$")")
                    if [[ $verdict == real* ]]; then
                        report NEEDS-AGENT "failed in the merge queue: ${verdict#real }"
                    elif [[ $verdict == flaky* ]]; then
                        report RERAN "(merge queue: ${verdict#flaky }; $(enqueue "$pr"))"
                    elif [[ $verdict == cancelled ]]; then
                        report SKIPPED "(merge queue CI was cancelled)"
                    elif [[ $verdict == drift* ]]; then
                        # Only generated-table guards failed in the queue run: rebuild
                        # every table from the tree (main's side is merged in when it
                        # moved) and enqueue again.
                        merge_main "$branch" force
                        case $MERGE in
                            refreshed | regenerated)
                                note="($(enqueue "$pr"))"
                                [[ $DRY_RUN == 0 ]] || note+="(dry run: nothing pushed)"
                                [[ -z $MERGE_FILES ]] || note+="(rewrote $(some_files "$MERGE_FILES"))"
                                report REGENERATED "$note"
                                ;;
                            current) report RERAN "(merge queue: generated tables ${verdict#drift }; nothing to rewrite, so the neighbours in the queue drifted them; $(enqueue "$pr"))" ;;
                            conflict) report NEEDS-AGENT "${MERGE_WHAT:-regenerating the tables failed after the merge queue run failed on them}" ;;
                            *) report SKIPPED "(${MERGE_WHAT:-could not regenerate the tables})" ;;
                        esac
                    else
                        [[ $wanted == 0 ]] || note="; $(enqueue "$pr")"
                        # With --regenerate the tables were rebuilt from the tree and
                        # matched: say so rather than a bare "up to date".
                        [[ $mode != force ]] || note="; tables regenerated from the tree, nothing to rewrite$note"
                        report SKIPPED "(up to date with main$note)"
                    fi
                    ;;
            esac
            ;;
    esac
}

# ---- main ----------------------------------------------------------------------

usage() {
    sed -n '2,/^# Tests:/p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//' >&2
    exit 2
}

main() {
    RERUN_FLAKY=0 DRY_RUN=0 REGEN=on BEFORE_PUSH='' PUSH_EXPECT='' GUARD_DIR='' JOB_PENDING=''
    FETCH_REF=refs/pr-refresh/$$ TRANSPORT_FAILED=0 EVEN_IF_CLEAN=0
    JOBS_DIR=${PR_REFRESH_JOBS:-${TMPDIR:-/tmp}/pr-refresh-jobs}
    local by_branch=0 check_only=0 rows_only=0 merge_only=0 prepare=0 publish=0 discard=0 jobs_dir_set=0 targets=() argument i
    while (($#)); do
        argument=$1
        shift
        case $argument in
            --rerun-flaky) RERUN_FLAKY=1 ;;
            --dry-run) DRY_RUN=1 ;;
            --branch) by_branch=1 ;;
            --check-only) check_only=1 ;;
            --regenerate) REGEN=force ;;
            --no-regenerate) REGEN=off ;;
            --rows-only) rows_only=1 ;;
            --merge-only) merge_only=1 ;;
            --even-if-clean) EVEN_IF_CLEAN=1 ;;
            --prepare) prepare=1 ;;
            --publish) publish=1 ;;
            --discard) discard=1 ;;
            --jobs-dir) (($#)) && [[ -n $1 ]] || usage; JOBS_DIR=$1; jobs_dir_set=1; shift ;;
            -*) usage ;;
            *) targets+=("$argument") ;;
        esac
    done
    ((${#targets[@]})) || usage
    ((by_branch + check_only + rows_only + merge_only + prepare + publish + discard <= 1)) || usage
    local jobs=$((prepare + publish + discard))
    ((jobs || !jobs_dir_set)) || usage
    (( !jobs && !merge_only || !RERUN_FLAKY )) || usage
    (( !merge_only )) || [[ $REGEN != force ]] || usage
    ((merge_only || !EVEN_IF_CLEAN)) || usage
    if ((jobs)); then
        JOB_PUSH_URL=''
        # A job's arguments are used as given. Only prepare chooses regeneration scope.
        [[ $DRY_RUN == 0 && ( $REGEN == on || $prepare == 1 && $REGEN == off ) ]] || usage
        ((${#targets[@]} == (prepare * 5 + publish * 4 + discard) || publish && ${#targets[@]} == 5)) || usage
    else
        for i in "${!targets[@]}"; do targets[i]=${targets[i]#\#}; done
    fi

    ROOT=$(git -C "$(dirname "${BASH_SOURCE[0]}")" rev-parse --show-toplevel) || exit 2
    URL=$(git -C "$ROOT" remote get-url origin) || exit 2
    URL=${URL/#git@github.com:/https://github.com/}
    URL=${URL/#ssh:\/\/git@github.com\//https://github.com/}
    SLUG=${URL#*github.com/}
    SLUG=${SLUG%.git}
    PYTHON=$(command -v python || command -v python3) || { echo "pr-refresh: python is not on PATH" >&2; exit 2; }

    # Check out and commit with LF, as CI does (some generators write CRLF).
    local n=${GIT_CONFIG_COUNT:-0}
    export "GIT_CONFIG_KEY_$n=core.autocrlf" "GIT_CONFIG_VALUE_$n=input"
    export "GIT_CONFIG_KEY_$((n + 1))=core.longpaths" "GIT_CONFIG_VALUE_$((n + 1))=true"
    export GIT_CONFIG_COUNT=$((n + 2))
    export DOTNET_CLI_UI_LANGUAGE=en UseSharedCompilation=false MSBUILDDISABLENODEREUSE=1
    # A switch left in the caller's shell would make a guard write, not check.
    local left
    for left in $(compgen -e | grep -E '^MAJIK_(UPDATE|REGEN)_'); do unset "$left"; done
    unset MAJIK_CATALOG_OUT MAJIK_CATALOG_EVIDENCE MAJIK_RULES_MAP_EVIDENCE MAJIK_RULES_MAP_INVENTORY

    local logs=${TMPDIR:-/tmp}/pr-refresh-logs
    mkdir -p "$logs"
    WORK=''
    trap cleanup EXIT
    trap 'exit 130' INT TERM

    if ((jobs)); then
        LOG=$logs/job-${targets[0]//[^A-Za-z0-9._-]/_}-$(date +%Y%m%d-%H%M%S)-$$.log
        : >"$LOG"
        if ((prepare || publish)) && ! verify_job_origin; then
            ID=${targets[1]}
            report SKIPPED "(origin does not match the repository of the pull request)"
            exit 1
        fi
        [[ -z $JOB_PUSH_URL ]] || URL=origin
        if ((prepare)); then prepare_job "${targets[@]}"
        elif ((publish)); then publish_job "${targets[@]}"
        else discard_job "${targets[0]}"
        fi
        exit $FAILED_ANY
    fi

    for ID in "${targets[@]}"; do
        LOG=$logs/${ID//\//-}-$(date +%Y%m%d-%H%M%S).log
        : >"$LOG"
        if [[ $rows_only == 1 ]]; then
            refresh_rows "$ID"
        elif [[ $by_branch == 1 ]]; then
            refresh_branch "$ID"
        elif [[ $merge_only == 1 ]]; then
            if [[ $ID =~ ^[0-9]+$ ]]; then refresh_merge_only "$ID"; else report SKIPPED "(not a pull request number)"; fi
        elif [[ ! $ID =~ ^[0-9]+$ ]]; then
            report SKIPPED "(not a pull request number)"
        elif [[ $check_only == 1 ]]; then
            check_pr "$ID"
        else
            refresh_pr "$ID"
        fi
        remove_worktree
        (( !merge_only || !TRANSPORT_FAILED )) || break
    done
    ((BROKEN_ANY == 0)) || exit 3
    exit $FAILED_ANY
}

# Sourced (to try one function), it only defines.
[[ ${BASH_SOURCE[0]} != "$0" ]] || main "$@"
