#!/usr/bin/env bash
# Run from a clean branch. Also works when streamed from the merge target.
set -euo pipefail
die() { echo "migrate-definitions: $*" >&2; exit 2; }
[[ ! ${GIT_DIR+x} && ! ${GIT_WORK_TREE+x} && ! ${GIT_INDEX_FILE+x} && ! ${GIT_COMMON_DIR+x} ]] ||
    die 'run in the worktree with Git repository overrides unset'
[[ $# == 1 ]] || die 'usage: migrate-definitions.sh <target> | --continue | --abort'
cd "$(git rev-parse --show-toplevel)"
target=$1
case $1 in
    --continue | --abort)
        state=$(git rev-parse --git-path migrate-definitions/target)
        [[ -f $state ]] || die 'there is no migration in this worktree'
        read -r target <"$state"
        ;;
    -*) die "unknown option $1" ;;
esac
target=$(git rev-parse --verify --end-of-options "$target^{commit}")
temp=$(mktemp -d)
trap 'rm -f -- "$temp/migrate-definitions.py" "$temp/card_definitions.py"; rmdir -- "$temp"' EXIT
for module in migrate-definitions card_definitions; do
    git show "$target:scripts/$module.py" >"$temp/$module.py"
done
for python in python python3; do
    if "$python" -E -c 'import sys; sys.exit(sys.version_info < (3, 10))' >/dev/null 2>&1; then
        bash_path=$(cygpath -am "$BASH" 2>/dev/null || printf '%s' "$BASH")
        "$python" -EB "$temp/migrate-definitions.py" "$target" "$1" "$bash_path"
        exit
    fi
done
die 'Python 3.10 or newer is required on PATH'
