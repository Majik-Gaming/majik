"""Carry a worktree across a generated-definition format change without committing."""
import json
import os
from pathlib import Path
import subprocess
import sys
from typing import NamedTuple

from card_definitions import (DATA_PATH, FORM_PATH, FORM_PATTERN, GENERATED,
                              active_form, misplaced, outside_data_form, parse, require_data_paths, tree_blobs)

CARDS_PER_RUN = 200  # Windows takes about 32,000 characters on a command line.
MAX_LOCAL_CARDS = 2000  # The card guards take no more here (MAX_CARD_CASES of covering-tests.py).


class Entry(NamedTuple):
    path: str
    blob: str


def git(*args, optional=False):
    result = subprocess.run(["git", *args], check=not optional, stdout=subprocess.PIPE)
    return result.stdout.decode("utf-8").rstrip("\r\n") if result.returncode == 0 else ""


def remove(files):
    """Any number of files: the paths go through standard input, not the command line."""
    if files:
        subprocess.run(["git", "--literal-pathspecs", "rm", "-qf", "--ignore-unmatch",
                        "--pathspec-from-file=-", "--pathspec-file-nul"],
                       input="\0".join(files).encode("utf-8"), check=True)


def paths(text):
    return [path for path in text.split("\0") if path]


def inventory(tree, form, changed=None):
    files = {}
    for line in paths(git("ls-tree", "-r", "-z", tree, "--", GENERATED)):
        header, path = line.split("\t", 1)
        mode, _, blob = header.split()
        if changed is not None and path not in changed:
            continue
        valid = DATA_PATH.fullmatch(path) if form == "Data" else path.endswith(".cs")
        if not valid or misplaced(path) or mode != "100644" or "/" in path.removeprefix(GENERATED):
            raise ValueError(f"{path}: expected a generated {form} definition in {tree}")
        files[path] = blob
    cards, keys = {}, set()
    for path, data in tree_blobs(".", tree, files):
        card = parse(path, data if form == "Data" else data.decode("utf-8"))
        if len(card.names) != 1:
            raise ValueError(f"{path}: expected exactly one generated card name in {tree}")
        name, = card.names
        key = card.class_key.casefold()
        if name in cards or key in keys:
            raise ValueError(f"{path}: duplicate generated definition for {name}")
        cards[name] = Entry(path, files[path])
        keys.add(key)
    return cards


def changed_paths(base, tip):
    return set(paths(git("diff", "--name-only", "--no-renames", "-z", base, tip, "--", GENERATED)))


def differences(left, right):
    return {name for name in left.keys() | right.keys() if left.get(name) != right.get(name)}


def plan(head, target, old_form, new_form):
    base = git("merge-base", head, target)
    branch_paths = changed_paths(base, head)
    base_cards = inventory(base, old_form)
    head_cards = inventory(head, old_form)
    old = {name: entry for name, entry in base_cards.items() if entry.path in branch_paths}
    branch = {name: entry for name, entry in head_cards.items() if entry.path in branch_paths}
    touched = differences(old, branch)
    for name in sorted(touched):
        if name not in old:
            action = "add"
        elif name not in branch:
            action = "delete"
        elif old[name].path != branch[name].path:
            action = "rename"
        else:
            action = "edit"
        print(f"{action}: {name}")
    if not touched:
        print("no branch-generated definitions changed")

    # Compare C# with C# (or data with data on rollback). The switch itself rewrites every blob.
    switch = git("log", "-1", "--first-parent", "--format=%H", "-G", FORM_PATTERN.decode("ascii"),
                 target, "--", FORM_PATH)
    if not switch or git("merge-base", base, switch) != base:
        raise ValueError("could not find the format change on the target's first-parent history")
    before = git("rev-parse", f"{switch}^1")
    if active_form(".", before) != old_form or active_form(".", switch) != new_form:
        raise ValueError("the branch spans multiple format changes. Reconcile its generated definitions first")
    prior_paths = changed_paths(base, before) | branch_paths
    original = {name: entry for name, entry in base_cards.items() if entry.path in prior_paths}
    prior = inventory(before, old_form, prior_paths)
    after_paths = changed_paths(switch, target)
    switched = inventory(switch, new_form, after_paths)
    after = inventory(target, new_form, after_paths)
    conflicting = {name for name in differences(switched, after) & touched if name in after or name in branch} | {
        name for name in differences(original, prior) & touched if prior.get(name) != branch.get(name)
    }
    if conflicting:
        raise ValueError(
            "both sides changed generated definitions differently: " + ", ".join(sorted(conflicting))
            + f". Nothing was merged. On your branch, put the files of these cards back as they are in {base} (remove one that is not there), commit,"
            " and run this again. Then write them anew from your own change with generate-definitions --card,"
            " or keep the definitions of main")
    target_cards = inventory(target, new_form)
    legacy_paths = sorted(entry.path for entry in branch.values())
    removed = {name for name in touched if name not in branch}
    return dict(head=head, target=target, names=sorted(touched), write=sorted(touched - removed),
                remove=sorted(target_cards[name].path for name in removed if name in target_cards),
                legacy=legacy_paths, expected=sorted((target_cards.keys() | touched) - removed), form=new_form)


