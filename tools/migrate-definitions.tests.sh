#!/usr/bin/env bash
# Exercise the streamed helper in repositories that never had the helper on the branch.
set -euo pipefail
[[ ! ${GIT_DIR+x} && ! ${GIT_WORK_TREE+x} && ! ${GIT_INDEX_FILE+x} && ! ${GIT_COMMON_DIR+x} ]]
here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
scratch=$(mktemp -d)
trap 'rm -rf "$scratch"' EXIT
export GIT_CONFIG_GLOBAL=/dev/null GIT_CONFIG_NOSYSTEM=1
export GIT_AUTHOR_NAME=Tester GIT_AUTHOR_EMAIL=tester@example.invalid
export GIT_COMMITTER_NAME=Tester GIT_COMMITTER_EMAIL=tester@example.invalid
mkdir "$scratch/with a blank"
cd "$scratch/with a blank"
git init -q -b before
folder=Majik.Core/CardData/Defined/Generated
output=Majik.Core/CardText/DefinitionOutput.cs
mkdir -p "$folder" "${output%/*}" tools scripts bin
code() { printf '[CardName("%s")]\n// %s\n' "$2" "${3:-}" >"$folder/$1.cs"; }
data() {
    printf '{"version":1,"classKey":"%s","name":"%s","definition":{"faces":[{"printed":{}}]}}\n' "$1" "${2//\"/\\\"}" >"$folder/$1.def.json"
}
export -f code data
export folder
form() { printf 'internal const DefinitionForm ActiveForm = DefinitionForm.%s;\n' "$1" >"$output"; }
commit() { git add -A; git commit -qm "$1"; }
code Edit 'A Card to Edit'
code Drop 'A Card to Drop'
code Rename 'A Card to Rename'
code Relocate 'A Card with a New Class'
code Clash 'A Card in Conflict'
printf 'original\n' >handwritten.cs
form CSharp
commit before

git switch -qc branch before
code Edit 'A Card to Edit' branch
code New 'Front // Back'
rm "$folder/Drop.cs" "$folder/Rename.cs"
code Renamed 'The Renamed Card'
git mv "$folder/Relocate.cs" "$folder/Relocated.cs"
printf 'branch\n' >handwritten.cs
commit branch

