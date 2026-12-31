#!/usr/bin/env bash
# Git Bash front end for test-slot.ps1; see that file.
#   tools/test-slot.sh [-Slots N] [-Timeout <n>[s|m|h]] -- dotnet test <args>
#   tools/test-slot.sh --light [-Timeout ...] -- tools/<name>.tests.sh
# --light is for a run that starts no testhost: its own class of slots (#6286).
# "dotnet build" (publish, pack, msbuild) takes a build slot by itself:
#   tools/test-slot.sh -- dotnet build <project>
# In GitHub Actions and off Windows a build runs directly.
# A mutation loop calls this once for each mutant, never once around the loop.
# A Core or Api test run without --filter is refused unless the whole run is
# deliberate: tools/test-slot.sh --full "<reason>" -- dotnet test ...
# The same flag allows a filtered run above the measured case limit.
# On Windows the PowerShell wrapper also rejects an empty test run by default.
#
#   tools/test-slot.sh [-Slots N] [-Timeout ...] --guards [--no-build] [--project <Name>]... [--shard <name>[,<name>...]] [dotnet args, e.g. -c Release]
# CI runs it on every pull request head and merge queue entry (ci.yml, the
# bot-server-gate guards leg; Majik-Gaming/majik.project#203, owner,
# 2026-12-14), so it is not needed before a push; run it to diagnose that leg.
# It checks the generated-table merge driver,
# builds the solution, then runs the guard and
# inventory classes ([Trait("Category", "Guard")]; Majik.TestSupport/GuardClasses.cs
# says which those are) of each test project in turn. The run waits for a slot
# once and holds that one slot for every project (#5245), so it never queues
# again between projects; the build is outside the slot, in a build slot. The whole sweep may
# hold it for 60 minutes (#5795; -Timeout changes that). In a GitHub Actions
# job on Linux there is no slot: the runner is its own machine and the slot
# wrapper uses Windows slots, so the same projects and filter run directly, and so
# does a --light command after the direct test-command check. An explicit
# `dotnet test --no-build` also runs directly off Windows.
#
# --project <Name> (repeatable) limits the sweep to those test projects.
# --shard <name>, with --project, runs one shard of each of them, or several
# together with commas between (each must be
# one scripts/ci-shards.json names for it; the filter is Category=Guard and
# the shard's namespaces, from scripts/ci-shard.py). CI runs the guards as several legs this way, so that no
# leg nears its time limit (#6058); scripts/ci-shard.py --self-test fails when a
# project or shard is in no leg of .github/workflows/ci.yml. With neither
# option the sweep is every project whole, as before.
set -euo pipefail

dir=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)

guards=
light=
for argument in "$@"; do
    [[ $argument == -- ]] && break
    # --guards-held is this script calling itself inside the slot (below).
    [[ $argument == --guards || $argument == --guards-held ]] && guards=$argument
    [[ ${argument,,} == --light || ${argument,,} == -light ]] && light=1
done
if [[ $guards && $light ]]; then
    echo "test-slot: --guards runs dotnet test, so it cannot be --light" >&2
    exit 2
fi

