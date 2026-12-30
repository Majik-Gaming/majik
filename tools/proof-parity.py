#!/usr/bin/env python3
"""Record and compare evidence for migrations of card proof tests."""

import argparse
from itertools import combinations
from pathlib import Path
import subprocess
import sys

DATA = Path(__file__).resolve().with_suffix("")
ROOT = DATA.parent.parent
ENGINE_CONFLICTS = {
    "Majik.Core/Definitions/Effects/AtNextMainPhase.cs",
    "Majik.Core/Rules/CastKeywordGrants.cs",
    "Majik.Core/Simulation/TriggerProgram.cs",
}


def git(root, *args, allowed=(0,)):
    result = subprocess.run(
        ["git", *args], cwd=root, encoding="utf-8", capture_output=True, timeout=120
    )
    if result.returncode not in allowed:
        raise ValueError(f"git {args[0]} exited {result.returncode}: {result.stderr.strip()}")
    return result


def merge_paths(root, left, right):
    result = git(root, "merge-tree", "--write-tree", "--name-only", "--no-messages",
                 left, right, allowed=(0, 1))
    tree, *paths = result.stdout.splitlines()
    if len(tree) != 40 or bool(paths) != bool(result.returncode):
        raise ValueError("unexpected merge-tree output")
    return paths


def collisions():
    heads = [line.split() for line in (DATA / "original-heads.txt").read_text(
        encoding="utf-8").splitlines()]
    for number, sha in heads:
        present = git(ROOT, "cat-file", "-e", f"{sha}^{{commit}}", allowed=(0, 1, 128))
        if present.returncode:
            if number == "main":
                raise ValueError(f"historical main commit {sha} is missing")
            ref = f"refs/proof-parity/original/{number}"
            git(ROOT, "fetch", "--no-tags", "origin", f"+refs/pull/{number}/head:{ref}")
            if git(ROOT, "rev-parse", ref).stdout.strip() != sha:
                raise ValueError(f"pull request {number} no longer points to {sha}")
    branch_conflicts = main_conflicts = hits = 0
    conflicted = set()
    for (left, left_sha), (right, right_sha) in combinations(heads, 2):
        paths = merge_paths(ROOT, left_sha, right_sha)
        print(f"{left} x {right}: {', '.join(paths) if paths else 'clean'}")
        if paths:
            main_conflicts += right == "main"
            branch_conflicts += right != "main"
            hits += len(paths)
            conflicted.update(paths)
    extra = conflicted - ENGINE_CONFLICTS
    print(f"{branch_conflicts}/36 branch pairs, {main_conflicts}/9 main pairs, "
          f"{hits} pair/path hits in {len(conflicted)} paths, {len(extra)} outside engine allowlist")
    return int(bool(extra))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("collisions").add_argument("--original", action="store_true", required=True)
    parser.parse_args()
    return collisions()


if __name__ == "__main__":
    try:
        sys.exit(main())
    except (ValueError, OSError, subprocess.TimeoutExpired) as error:
        sys.exit(f"proof-parity: {error}")
