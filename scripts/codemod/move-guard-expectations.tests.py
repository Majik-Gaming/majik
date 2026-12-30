#!/usr/bin/env python3
"""Check extraction, historical transfer and the keyed table's Git merge driver."""

import argparse
import hashlib
import importlib.util
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[2]
SPEC = importlib.util.spec_from_file_location("migration", Path(__file__).with_name("move-guard-expectations.py"))
migration = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(migration)

HISTORICAL = {
    "51abf36bc50db073df7127bf5678805f9aa1412b": {"Fear of Exposure", "Gaze of Justice",
                                               "Guardian of the Great Door", "Shared Discovery", "Warlord's Elite"},
    "e36e19074d607681954e4614060367794b14e843": {"Group Project"},
}


def git(cwd, *args, code=0):
    outcome = subprocess.run(["git", *args], cwd=cwd, encoding="utf-8", capture_output=True)
    assert outcome.returncode == code, (args, outcome.returncode, outcome.stderr, outcome.stdout)
    return outcome.stdout.rstrip()


def historical():
    left, right = HISTORICAL
    base = git(ROOT, "merge-base", left, right)
    for ref, additions in [(base, set()), *HISTORICAL.items()]:
        source = git(ROOT, "show", f"{ref}:{migration.TAP}") + "\n"
        edit = next(edit for edit in migration.convert(migration.TAP, source) if edit[0] == "SpellCosts")
        record = migration.mapping(source, migration.TAP, edit)
        assert set(record["rows"]) - {"Battle Screech"} == additions
        _, begin, end, replacement, _, _ = edit
        moved = source[:begin] + replacement + source[end:]
        assert hashlib.sha256(record["old"].encode("utf-8")).hexdigest() == record["sha256"]
        assert moved[:begin] + record["old"] + moved[begin + len(replacement):] == source
        anchors = (*record["preceding"], *record["following"])
        assert any("Tap costs paid to cast a spell" in anchor for anchor in anchors)
        assert "HasSpellTapCost" == record["destination"]
    print("Historical spell deltas round trip (5 + 1); their destination is the typed cost on each spell.")


def extraction():
    source = """
    private static readonly TapCard[] Activated =
    [
        .. TapAndUntapBoards(),
        new("B Card", [.. Enumerable.Repeat("Same", 3)], null, ZoneType.Graveyard, CreatureDied: true),
        new("A Card", ["First", "Second", "First"], []),
    ];
    private static readonly TapCard[] Mana = [new("Mana Card", ["Land"], []),];
    private static readonly HashSet<string> SpellCosts = ["One", "Two"];
"""
    edits = list(migration.convert(migration.TAP, source))
    assert edits[0][-1] == [
        ("tap.activated", "B Card", '[["Same","Same","Same"],null,"Graveyard",true,10]'),
        ("tap.activated", "A Card", '[["First","Second","First"],[],"Battlefield",false,20]'),
    ]
    assert edits[1][-1] == [("tap.mana", "Mana Card", '[["Land"],[],"Battlefield",false,10]')]
    assert edits[2][-1] == ["One", "Two"]
    try:
        list(migration.convert(migration.TAP, source.replace('["Land"]', 'GetPayableBoard()')))
    except ValueError as error:
        assert "unrecognized guard initializer" in str(error)
    else:
        raise AssertionError("an unrecognized initializer was ignored")
    print("Extraction keeps board order, repeated payers, zones, death flags and null versus empty; unknown syntax fails.")


def transferred(base):
    expected = {migration.TABLE: [], migration.RETIRED: []}
    for path in migration.PATHS:
        source = git(ROOT, "show", f"{base}:{path}") + "\n"
        for _, _, _, _, destination, rows in migration.convert(path, source):
            if destination in expected:
                expected[destination].extend(rows)
    for table, rows in expected.items():
        stored = (ROOT / table).read_text(encoding="utf-8").splitlines()
        if table == migration.TABLE:
            stored = [line for line in stored if not line.startswith("tap.other-game\t")]
        required = migration.table_text(table, rows, 2 if table == migration.TABLE else 1).splitlines()
        assert required == stored, f"lost or changed expectations in {table}"
        print(f"{table}: all {len(required)} rows have their original values and order fields.")


def merge_trial(tree):
    git(tree, "init", "-q", "-b", "main")
    git(tree, "config", "user.name", "Guard fixture")
    git(tree, "config", "user.email", "fixture@example.invalid")
    for path in (".gitattributes", "scripts/generated-tables.tsv", "scripts/merge-rows.py"):
        target = tree / path
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(ROOT / path, target)
    subprocess.run([sys.executable, "scripts/merge-rows.py", "--install"], cwd=tree, check=True)
    table = tree / migration.TABLE
    table.parent.mkdir(parents=True)
    retired = tree / migration.RETIRED
    retired.parent.mkdir(parents=True)

    def commit(rows, names, title):
        for file, content in ((table, rows), (retired, names)):
            file.write_text("".join(line + "\n" for line in sorted(content)), encoding="utf-8", newline="\n")
        git(tree, "add", ".")
        git(tree, "commit", "-q", "-s", "-m", title)

    old = 'tap.activated\tA Fixture\t[["First"],[],"Battlefield",false,10]'
    next_row = 'tap.activated\tD Fixture\t[["Last"],[],"Battlefield",false,20]'
    left_add = 'tap.activated\tB Fixture\t[["Second"],[],"Battlefield",false,15]'
    right_add = 'tap.activated\tC Fixture\t[["Third"],null,"Battlefield",false,15]'
    commit([old, next_row], ["A Fixture", "D Fixture"], "base")
    git(tree, "switch", "-q", "-c", "left")
    commit([old, left_add, next_row], ["A Fixture", "B Fixture", "D Fixture"], "add adjacent rows")
    git(tree, "switch", "-q", "-c", "right", "main")
    commit([right_add, next_row], ["C Fixture", "D Fixture"], "add adjacent rows and delete old rows")
    git(tree, "merge", "--no-edit", "left")
    assert table.read_text(encoding="utf-8").splitlines() == sorted([left_add, right_add, next_row])
    assert retired.read_text(encoding="utf-8").splitlines() == ["B Fixture", "C Fixture", "D Fixture"]

    git(tree, "switch", "-q", "-c", "other-key-value", "main")
    commit([old, left_add.replace("Second", "Other"), next_row], ["A Fixture", "D Fixture"], "different value for the same key")
    git(tree, "merge", "--no-edit", "left", code=1)
    assert {line[3:] for line in git(tree, "status", "--porcelain").splitlines() if line.startswith("UU ")} == {migration.TABLE}
    print("Both tables merge independent additions and a neighboring deletion; a same-key disagreement stays conflicted.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--against", help="compare the migrated tables to the handwritten initializers at this ref")
    args = parser.parse_args()
    if args.against:
        transferred(args.against)
    extraction()
    historical()
    with tempfile.TemporaryDirectory(prefix="majik-guard-row-merge-") as scratch:
        merge_trial(Path(scratch))