# Whether the command after the wrapper's options is a .NET build.
is_build() {
    while (($#)); do
        case ${1,,} in
            --light | -light | -slots:* | -timeout:* | -full:* | --full:*) shift ;;
            -slots | -timeout | -full | --full) shift; (($#)) && shift ;;
            --) shift; break ;;
            *) break ;;
        esac
    done
    local program=${1-}
    program=${program##*[/\\]}
    program=${program,,}
    [[ ${program%.exe} == dotnet ]] || return 1
    shift
    local argument verb=
    for argument in "$@"; do
        # A test target makes it a test run, which needs a test slot.
        [[ ! ${argument,,} =~ ^(-|--|/)(t|target):(.*[;,])?(test|vstest)([;,]|$) ]] || return 1
        [[ $verb || $argument == -* ]] || verb=${argument,,}
    done
    [[ $verb == build || $verb == publish || $verb == pack || $verb == msbuild ]]
}

# CI runners and non-Windows machines have no build slots: the build runs as is.
direct=
[[ ! $guards ]] && is_build "$@" &&
    [[ ${GITHUB_ACTIONS-} == true || ($OSTYPE != msys* && $OSTYPE != cygwin*) ]] && direct=1

unslotted=
[[ ($guards || $light) && ${GITHUB_ACTIONS-} == true && $OSTYPE == linux* ]] && unslotted=1
direct_test=
[[ ! $guards && ! $light && $OSTYPE != msys* && $OSTYPE != cygwin* ]] && direct_test=1
if [[ $direct || ($unslotted && $light) || $direct_test ]]; then
    # The wrapper's own options go; what is left is the command.
    original=("$@")
    while (($#)); do
        case ${1,,} in
            --light | -light | -slots:* | -timeout:* | -full:* | --full:*) shift ;;
            -slots | -timeout | -full | --full) if (($# < 2)); then break; fi; shift 2 ;;
            --) shift; break ;;
            *) break ;;
        esac
    done
    [[ ! $direct ]] || exec "$@"
    if [[ $direct_test ]]; then
        if [[ ${1-} == dotnet && ${2-} == test ]]; then
            for argument in "${@:3}"; do
                [[ $argument != -- ]] || break
                [[ $argument != --no-build ]] || exec "$@"
            done
        fi
        set -- "${original[@]}"
    fi
fi
if [[ $unslotted && $light ]]; then
    if (($# == 0)) || [[ $1 == -* ]]; then
        echo 'test-slot: usage: test-slot.sh [--light] -- <command> [arguments]' >&2
        exit 2
    fi
    program=${1##*/}
    program=${program,,}
    program=${program%.exe}
    test_run=
    case $program in
        testhost | testhost.* | vstest.console | xunit.console*) test_run=1 ;;
        dotnet)
            verb=
            test_target='^(-|--|/)(t|target):(.*[;,])?(test|vstest)([;,]|$)'
            for argument in "${@:2}"; do
                if [[ ${argument,,} =~ (vstest\.console|testhost[[:alnum:]_.]*)\.dll$ || ${argument,,} =~ $test_target ]]; then test_run=1; fi
                if [[ ! $verb && $argument != -* ]]; then verb=${argument,,}; fi
            done
            if [[ $verb == test || $verb == vstest ]]; then test_run=1; fi
            ;;
        bash | sh | env | cmd | pwsh | powershell)
            command_words=${*:2}
            if [[ ${command_words,,} =~ (^|[^[:alnum:]_])dotnet(\.exe)?[\"\']?[[:space:]]+(test|vstest)($|[^[:alnum:]_]) ]]; then test_run=1; fi
            ;;
    esac
    if [[ $test_run ]]; then
        echo 'test-slot: --light is for runs that start no testhost; this one does, so run it without --light' >&2
        exit 2
    fi
    exec "$@"
elif [[ $unslotted ]]; then
    wrapper=(env) # "env -- <command>" just runs the command
else
    # The calling shell as a Windows process id, so the run stops when that shell dies
    # (Git Bash breaks the Windows parent chain). Empty if the caller is not MSYS.
    export MAJIK_TEST_SLOT_CALLER="$(cat "/proc/$PPID/winpid" 2>/dev/null)"
    shell=$(command -v pwsh || command -v powershell) || {
        echo "test-slot: neither pwsh nor powershell is on PATH" >&2
        exit 127
    }
    wrapper=("$shell" -NoProfile -ExecutionPolicy Bypass -File "$(cygpath -w "$dir/test-slot.ps1")")
fi
[[ $guards ]] || exec "${wrapper[@]}" "$@"

# The wrapper's options. A -Timeout of the caller's comes later, so it wins.
options=(-Timeout 60m)
build=1
extra=()
projects=()
shard=
while (($#)); do
    case $1 in
        --guards | --guards-held) ;;
        --no-build) build= ;;
        --project) projects+=("${2:?test-slot: --project needs a test project name}"); shift ;;
        --shard) shard=${2:?test-slot: --shard needs a shard name}; shift ;;
        -Slots | -Timeout) options+=("$1" "${2-}"); shift ;;
        -Slots:* | -Timeout:*) options+=("$1") ;;
        *) extra+=("$1") ;;
    esac
    shift