def read_state(state):
    target, data = state.read_text(encoding="utf-8").split("\n", 1)
    saved = json.loads(data)
    if target != saved["target"]:
        raise ValueError("migration state has inconsistent targets")
    return saved


def save_state(state, saved):
    staging = state.with_suffix(".new")
    staging.write_text(saved["target"] + "\n" + json.dumps(saved) + "\n", encoding="utf-8", newline="\n")
    staging.replace(state)


def check_inventory(saved):
    actual = inventory(git("write-tree"), saved["form"])
    expected = set(saved["expected"])
    if actual.keys() != expected:
        lost = ", ".join(sorted(expected - actual.keys())) or "none"
        extra = ", ".join(sorted(actual.keys() - expected)) or "none"
        raise ValueError(f"generated card inventory differs (missing: {lost}; unexpected: {extra})")


def stage_generated():
    if git("ls-files", "--cached", "--others", "--exclude-standard", "--", GENERATED):
        git("add", "-A", "--", GENERATED)


def convert(saved, bash, state):
    def shell(*args, env=None):
        subprocess.run([bash, "-c", 'exec "$@"', "migrate-definitions", *args], check=True,
                       stdin=subprocess.DEVNULL, env=env)

    target = saved["target"]
    # Only obsolete generated paths proved to belong to this branch are resolved mechanically.
    remove(saved["legacy"])
    if git("ls-files", "-u"):
        result = subprocess.run([sys.executable, "-EB", "scripts/merge-rows.py", "--resolve"])
        unresolved = paths(git("diff", "--name-only", "--diff-filter=U", "-z"))
        if unresolved:
            raise ValueError("resolve and stage the conflicts, then run --continue: " + ", ".join(unresolved))
        result.check_returncode()

    if active_form(".", git("write-tree")) != saved["form"]:
        raise ValueError("the merge must use the target's active definition form")
    remove(saved["remove"])
    try:
        if saved["write"]:
            shell("tools/test-slot.sh", "--", "dotnet", "build", "Majik.Console", "-m:1", "-nodeReuse:false")
            # Through a file: as arguments of a Windows Bash, a name of one word with an apostrophe
            # takes the names after it along (its start-up code reads the apostrophe as a quote).
            cards = state.with_name("cards")
            cards.write_bytes("".join(f"--card\0{name}\0" for name in saved["write"]).encode("utf-8"))
            subprocess.run([bash, "-c", 'exec xargs -0 -n "$1" dotnet run --project Majik.Console --no-build -- '
                            'generate-definitions <"$2"', "migrate-definitions", str(2 * CARDS_PER_RUN),
                            cards.resolve().as_posix()], check=True)
    finally:
        # A failed writer can leave files it completed before the failure.
        stage_generated()
    check_inventory(saved)
    shell("tools/test-slot.sh", "--", "dotnet", "build", "Majik.Console", "-m:1", "-nodeReuse:false")
    try:
        shell("dotnet", "run", "--project", "Majik.Console", "--no-build", "--", "generate-definitions", "--existing", "--check")
    except subprocess.CalledProcessError:
        raise ValueError("the merged generator writes the definitions named above differently. Run "
                         "generate-definitions --existing, review and stage them, then run --continue") from None

    # The card tools add these names to their ordinary diff selection, even when a branch edit
    # already matches main byte-for-byte. While merging they compare directly with MERGE_HEAD.
    names = state.with_name("names")
    names.write_text("\n".join(saved["names"]), encoding="utf-8")
    env = {**os.environ, "MAJIK_MIGRATION_CARDS": str(names.resolve())}
    if git("diff", "--name-only"):
        raise ValueError("stage the resolved files before continuing the migration")
    guarded = len(saved["names"]) <= MAX_LOCAL_CARDS
    if guarded:
        try:
            shell("tools/release-cohort.sh", target, env=env)
        finally:
            # Keep the proof writers' tracked changes inside the abortable merge.
            git("add", "-u", "--", ".")
        shell("tools/card-guards.sh", target, env=env)
    stage_generated()
    check_inventory(saved)
    saved["checked_tree"] = git("write-tree")
    save_state(state, saved)
    if not guarded:
        print(f"{len(saved['names'])} cards are too many for this computer: the release cohort and the card guards "
              "did not run. Push to a draft pull request, GitHub runs them.")
    print("Migration passed. Review git diff --cached and git diff, then sign off the merge commit.")


