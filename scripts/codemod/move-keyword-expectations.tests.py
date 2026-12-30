"""Replay the historical keyword conflicts through the registered row driver."""

import argparse
import importlib.util
import os
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory

sys.dont_write_bytecode = True
SPEC = importlib.util.spec_from_file_location("move_keywords", Path(__file__).with_name("move-keyword-expectations.py"))
keywords = importlib.util.module_from_spec(SPEC)
sys.modules[SPEC.name] = keywords
SPEC.loader.exec_module(keywords)

ROOT = Path(__file__).resolve().parents[2]
HEADS = {
    "7402": "f0181301e9ad55b0c2fdc91a6081b3bc4101c987",
    "7403": "9ee1d52224fc4487d2c95c43172956cc2000575a",
    "7406": "7dc9853771749375ee6fa7a76e4703d4380c308c",
}
BASE = "1186b068a06e2bda19e58b2a4076797bd0f8cd5e"
HOSTS = (keywords.ENFORCEMENT, keywords.CONSTRUCTED)
TABLES = (keywords.GUARD_TABLE, keywords.ENFORCEMENT_TABLE)


def git(root, *args, allowed=(0,)):
    result = subprocess.run(["git", *args], cwd=root, capture_output=True, encoding="utf-8")
    if result.returncode not in allowed:
        raise ValueError(f"git {args[0]} exited {result.returncode}: {result.stderr}")
    return result.stdout.strip()


def trial(root, left, right):
    tree, *conflicts = git(root, "merge-tree", "--write-tree", "--name-only",
                           "--no-messages", left, right, allowed=(0, 1)).splitlines()
    return tree, conflicts


def project(ref):
    sources = keywords.Sources(ref)
    hosts, edits = keywords.extract(sources)
    for path in HOSTS:
        rewritten = hosts[path]
        for edit in (entry for entry in edits if entry["path"] == path):
            assert rewritten.count(edit["replacement"]) == 1, edit["member"]
            rewritten = rewritten.replace(edit["replacement"], edit["old"], 1)
        assert rewritten == sources.read(path), path
    production, *guards = edits
    return hosts, production["rows"], [row for edit in guards for row in edit["rows"]]


def stable_ranks(before, after):
    """Retain inherited ranks on insert/delete. An explicit reorder still moves rows."""
    result = []
    for mechanism in dict.fromkeys(row[1] for row in after):
        old = {word: int(rank) for word, group, rank in before if group == mechanism}
        names = [word for word, group, _ in after if group == mechanism]
        kept = [old[word] for word in names if word in old]
        if kept != sorted(kept):
            result.extend((word, mechanism, str(index * 10)) for index, word in enumerate(names, 1))
            continue
        rank = 0
        for word in names:
            if word in old:
                assert rank < old[word], (mechanism, word, "no gap for the historical additions")
                rank = old[word]
            else:
                rank += 1
            result.append((word, mechanism, str(rank)))
    return result


def table_rows(text, key_columns):
    return {tuple(fields[:key_columns]): tuple(fields[key_columns:]) for line in text.splitlines()
            if line and not line.startswith("#") for fields in [line.split("\t")]}


def check_merge(before, left, right, merged, key_columns):
    base, a, b, result = (table_rows(text, key_columns) for text in (before, left, right, merged))
    expected = {}
    for key in base.keys() | a.keys() | b.keys():
        previous, one, two = base.get(key), a.get(key), b.get(key)
        assert one == two or previous in (one, two), (key, one, two)
        value = one if two == previous else two
        if value is not None:
            expected[key] = value
    assert result == expected, (result.keys() ^ expected.keys(),
                                [key for key in result.keys() & expected.keys() if result[key] != expected[key]])


class Replay:
    def __init__(self, repo):
        self.repo = repo
        git(repo, "init", "-q")
        git(repo, "config", "core.autocrlf", "false")
        git(repo, "config", "commit.gpgsign", "false")
        git(repo, "config", "user.name", "Row replay")
        git(repo, "config", "user.email", "rows@example.invalid")
        script = (ROOT / "scripts/merge-rows.py").as_posix()
        git(repo, "config", "merge.majik-rows.driver", f'"{Path(sys.executable).as_posix()}" "{script}" %O %A %B %P')

    def write(self, files, base=None):
        if base:
            git(self.repo, "switch", "--detach", base)
        attrs = (ROOT / ".gitattributes").read_text(encoding="utf-8")
        for path, content in {".gitattributes": attrs, **files}.items():
            file = self.repo / path
            file.parent.mkdir(parents=True, exist_ok=True)
            file.write_text(content, encoding="utf-8", newline="\n")
        git(self.repo, "add", "-A")
        git(self.repo, "commit", "-qm", "Replay fixture")
        return git(self.repo, "rev-parse", "HEAD")


