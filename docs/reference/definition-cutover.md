# Moving open branches to definition data

The cutover changes the generated files in `Majik.Core/CardData/Defined/Generated/` to one `.def.json` per card. The generator still writes the files. Handwritten definitions and factories continue to compile as C#.

## Landing the switch

The main session runs the day, a builder prepares the switch and a reviewer approves it. The watcher has no pause of its own: what stops it is the label `hold`, put on after an approval.

1. **Before the day.** The switch is a complete draft pull request: the written part (constant, build inputs, guards, documents) and the generated files of that day's `main`, green and reviewed. Other pull requests go on landing. Do step 3 a first time shortly before the stop: the helper takes 20 to 30 minutes for 20 to 30 new cards, most of it for their proofs, and after the stop only the last cards are left.
2. **Stop card landings.** The main session tells the running builders and reviewers, and runs the loop below. It lets what is already queued land. A pull request that touches no generated definition can land at any time.
3. **Bring the switch up to date.** On a new branch from `main`, run the helper with the reviewed switch commit as its target:

   ```bash
   reviewed="<the reviewed head of the pull request>"
   git fetch origin main chore/definitions-are-data &&
   git switch -C carry/definitions --no-track origin/main &&
   git show "$reviewed:tools/migrate-definitions.sh" | bash -s -- "$reviewed"
   ```

   It writes the cards `main` gained since as data and settles the C# files `main` edited.
   GitHub tests a merge with `main` at push time, so run `git commit -s` and `git push origin HEAD:chore/definitions-are-data` from another shell as soon as the helper reports `0 differ` and the generated names match `main` (under four minutes for 67 cards).
   Let the release cohort finish alongside CI and review any proof rows it changes.
   GitHub covers the cases when a local guard reaches its 2,000-case limit with fewer than 2,000 changed definitions (7,597 API cases in the first December 29 carry).
   If something still lands before the approval, do the same once more with the pushed commit as `reviewed`.
4. **Approve.** The reviewer checks that everything outside `Generated/` differs from `main` exactly as reviewed, that the card names are those of `main`, and that `generate-definitions --existing --check` reports no difference. The approval names the new head. The watcher queues it once it is green.
5. **Afterwards** the main session tells the builders to convert their branches. A converted branch needs fresh checks and a new review of its new head. An approval of the old head stays stopped by the label.

The loop for step 2 takes `hold` off and puts it on again, because a hold older than the approval doesn't stop the watcher:

```bash
repo=Majik-Gaming/majik
switch=7392
for pr in $(gh pr list -R $repo --limit 100 --json number --jq '.[].number'); do
    [[ $pr != "$switch" ]] || continue  # it removes the C# files itself
    gh api --paginate "repos/$repo/pulls/$pr/files" --jq '.[].filename' |
        grep '^Majik.Core/CardData/Defined/Generated/.*\.cs$' >/dev/null || continue
    gh pr merge "$pr" -R $repo --disable-auto || true
    gh pr edit "$pr" -R $repo --remove-label hold
    gh pr edit "$pr" -R $repo --add-label hold
    gh pr comment "$pr" -R $repo --body 'The generated card definitions become data. Once the switch is on main, convert this branch as docs/reference/definition-cutover.md on main says, then ask for a new review.'
    sleep 5
done
```

Most open branches still merge cleanly with the switch, so GitHub calls them mergeable and their old checks stay green. `GeneratedDefinitionGuardTests` refuses their C# files in the queue. The watcher speaks up on a conflict only.

## Converting your branch

Don't merge `main` by hand first. From Git Bash in a clean worktree of your branch, after the switch lands, run

```bash
git fetch origin main &&
git show origin/main:tools/migrate-definitions.sh | bash -s -- origin/main
```

The helper pins the target, prints a ref for the original head and lists changed generated cards by name. It merges locally, writes the branch's cards in the target form, checks for missing and unexpected names, then runs the generator check, release cohort and card guards. Review `git diff --cached <printed target>` and `git diff`, stage any remaining proof changes, run `git commit -s`, and push through the branch's normal review process.

When it stops, it says why:

- **A source conflict.** Resolve and stage the named files and run the same streamed script with `--continue` in place of `origin/main`. It uses the same pinned target.
- **Both sides changed a card differently.** Nothing was merged. Put the file of that card back as it is in the commit the message names (remove it if it isn't there), commit, and run the helper again. Then write the card from your change with `generate-definitions --card "<name>"`.
- **The merged generator writes other cards differently,** because your branch changes it. Run `dotnet run --project Majik.Console -- generate-definitions --existing`, review and stage the files, then `--continue`.
- **The release cohort or a card guard fails.** Read what it names, repair and stage it, then `--continue`.

For a branch with more than 2,000 changed cards the helper leaves out the release cohort and the card guards and says so: GitHub runs them on the draft.

`--abort` restores the original branch tree at any point before the commit and discards in-progress merge resolutions. Only when the helper was killed while Git itself was writing the merge is there no merge to abort: `--abort` then prints the two Git commands that put the branch back. The printed ref keeps the original commit accessible after committing too.

## Rolling back after landing

Stop card landings as above and let the queue drain again. Write every card as C# **before** the revert, while `main` still builds. The C# files the revert brings back are those of the day of the switch: after a later change to a builder they don't compile, and then the generator that would rewrite them doesn't run either.

As a script from Git Bash, on a new branch from `main`, with `out` a new empty folder outside the repository:

```bash
set -euo pipefail
folder=Majik.Core/CardData/Defined/Generated
switch="<the commit of the switch on main>"
out="<new folder>"
tools/test-slot.sh -- dotnet build Majik.Console
python - >"$out.cards" <<'PY'
import json, pathlib, sys
for path in sorted(pathlib.Path("Majik.Core/CardData/Defined/Generated").glob("*.def.json")):
    sys.stdout.buffer.write(f"--card\0{json.loads(path.read_bytes())['name']}\0".encode())
PY
xargs -0 -n 400 dotnet run --project Majik.Console --no-build -- generate-definitions --form cs --out "$out" <"$out.cards"
test "$(ls "$out" | wc -l)" -eq "$(ls "$folder" | wc -l)"
git revert --no-commit "$switch" || true   # cards edited since then conflict, the next line settles them
rm -r "$folder" && mkdir "$folder" && cp "$out"/*.cs "$folder/" && git add -A -- "$folder"
git diff --name-only --diff-filter=U       # a file named here has a source conflict: resolve it
tools/test-slot.sh -- dotnet build Majik.Console
dotnet run --project Majik.Console --no-build -- generate-definitions --existing --check
```

Rerun the inventory, game, save and package checks, and use the same branch helper for still-open data branches after the rollback lands. The C# writer stays in the engine as long as this way back is wanted.