def main(target, action, bash):
    state = Path(git("rev-parse", "--git-path", "migrate-definitions/target"))
    head = git("rev-parse", "HEAD")
    merging = git("rev-parse", "--quiet", "--verify", "MERGE_HEAD", optional=True)
    saved = read_state(state) if state.is_file() else {}
    if saved and head == saved["head"]:
        if merging and merging != saved["target"]:
            raise ValueError("a different merge is in progress")
        if action == "--abort":
            if merging:
                # A writer that was killed leaves files Git's own abort refuses to touch, or leaves behind.
                stage_generated()
                git("add", "-u", "--", ".")
                subprocess.run(["git", "merge", "--abort"], check=True)
            elif git("status", "--porcelain"):
                raise ValueError(
                    "no migration merge is active and the worktree has changes. If the helper was stopped while Git was "
                    f"writing the merge, run git reset --hard {head} and then git clean -fd: the branch was clean before, so "
                    "all of them come from the merge. If Git says that index.lock exists, delete that file first. If the "
                    "changes are your own, commit them")
            for name in ("names", "cards"):
                state.with_name(name).unlink(missing_ok=True)
            state.unlink()
            print("Migration aborted. The saved branch head is unchanged.")
            return
        if merging:
            if target != saved["target"]:
                raise ValueError("finish the migration against its pinned target with --continue")
            if saved.get("checked_tree") and action != "--continue":
                if git("write-tree") != saved["checked_tree"] or git("diff", "--name-only"):
                    raise ValueError("the checked merge changed. Run --continue to check it again")
                print("Migration already checked. Review and commit the pending merge.")
                return
            if action != "--continue":
                raise ValueError("use --continue or --abort for the pending migration")
            convert(saved, bash, state)
            return
    if action in ("--continue", "--abort"):
        raise ValueError("no migration merge is active at this branch head")
    if not git("symbolic-ref", "-q", "HEAD", optional=True) or merging or git("status", "--porcelain"):
        raise ValueError("start in a clean branch worktree with no merge in progress")
    old_form, new_form = active_form(".", head), active_form(".", target)
    if old_form == new_form:
        if old_form == "Data":
            require_data_paths(".", target)
            strays = outside_data_form(".", head)
            if strays:
                raise ValueError(
                    "this branch was merged with the format change by hand and still holds files of the old form: "
                    + ", ".join(strays) + ". Go back to the commit before that merge and run this again. If you must keep "
                    "the merge, delete these files, write their cards with generate-definitions --card, and check by hand "
                    "that every definition your branch deleted is gone")
        print(f"Both revisions use {new_form} definitions. No format migration needed.")
        return
    saved = plan(head, target, old_form, new_form)
    backup = f"refs/migrate-definitions/{head}"
    git("update-ref", backup, head)
    print(f"Branch head saved as {backup}. Merge target is {target}", flush=True)
    state.parent.mkdir(exist_ok=True)
    save_state(state, saved)
    result = subprocess.run(["git", "-c", "merge.autostash=false", "-c", "rerere.enabled=false", "merge", "--no-overwrite-ignore",
                             "--no-ff", "--no-commit", target], stdin=subprocess.DEVNULL)
    if git("rev-parse", "--quiet", "--verify", "MERGE_HEAD", optional=True) != target:
        raise ValueError(f"Git did not start the pinned merge (exit {result.returncode})")
    convert(saved, bash, state)


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8", errors="backslashreplace")
    sys.stderr.reconfigure(encoding="utf-8", errors="backslashreplace")
    try:
        main(*sys.argv[1:])
    except KeyboardInterrupt:
        print("migrate-definitions: interrupted. Use --continue or --abort for a pending migration", file=sys.stderr)
        sys.exit(130)
    except (ValueError, OSError, subprocess.CalledProcessError) as error:
        print(f"migrate-definitions: {error}", file=sys.stderr)
        sys.exit(1)