def historical(repo, first, second):
    left, right = HEADS[first], HEADS[second]
    base = git(ROOT, "merge-base", left, right)
    _, conflicts = trial(ROOT, left, right)
    expected_conflicts = set(HOSTS) if second == "7406" else {keywords.ENFORCEMENT}
    assert expected_conflicts == set(HOSTS) & set(conflicts), conflicts

    old_code, old_rows, old_guards = project(base)
    left_code, left_rows, left_guards = project(left)
    right_code, right_rows, right_guards = project(right)
    if second == "7406":
        # This head derives registration names. Rampage was added to that input by
        # #7402, so its two transitional C# entries have the same owner after cutover.
        registry = keywords.Sources(left).read("Majik.Core/Abilities/KeywordTriggers.cs")
        assert "[Rampage.Keyword] = " in registry
        assert any(row[0] == "Rampage" for row in left_rows)
        assert ("constructed.trigger", "Rampage", "true") in left_guards
        left_rows = [row for row in left_rows if row[0] != "Rampage"]
        left_guards = [row for row in left_guards if row[1] != "Rampage"]

    def files(code, rows, guards):
        return {**code, keywords.ENFORCEMENT_TABLE: keywords.table_lines(rows, 1),
                keywords.GUARD_TABLE: keywords.table_lines(guards, 2)}

    before = files(old_code, old_rows, old_guards)
    a = files(left_code, stable_ranks(old_rows, left_rows), left_guards)
    b = files(right_code, stable_ranks(old_rows, right_rows), right_guards)
    replay = Replay(repo)
    ancestor = replay.write(before)
    tree, conflicts = trial(repo, replay.write(a, ancestor), replay.write(b, ancestor))
    assert not conflicts, conflicts
    for path, key_columns in zip(TABLES, (2, 1)):
        check_merge(before[path], a[path], b[path], git(repo, "show", f"{tree}:{path}"), key_columns)
    print(f"#{first} × #{second}: {len(expected_conflicts)} source conflicts before; both rewritten hosts and row tables merge.")


def verify_migration(ref):
    old_sources = keywords.Sources(BASE)
    _, edits = keywords.extract(old_sources)
    production, *guards = edits
    rows = production["rows"]
    guard_rows = [row for edit in guards for row in edit["rows"]]
    current = keywords.Sources(ref)
    for path, extracted, size in ((keywords.ENFORCEMENT_TABLE, rows, 1), (keywords.GUARD_TABLE, guard_rows, 2)):
        actual = table_rows(current.read(path), size)
        old = table_rows(keywords.table_lines(extracted, size), size)
        if size == 2:
            groups = set(keywords.GROUPS.values())
            actual = {key: value for key, value in actual.items() if key[0] in groups}
        assert actual == old, path
    for path in HOSTS:
        using = current.read(path)
        for edit in edits:
            if edit["path"] == path:
                assert using.count(edit["replacement"]) == 1, edit["member"]
    print("The migration contains every extracted row from the pinned base.")


def independent(repo):
    code, rows, _ = project(BASE)
    replay = Replay(repo)
    path = keywords.ENFORCEMENT_TABLE
    before = keywords.table_lines(rows, 1)
    extra = [("Sample Alpha", "combat", "75")]
    left = keywords.table_lines(rows + extra, 1)
    right = keywords.table_lines(rows + [("Sample Beta", "combat", "75")], 1)
    ancestor = replay.write({**code, path: before})
    first = replay.write({path: left}, ancestor)
    tree, conflicts = trial(repo, first, replay.write({path: right}, ancestor))
    assert not conflicts, conflicts
    check_merge(before, left, right, git(repo, "show", f"{tree}:{path}"), 1)
    for host in HOSTS:
        assert git(repo, "show", f"{tree}:{host}") == code[host].strip()
    divergent = keywords.table_lines(rows + [("Sample Alpha", "targeting", "75")], 1)
    _, conflicts = trial(repo, first, replay.write({path: divergent}, ancestor))
    assert conflicts == [path], conflicts
    print("Two same-rank additions merge without a host edit; a divergent value for one key conflicts.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--verify-migration", metavar="REF", help="compare the migration-only ref with the pinned base")
    args = parser.parse_args()
    sys.stdout.reconfigure(encoding="utf-8")
    if any(name in os.environ for name in ("GIT_DIR", "GIT_WORK_TREE")):
        sys.exit("run without Git repository overrides")
    with TemporaryDirectory(prefix="majik-keyword-replay-") as directory:
        root = Path(directory)
        for right in ("7406", "7403"):
            repo = root / right
            repo.mkdir()
            historical(repo, "7402", right)
        repo = root / "independent"
        repo.mkdir()
        independent(repo)
    if args.verify_migration:
        verify_migration(args.verify_migration)


if __name__ == "__main__":
    main()