git switch -qc switch before
rm "$folder"/*.cs
data Edit 'A Card to Edit'
data Drop 'A Card to Drop'
data Rename 'A Card to Rename'
data Relocate 'A Card with a New Class'
data Clash 'A Card in Conflict'
data Main 'Main-only Card'
form Data
printf 'main\n' >handwritten.cs
cp "$here/migrate-definitions.sh" tools/
cp "$here/../scripts/"{migrate-definitions,card_definitions,merge-rows}.py scripts/
printf '# format: 1\n' >scripts/generated-tables.tsv
printf '#!/usr/bin/env bash\nexit 0\n' >tools/test-slot.sh
printf '#!/usr/bin/env bash\nprintf "%%s\\n" "$*" >>.git/gates\n' >tools/release-cohort.sh
cp tools/release-cohort.sh tools/card-guards.sh
chmod +x tools/*.sh
commit switch

cat >.git/dotnet <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
[ "$1" = run ]
printf '%s\n' "$*" >>.git/gates
while (($#)); do
    case $1 in
        --card)
            case $2 in
                'A Card to Edit') data Edit "$2" ;;
                'Front // Back')
                    if [[ ${OMIT_NEW_CARD:-0} == 0 ]]; then data New "$2"; fi
                    if [[ ${FAIL_AFTER_NEW_CARD:-0} == 1 ]]; then exit 9; fi ;;
                'The Renamed Card') data Renamed "$2" ;;
                'A Card with a New Class')
                    data Relocated "$2"
                    rm -f "$folder/Relocate.def.json" ;;
                "Bat'leth" | "Bat'leth Clash") data "${2//[^A-Za-z]/}" "$2" ;;
                'Déjà Vu, "Sleeping Dragon"') data DejaVu "$2" ;;
                'A Card of Many '*) data "Many${2##* }" "$2" ;;
                'A Card in Conflict') data Clash "$2" ;;
                'A Card on the Data Branch') code BranchCard "$2" ;;
                *) exit 8 ;;
            esac
            shift ;;
    esac
    shift
done
EOF
mkdir .git/bin
mv .git/dotnet .git/bin/
chmod +x .git/bin/dotnet
export PATH="$PWD/.git/bin:$PATH"
runit() { git show switch:tools/migrate-definitions.sh | bash -s -- "$@"; }

git switch -q branch
head=$(git rev-parse HEAD)
touch dirty
if runit switch; then echo 'accepted an untracked file' >&2; exit 1; fi
rm dirty
if runit switch >.git/log 2>&1; then echo 'accepted a source conflict' >&2; exit 1; fi
grep -q handwritten.cs .git/log
grep -q '^rename: A Card with a New Class' .git/log
runit --abort
test "$(git rev-parse HEAD)" = "$head"
test -z "$(git status --porcelain)"
if runit switch; then echo 'accepted a source conflict' >&2; exit 1; fi
git checkout --ours handwritten.cs
git add handwritten.cs
if FAIL_AFTER_NEW_CARD=1 runit --continue; then echo 'accepted a failed generator' >&2; exit 1; fi
test -f "$folder/New.def.json"
runit --abort
test -z "$(git status --porcelain)"
if runit switch; then echo 'accepted a source conflict' >&2; exit 1; fi
git checkout --ours handwritten.cs
git add handwritten.cs
# A writer that is killed stages nothing: one new file, and one that Git's own abort will not overwrite.
if FAIL_AFTER_NEW_CARD=1 runit --continue; then echo 'accepted a failed generator' >&2; exit 1; fi
git restore --staged "$folder/New.def.json"
echo half >>"$folder/Main.def.json"
runit --abort
test "$(git rev-parse HEAD)" = "$head"
test -z "$(git status --porcelain)"
# Killed while Git was writing the merge: Git knows of no merge yet, and the message names both commands.
if runit switch; then echo 'accepted a source conflict' >&2; exit 1; fi
rm .git/MERGE_HEAD
git rm -rq --cached "$folder"
if runit --abort >.git/log 2>&1; then echo 'aborted without a merge' >&2; exit 1; fi
grep -q "git reset --hard $head and then git clean -fd:" .git/log
git reset -q --hard "$head"
git clean -fdq
test -z "$(git status --porcelain)"
if runit switch; then echo 'accepted a source conflict' >&2; exit 1; fi
git checkout --ours handwritten.cs
git add handwritten.cs
if OMIT_NEW_CARD=1 runit --continue >.git/log 2>&1; then echo 'accepted a missing card' >&2; exit 1; fi
grep -q 'missing: Front // Back' .git/log
runit --continue
test "$(git rev-parse HEAD)" = "$head"
test -f "$folder/New.def.json" -a -f "$folder/Renamed.def.json" -a -f "$folder/Main.def.json"
test ! -e "$folder/Drop.def.json" -a ! -e "$folder/Rename.def.json"
test -f "$folder/Relocated.def.json" -a ! -e "$folder/Relocate.def.json"
test -z "$(git ls-files -- "$folder/*.cs")"
grep -q -- '--existing --check' .git/gates
python=${PYTHON:-$(command -v python || command -v python3)}
"$python" -EB -c '
import pathlib, runpy, sys
script = pathlib.Path(sys.argv[1])
sys.path.insert(0, str(script.parent))
changed_paths = runpy.run_path(str(script))["changed_paths"]
paths, base = changed_paths(".", "switch")
assert base == sys.argv[2], base
assert any(path.endswith("/New.def.json") for path in paths), paths
assert not any(path.endswith("/Main.def.json") or path.endswith(".cs") and "/Generated/" in path for path in paths), paths
' "$here/../scripts/covering-tests.py" "$(git rev-parse switch)"
tree=$(git write-tree)
runit switch
test "$tree" = "$(git write-tree)"
runit --abort
test -z "$(git status --porcelain)"

git switch -qc changed-main before
code Clash 'A Card in Conflict' main
commit 'main edited Clash before cutover'
git read-tree --reset -u switch
git commit -qm 'switch after editing Clash'
git switch -qc changed-branch before
code Clash 'A Card in Conflict' branch
commit 'branch edited Clash differently'
if runit changed-main >.git/log 2>&1; then echo 'accepted divergent card edits' >&2; exit 1; fi
grep -q 'A Card in Conflict' .git/log
test -z "$(git status --porcelain)"

# <verdict> <what the branch does to Clash> <what main does before the switch> <and after it>
both_sides() {
    local verdict=$1 branch=$2 main=$3 after=$4 status=0
    git switch -qC sides-main before
    eval "$main"
    git add -A && git commit -q --allow-empty -m 'main before the switch'
    local there=1
    [[ -f $folder/Clash.cs ]] || there=0
    git read-tree --reset -u switch
    ((there)) || git rm -qf "$folder/Clash.def.json"
    git checkout before -- handwritten.cs
    git commit -qm switch
    eval "$after"
    git add -A && git commit -q --allow-empty -m 'main after the switch'
    git switch -qC sides-branch before
    eval "$branch"
    git add -A && git commit -qm branch
    runit sides-main >.git/log 2>&1 || status=$?
    if [[ $verdict == refused ]]; then
        ((status)) && grep -q 'differently: A Card in Conflict. Nothing was merged' .git/log && [[ -z $(git status --porcelain) ]]
    else
        ((status == 0)) || return
        [[ $verdict == kept && -f $folder/Clash.def.json || $verdict == gone && ! -e $folder/Clash.def.json ]] || return
        runit --abort >/dev/null 2>&1
    fi || { echo "both sides changed a card ($*): expected $verdict" >&2; tail -n 5 .git/log >&2; exit 1; }
}
edit="code Clash 'A Card in Conflict' alike" other="code Clash 'A Card in Conflict' other" drop="rm $folder/Clash.cs"
both_sides kept "$edit" "$edit" :
both_sides refused "$edit" "$other" :
both_sides refused "$drop" "$edit" :
both_sides refused "$edit" "$drop" :
both_sides gone "$drop" "$drop" :
both_sides refused "$edit" : "echo >>$folder/Clash.def.json"
both_sides refused "$edit" : "rm $folder/Clash.def.json"
both_sides gone "$drop" : "rm $folder/Clash.def.json"

git switch -qc only-docs before
echo docs >doc.md
commit docs
git switch -qc clean-switch switch
git checkout before -- handwritten.cs
commit 'keep handwritten source at base for this fixture'
git switch -q only-docs
runit clean-switch
test -f "$folder/Main.def.json"
git commit -qm converted
runit clean-switch

# More files and names than a Windows command line takes, and names a Windows Bash reads as quotes.
git switch -qc many before
code Batleth "Bat'leth"
code BatlethClash "Bat'leth Clash"
code DejaVu 'Déjà Vu, \"Sleeping Dragon\"'
for ((i = 0; i < 2100; i++)); do code "Many$i" "A Card of Many $i"; done
commit many
runit clean-switch >.git/log 2>&1 || { tail -n 5 .git/log >&2; exit 1; }
grep -q "2103 cards are too many" .git/log
test "$(git ls-files -- "$folder/*.cs" | wc -l)" -eq 0
test "$(git ls-files -- "$folder/Many*.def.json" | wc -l)" -eq 2100
test -f "$folder/Batleth.def.json" -a -f "$folder/BatlethClash.def.json" -a -f "$folder/DejaVu.def.json"
runit --abort
test -z "$(git status --porcelain)"

# Merged with the switch by hand: the definitions left over are named, never called "nothing to do".
git merge -q --no-edit clean-switch
if runit clean-switch >.git/log 2>&1; then echo 'accepted leftover C# definitions' >&2; exit 1; fi
grep -q "merged with the format change by hand.*$folder/Batleth.cs" .git/log

git switch -qc rollback switch
data Intervening 'A Card Added Before Rollback'
commit 'add a card while data is active'
git revert -n switch
git checkout switch -- tools scripts
rm "$folder/Intervening.def.json"
code Intervening 'A Card Added Before Rollback'
commit 'restore C# and carry the intervening card over'
git switch -qc data-branch switch
data BranchCard 'A Card on the Data Branch'
commit 'add a card on a branch that already uses data'
runit rollback
test -f "$folder/Intervening.cs" -a -f "$folder/BranchCard.cs" -a ! -e "$folder/BranchCard.def.json"
git commit -qm restored
runit rollback
echo 'migrate-definitions fixtures passed'
