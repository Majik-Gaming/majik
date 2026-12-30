"""Local checks for merge reporting and migration receipt comparisons."""

from contextlib import redirect_stdout
import importlib.util
import io
from pathlib import Path
from tempfile import TemporaryDirectory

SPEC = importlib.util.spec_from_file_location("proof_parity", Path(__file__).parents[1] / "proof-parity.py")
parity = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(parity)


def merge_fixture(root):
    parity.git(root, "init", "-q")
    file = root / "rows.tsv"

    def commit(text):
        file.write_text(text, encoding="utf-8", newline="\n")
        parity.git(root, "add", file.name)
        parity.git(root, "-c", "user.name=Proof Parity", "-c", "user.email=parity@example.invalid",
                   "commit", "-qm", "Fixture")
        return parity.git(root, "rev-parse", "HEAD").stdout.strip()

    base = commit("a\t0\nb\t0\nc\t0\nd\t0\ne\t0\n")
    left = commit("a\t1\nb\t0\nc\t0\nd\t0\ne\t0\n")
    parity.git(root, "switch", "--detach", base)
    independent = commit("a\t0\nb\t0\nc\t0\nd\t0\ne\t1\n")
    assert parity.merge_paths(root, left, independent) == []
    parity.git(root, "switch", "--detach", base)
    same_key = commit("a\t2\nb\t0\nc\t0\nd\t0\ne\t0\n")
    assert parity.merge_paths(root, left, same_key) == ["rows.tsv"]


def tap_fixture(root):
    owner, project = parity.TAP, parity.API
    method = f"{project}.{owner}.Offer"
    short = [owner, "offer", ["Source", [], "Battlefield", False, False, False, 2]]
    paid = [owner, "offer", ["Source", ["First", "Second"], "Battlefield", False, True, True, 2]]
    duplicate = [owner, "row", ["Source", ["First", "First"]]]
    four = [owner, "morbid-game", [4]]
    mutant = [owner, "word-mutant", ["Source", "one", "two"]]
    game = ["LiveTable", "construction", [2]]  # sorts ahead of the class's own rows
    rows = [short, paid, duplicate, duplicate, four, mutant, game]
    cases = [[method, "case", [method, "Passed"]]]

    def write(name, evidence):
        folder = root / name
        folder.mkdir()
        parity.write_jsonl(folder / f"{project}.cases.jsonl", cases)
        required = [[owner, kind, ["fixture coverage"]] for kind in parity.REQUIRED_EVIDENCE[owner]]
        parity.write_jsonl(folder / f"{project}.probe.jsonl", [*required, *evidence])
        (folder / "receipt.json").write_text(parity.canonical({"schema": 1, "group": owner}), encoding="utf-8")
        return folder

    before = write("before", rows)
    controls = {
        "identical": (list(reversed(rows)), 0),
        "missed-short": (rows[1:], 1),
        "swapped-payers": ([short, [owner, "offer", ["Source", ["Second", "First"], *paid[2][2:]]],
                            *rows[2:]], 1),
        "lost-duplicate": (rows[:2] + rows[3:], 1),
        "changed-seat": (rows[:4] + [[owner, "morbid-game", [3]], *rows[5:]], 1),
        "changed-mutant": (rows[:5] + [[owner, "word-mutant", ["Source", "one", "three"]], game], 1),
        "lost-with-its-game": (rows[1:-1], 1),
    }
    for name, (evidence, expected) in controls.items():
        with redirect_stdout(io.StringIO()) as report:
            assert parity.compare(before, write(name, evidence)) == expected, name
        assert ("first" in report.getvalue()) == bool(expected), name
        if name == "lost-with-its-game":
            assert parity.canonical(short) in report.getvalue(), "the lost board is named, not only its game"
    assert str(Path.home()).lower() not in parity.public(repr([str(Path.home() / "file")])).lower()


def keyword_fixture(root):
    project = parity.API
    classes = parity.GROUPS["keywords"][project]
    cases = [[f"{project}.{owner}.Check", "case", ["Check", "Passed"]] for owner in classes]
    reference = [[owner, kind, ["required"]] for owner in classes for kind in parity.REQUIRED_EVIDENCE[owner]]
    for kind in parity.KEYWORD_EVIDENCE - {entry[1] for entry in reference}:
        reference.append([parity.UNPROVEN, kind, ["required"]])
    reference.append(["TestGame", "construction", [2, 7]])

    def write(name, rows):
        folder = root / name
        folder.mkdir()
        parity.write_jsonl(folder / f"{project}.cases.jsonl", cases)
        parity.write_jsonl(folder / f"{project}.probe.jsonl", rows)
        (folder / "receipt.json").write_text(parity.canonical({"schema": 1, "group": "keywords"}), encoding="utf-8")
        return folder

    before = write("reference", reference)
    for index, entry in enumerate(reference):
        changed = [*reference]
        changed[index] = [*entry[:2], ["altered"]]
        with redirect_stdout(io.StringIO()) as report:
            assert parity.compare(before, write(f"change-{index}", changed)) == 1, entry
        assert "Receipts differ" in report.getvalue(), entry
        with redirect_stdout(io.StringIO()):
            dropped = write(f"drop-{index}", [*reference[:index], *reference[index + 1:]])
            try:
                assert parity.compare(before, dropped) == 1, entry
            except ValueError as error:
                assert f"missing {entry[1]}" in str(error), entry


def counts_fixture(root):
    project = parity.API
    counted, pump = parity.GROUPS["counts"][project]
    cases = [[f"{project}.{owner}.Check", "case", ["Check", "Passed"]] for owner in (counted, pump)]
    required = [[owner, kind, ["required"]] for owner in (counted, pump)
                for kind in parity.REQUIRED_EVIDENCE[owner]]
    reading = [pump, "reading", [{"Partition": "spell-team", "Card": "Charge", "Number": 1}]]
    size = [counted, "size", [{"Card": "Gatebreaker Ram", "Power": 2, "Toughness": 2}]]
    claim = [pump, "partition-claim", [["enters", "Fixture"]]]
    evidence = [reading, size, claim, claim]

    def write(name, rows):
        folder = root / name
        folder.mkdir()
        parity.write_jsonl(folder / f"{project}.cases.jsonl", cases)
        parity.write_jsonl(folder / f"{project}.probe.jsonl", required + rows)
        (folder / "receipt.json").write_text(parity.canonical({"schema": 1, "group": "counts"}), encoding="utf-8")
        return folder

    before = write("counts-before", evidence)
    controls = {
        "equal-total-new-card": ([*reading[:2], [{**reading[2][0], "Card": "Another"}]], evidence[1:]),
        "wrong-toughness": ([*size[:2], [{**size[2][0], "Toughness": 1}]], [reading, claim, claim]),
        "lost-duplicate": (None, evidence[:-1]),
        "claim-in-wrong-partition": ([pump, "partition-claim", [["team", "Fixture"]]], evidence[:-1]),
    }
    for name, (replacement, remaining) in controls.items():
        after = remaining + ([replacement] if replacement else [])
        with redirect_stdout(io.StringIO()) as report:
            assert parity.compare(before, write(f"counts-{name}", after)) == 1, name
        assert "Receipts differ" in report.getvalue(), name


if __name__ == "__main__":
    with TemporaryDirectory(prefix="proof-parity-self-test-") as directory:
        root = Path(directory)
        merge_fixture(root)
        tap_fixture(root)
        keyword_fixture(root)
        counts_fixture(root)
    print("Passed merge, tap, keyword and counts receipt controls and the path check")
