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
# A change under the engine, the Api tests or the test support also runs the one guard
# that asks for or refuses [OwnCardRows] (WholeCardGuardTests.
# NoNewPerCardTableOfLinesAFamilyReads): its failure says which class needs which.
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

# Which test classes are per-card tables follows from the card records and the families
# as much as from the test classes themselves.
tables=Majik.Core.Api.Tests/Majik.Core.Api.Tests.csproj
tables_changed=
if [[ -f $tables ]] && grep -qE '^(Majik\.Core|Majik\.Core\.Api\.Tests|Majik\.TestSupport)/' <<<"$changed"; then
    tables_changed=yes
fi

if [[ -n $whole ]]; then
    solution=(*.sln)
    echo "full-check: analyzers, props or solution changed: ${solution[0]} with analyzers"
    "${build[@]}" "${solution[0]}" --no-incremental -p:MajikFullBuild=true
elif ((${#projects[@]} == 0)) && [[ -z $tables_changed ]]; then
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
if [[ -n $tables_changed ]]; then
    echo "full-check: per-card tables ([OwnCardRows])"
    "${build[@]}" "$tables"
    # The test slots are Windows only: elsewhere the wrapper runs a build as it is,
    # and a test run not at all.
    run=(env)
    [[ $OSTYPE != msys* && $OSTYPE != cygwin* ]] || run=("$slot" --)
    # A filter that matches nothing (a renamed guard) must fail, not pass.
    "${run[@]}" dotnet test "$tables" --no-build --nologo \
        --filter "FullyQualifiedName~WholeCardGuardTests.NoNewPerCardTableOfLinesAFamilyReads" \
        -- RunConfiguration.TreatNoTestsAsError=true
fi
echo "full-check: passed"
