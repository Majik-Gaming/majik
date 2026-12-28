# Moving open branches to definition data

The cutover changes the generated files in `Majik.Core/CardData/Defined/Generated/` to one `.def.json` per card. The generator still writes the files. Handwritten definitions and factories continue to compile as C#.

## Landing the switch

1. The shepherd pauses card, generator, proof-tool and record-shape landings after the current batch drains. The owner announces the cutover to builders.
2. The cutover builder starts from that `main`, saves the compiled oracle and generates the data. The pull request switches the writer, build inputs and guards together. Compare the two inventories and run the package, game, save and memory gates on the cutover head.
3. The reviewer approves that head and the shepherd queues it alone. After it lands, the owner tells builders to convert open branches before resuming card landings. A converted branch needs fresh checks and review at its new head.

## Converting your branch

From Git Bash in a clean worktree of your branch, after the switch lands, run

```bash
git fetch origin main &&
git show origin/main:tools/migrate-definitions.sh | bash -s -- origin/main
```

The helper pins the target, prints a ref for the original head and lists changed generated cards by name. It merges locally, writes the branch's cards in the target form, checks for missing and unexpected names, then runs the generator check, release cohort and card guards. Review `git diff --cached <printed target>` and `git diff`, stage any remaining proof changes, run `git commit -s`, and push through the branch's normal review process.

For a source conflict, resolve and stage the named files and run the same streamed script with `--continue` in place of `origin/main`. It uses the same pinned target. If both sides changed a card differently before the merge, reconcile the named card with its builder before retrying. For a pending migration you can run the same script with `--abort` to restore the original branch tree, discarding in-progress merge resolutions. The printed ref keeps the original commit accessible after committing too.

## Rolling back after landing

Pause card landings and let the queue drain again. Revert the format switch as one unit. Compare the names that changed after the switch, recreate the intervening cards with the restored C# writer, and apply their reviewed removals before committing the rollback. Rebuild the resulting catalog, rerun the inventory, game, save and package checks, and use the same branch helper for still-open data branches after the rollback lands.