done

if [[ $shard && ${#projects[@]} -eq 0 ]]; then
    echo "test-slot: --shard needs --project: shards belong to a test project" >&2
    exit 2
fi
# The selection again, for the call inside the slot.
selection=()
for name in ${projects[@]+"${projects[@]}"}; do selection+=(--project "$name"); done
[[ $shard ]] && selection+=(--shard "$shard")

cd "$dir/.."
SECONDS=0
shopt -s nullglob
test_projects=(*.Tests*/*.csproj)
if ((${#projects[@]})); then
    test_projects=()
    for name in "${projects[@]}"; do
        matches=()
        if [[ $name == *.Tests* && $name != */* && $name != .* ]]; then
            matches=("$name"/*.csproj)
        fi
        if ((${#matches[@]} == 0)); then
            echo "test-slot: no test project named '$name'" >&2
            exit 2
        fi
        test_projects+=("${matches[@]}")
    done
fi
if ((${#test_projects[@]} == 0)); then
    echo "test-slot: no test projects found" >&2
    exit 2
fi

python=
for candidate in python python3; do
    if "$candidate" -E -c 'import sys; sys.exit(sys.version_info < (3, 7))' >/dev/null 2>&1; then
        python=$candidate
        break
    fi
done

if [[ $guards == --guards ]]; then
    if [[ -z $python ]]; then
        echo "test-slot: Python 3.7 or newer is required on PATH for the generated-table merge self-test" >&2
        exit 127
    fi
    # Ignore PYTHONOPTIMIZE so the self-test's assertions always run.
    "$python" -E scripts/merge-rows.py --self-test
    if [[ $build ]]; then
        if ((${#projects[@]})); then
            for project in "${test_projects[@]}"; do
                "${wrapper[@]}" -- dotnet build "$project" --nologo -v quiet ${extra[@]+"${extra[@]}"}
            done
        else
            "${wrapper[@]}" -- dotnet build Majik.sln --nologo -v quiet ${extra[@]+"${extra[@]}"}
        fi
        echo "test-slot: built in ${SECONDS}s"
    fi
    # Wait for one slot and run every project inside it: this script again, as
    # the wrapper's command. The wrapper calls below then find the slot held.
    [[ $unslotted ]] || exec "${wrapper[@]}" "${options[@]}" -- "$(cygpath -w "$BASH")" "$(cygpath -w "$dir/test-slot.sh")" \
        --guards-held --no-build ${selection[@]+"${selection[@]}"} ${extra[@]+"${extra[@]}"}
fi

reason=()
[[ $unslotted ]] || reason=(--full "test-slot.sh --guards selection")
failed=()
for project in "${test_projects[@]}"; do
    name=${project%%/*}
    filter=Category=Guard
    if [[ $shard ]]; then
        shard_filter=$("$python" -E scripts/ci-shard.py filter "$name" "$shard")
        filter="Category=Guard&($shard_filter)"
    fi
    started=$SECONDS
    "${wrapper[@]}" "${reason[@]}" -- dotnet test "$project" --no-build --nologo \
        --filter "$filter" ${extra[@]+"${extra[@]}"} && status=0 || status=$?
    # Stopped by Ctrl+C: the wrapper exits 130 itself, so bash would carry on.
    if ((status == 130)); then
        echo "test-slot: guards interrupted in $name" >&2
        exit 130
    fi
    ((status == 0)) || failed+=("$name")
    echo "test-slot: $name guards took $((SECONDS - started))s"
done

if ((${#failed[@]})); then
    echo "test-slot: guards FAILED in ${failed[*]} (${SECONDS}s)"
    exit 1
fi
echo "test-slot: guards passed (${SECONDS}s)"
