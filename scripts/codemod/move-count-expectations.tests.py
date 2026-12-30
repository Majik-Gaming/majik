"""Replay the two historical list conflicts with the repository's row driver."""

from collections import Counter
import hashlib
import importlib.util
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory

SPEC = importlib.util.spec_from_file_location("move_counts", Path(__file__).with_name("move-count-expectations.py"))
move = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(move)

COUNT_HEADS = ("f6ac06e2d2772bdd6103ba1f8f65c4d491b9a84f", "e36e19074d607681954e4614060367794b14e843")
PUMP_HEADS = ("0d4478ade4a5d77b202be2fd81aa6644b8cc1a38", "f0181301e9ad55b0c2fdc91a6081b3bc4101c987")


def merge_fixture(fixture, before, ours, theirs, expected, *, adjacent=False):
    def git(*args, allowed=(0,)):
        proc = subprocess.run(["git", "-C", str(fixture), *args], capture_output=True, encoding="utf-8")
        assert proc.returncode in allowed, proc.stdout + proc.stderr
        return proc.stdout.strip()

    def write(rows):
        table.write_text(move.render(list(rows)), encoding="utf-8", newline="\n")

    def commit(rows, title):
        write(rows)
        git("add", ".")
        git("commit", "-q", "-s", "-m", title)
        return git("rev-parse", "HEAD")

    git("init", "-q")
    git("config", "user.name", "Merge Fixture")
    git("config", "user.email", "merge@example.invalid")
    git("config", "commit.gpgsign", "false")
    git("config", "core.hooksPath", "no-hooks")
    for path in (".gitattributes", "scripts/generated-tables.tsv", "scripts/merge-rows.py"):
        file = fixture / path
        file.parent.mkdir(parents=True, exist_ok=True)
        file.write_bytes(Path(path).read_bytes())
    table = fixture / move.TABLE
    table.parent.mkdir(parents=True)
    base = commit(before, "Base")
    left = commit(ours, "First change")
    git("switch", "-q", "--detach", base)
    right = commit(theirs, "Second change")

    if adjacent:
        git("merge", "--no-commit", left, allowed=(1,))
        assert git("diff", "--name-only", "--diff-filter=U") == move.TABLE
        git("merge", "--abort")
    subprocess.run([sys.executable, "scripts/merge-rows.py", "--install"], cwd=fixture, check=True,
                   stdout=subprocess.DEVNULL)
    git("merge", "--no-commit", left)
    assert not git("diff", "--name-only", "--diff-filter=U")
    assert tuple(table.read_text(encoding="utf-8").splitlines()) == tuple(move.render(list(expected)).splitlines())
    assert sorted(git("diff", "--name-only", right).splitlines()) == [move.TABLE]


def source(ref, path):
    return move.git("show", f"{ref}:{path}")


def counted(ref):
    edit = move.sizes(source(ref, move.COUNTS))
    assert hashlib.sha256(edit["old"].encode("utf-8")).hexdigest() == edit["sha256"]
    assert source(ref, move.COUNTS).replace(edit["old"], edit["replacement"]).replace(
        edit["replacement"], edit["old"]) == source(ref, move.COUNTS)
    return set(edit["rows"])


def pump(ref):
    paths = [move.PUMP + suffix + ".cs" for suffix in ("", ".Spells", ".Activations")]
    edits = move.pump_claims({path: source(ref, path) for path in paths})
    return {row for edit in edits for row in edit["rows"]}


def history(root):
    for fixture, heads, rows_of, path in (
        ("counted", COUNT_HEADS, counted, move.COUNTS),
        ("pump", PUMP_HEADS, pump, move.PUMP + ".cs"),
    ):
        result = subprocess.run(["git", "merge-tree", "--write-tree", "--name-only", *heads],
                                capture_output=True, encoding="utf-8")
        assert result.returncode == 1 and path in result.stdout.splitlines(), result.stdout + result.stderr
        base = move.git("merge-base", *heads).strip()
        before, left, right = (rows_of(ref) for ref in (base, *heads))
        assert before <= left and before <= right
        assert (left - before).isdisjoint(right - before)
        if fixture == "counted":
            assert {row[1] for row in left - before} == {"Gatherer of Graces", "Nim Shambler"}
            assert {row[1] for row in right - before} == {"Gatebreaker Ram"}
        else:
            assert {row[1] for row in left - before} == {"Cleveland Booker, Empath"}
            assert {row[1] for row in right - before} == {"Behind the Scenes"}
            # #7402 also increments SpellGrant. This is the independently checked printed row for that change.
            row = ("pump.read.spell-grant", '["Riding Red Hare",1]',
                   '"Target creature gets +3/+3 and gains horsemanship until end of turn."')
            assert "\t".join(row) in Path(move.TABLE).read_text(encoding="utf-8").splitlines()
            right.add(row)
        directory = root / fixture
        directory.mkdir()
        merge_fixture(directory, before, left, right, left | right)
        print(f"{fixture}: the old C# conflicts; the trial row branches merge with both changes")


def controls():
    source = '''    private static readonly Dictionary<string, (int Power, int Toughness)> Sizes = new(StringComparer.Ordinal)
    {
        ["Lose One"] = (-1, 0), // independent reason
    };'''
    edit = move.sizes(source)
    row, = edit["rows"]
    assert row == ("counted.size", "Lose One", "[-1,0]", "independent reason")
    try:
        move.render([row, (*row[:2], "[-1,1]")])
    except ValueError:
        pass
    else:
        raise AssertionError("divergent values for one key were accepted")
    assert Counter(move.names('"Duplicate", "Duplicate",', {})) == {"Duplicate": 2}
    original = "        readings.Count(c => PumpUntilEndOfTurnProof.Partition(c.Reading!) == Team).Should().Be(1);"
    try:
        next(move.pump_readings(original, {"team": []}))
    except ValueError as error:
        assert "expected 1 readings, receipt has 0" in str(error)
    else:
        raise AssertionError("a missing reading was accepted")


if __name__ == "__main__":
    controls()
    with TemporaryDirectory(prefix="majik-count-row-replay-") as directory:
        root = Path(directory)
        adjacent = root / "adjacent"
        adjacent.mkdir()
        base = {("counted.size", name, "[2,2]") for name in ("Alpha", "Zulu")}
        first, second = (("counted.size", name, "[3,3]") for name in ("Beta", "Gamma"))
        merge_fixture(adjacent, base, base | {first}, base | {second}, base | {first, second}, adjacent=True)
        if "--historical" in sys.argv:
            history(root)
    print("Counted size and pump extraction controls passed")
