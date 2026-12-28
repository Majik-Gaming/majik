# Moving open branches to definition data

The cutover changes the generated files in `Majik.Core/CardData/Defined/Generated/` to one `.def.json` per card. The generator still writes the files. Handwritten definitions and factories continue to compile as C#.

## Landing the switch

The main session runs the day, a builder prepares the switch and a reviewer approves it. The watcher has no pause of its own: what stops it is the label `hold`, put on after an approval.

1. **Before the day.** The switch is a complete draft pull request: the written part (constant, build inputs, guards, documents) and the generated files of that day's `main`, green and reviewed. Other pull requests go on landing.
2. **Stop card landings.** The main session tells the running builders and reviewers, and runs the loop below. It lets what is already queued land. A pull request that touches no generated definition can land at any time.
3. **Bring the switch up to date.** On a new branch from `main`, run the helper below with the reviewed switch commit as its target. It writes the cards `main` gained since as data. Commit, and push the result to the pull request (its old head is a parent, so this is an ordinary push).
4. **Approve.** The reviewer checks that everything outside `Generated/` differs from `main` exactly as reviewed, that the card names are those of `main`, and that `generate-definitions --existing --check` reports no difference. The approval names the new head. The watcher queues it once it is green.
5. **Afterwards** the main session tells the builders to convert their branches. A converted branch needs fresh checks and a new review of its new head. An approval of the old head stays stopped by the label.

The loop for step 2 takes `hold` off and puts it on again, because a hold older than the approval doesn't stop the watcher:

```bash
repo=Majik-Gaming/majik
for pr in $(gh pr list -R $repo --limit 100 --json number --jq '.[].number'); do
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

Stop card landings as above and let the queue drain again. Revert the format switch as one unit. Compare the names that changed after the switch, recreate the intervening cards with the restored C# writer, and apply their reviewed removals before committing the rollback. Rebuild the resulting catalog, rerun the inventory, game, save and package checks, and use the same branch helper for still-open data branches after the rollback lands.
