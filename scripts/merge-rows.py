#!/usr/bin/env python3
"""Three-way merge of the generated tables, row by row (#4869).

The tables listed in generated-tables.tsv (beside this script) have one row per key (a file, a card, a printed
line). Git merges them as text, so two changes that touch neighbouring rows
conflict although they agree. This merges by key instead: a row changed,
added or removed on one side is taken; a row both sides changed to different
values is a real conflict, except in a count table when only the counts
differ, where the lower count wins (the counts only fall, and a guard test says
so if it is too low).

--install    register this script as the merge driver "majik-rows" of this
             clone (once per clone; .gitattributes names the files). Merges
             and rebases then resolve these files by themselves.
--resolve    after a merge or rebase stopped on conflicts, with no driver
             installed: resolve every conflicted table and stage it.
--self-test  check the merge itself.
--check-lowering   reject scheduled changes outside the ratchets, new keys and higher counts.
--worse BASE OURS THEIRS   for the rewritten tables named on stdin: print each
             row that is worse than the merge of OURS and THEIRS would be, by the
             table's "judge" column; exit 1 when there is one (#5085), 3 when a
             table could not be judged.

As the driver git calls it with: BASE OURS THEIRS PATH (result in OURS).

GitHub does not run merge drivers: a pull request whose rows neighbour rows
changed on main still shows a conflict there. .github/workflows/merge-rows.yml
merges main into such a pull request after each push to main (#4897).
"""

import collections
import fnmatch
import functools
import glob
import importlib.util
import os
import subprocess
import sys
import traceback

LIST = os.path.join(os.path.dirname(os.path.abspath(__file__)), "generated-tables.tsv")


def list_rows():
    """The fields of each row of the list of generated tables."""
    with open(LIST, encoding="utf-8") as f:
        return [line.rstrip("\r\n").split("\t") for line in f
                if line.strip() and not line.startswith("#")]


# The judges of what is no row table: a folder of one file per record, a file gone. ("manual" is
# never run by pr-refresh, but its rows merge like any other.)
NOT_ROWS = ("files", "old")
# The done records (#4884): one file a card, read by card_records.py.
RECORDS = "Majik.Core/CardData/Records"

# (path pattern, key columns, True when the last column is a count that only falls).
# Key columns 0: the whole line is the key (a list of names).
TABLES = [(row[1], int(row[2]), row[3] in ("count", "total")) for row in list_rows()
          if row[3] not in NOT_ROWS and row[2] != "-"]
# The exception lists (#5828): sorted by their key, so a merge sorts them again.
SORTED = [row[1] for row in list_rows() if row[0] == "exceptions"]


class Conflict(Exception):
    pass


def table_of(path):
    path = path.replace("\\", "/")
    for pattern, columns, counted in TABLES:
        if fnmatch.fnmatchcase(path, pattern):
            return columns, counted
    return None


def keyed(lines, columns):
    """key -> line, in order. A comment, a blank line and a repeated key keep
    their place by their text and how often it has come before."""
    rows, seen = {}, {}
    for line in lines:
        key = line
        if columns and line and not line.startswith("#"):
            key = "\t".join(line.split("\t")[:columns])
        seen[key] = seen.get(key, 0) + 1
        rows[(key, seen[key])] = line
    return rows


def check_lowering():
    ratchets = [(pattern, int(columns), judge)
                for _, pattern, columns, judge, *_ in list_rows()
                if judge in ("ratchet", "count", "total")]
    problems = []
    paths = git("diff", "--name-only", "-z", "HEAD").split("\0")
    paths += git("ls-files", "--others", "--exclude-standard", "-z").split("\0")
    for path in sorted(set(paths) - {""}):
        match = next(((columns, judge) for pattern, columns, judge in ratchets
                      if fnmatch.fnmatchcase(path, pattern)), None)
        if match is None:
            problems.append(f"Unexpected update: {path}")
            continue
        columns, judge = match
        with open(path, encoding="utf-8") as updated:
            before = keyed(git("show", f"HEAD:{path}").splitlines(), columns)
            after = keyed(updated.read().splitlines(), columns)
        for key, row in after.items():
            if not row or row.startswith("#"):
                continue
            if key not in before or (judge in ("count", "total")
                                     and int(row.split("\t")[-1]) > int(before[key].split("\t")[-1])):
                problems.append(f"Ratchet grew in {path}: {row}")
    for problem in problems:
        print(problem, file=sys.stderr)
    return bool(problems)


def natural(line):
    return [(0, int(f), "") if f.isdigit() else (1, 0, f) for f in line.split("\t")]


ORDERS = [
    lambda l: l,
    natural,
    lambda l: natural("\t".join(l.split("\t")[1:2] + l.split("\t")[:1] + l.split("\t")[2:])),
    lambda l: l.casefold(),
]


def order_of(lines):
    """How the rows are sorted (a function to sort by) and where they start,
    or None when no known order fits."""
    start = 0
    while start < len(lines) and (lines[start].startswith("#") or not lines[start]):
        start += 1
    for first in (start, start + 1):  # with or without a heading row
        rows = lines[first:]
        if len(rows) < 2 or any(r.startswith("#") or not r for r in rows):
            continue
        for order in ORDERS:
            if all(order(a) <= order(b) for a, b in zip(rows, rows[1:])):
                return order, first
    return None


def merge(base, ours, theirs, columns, counted, in_order=False):
    """The merged lines, or Conflict. in_order: the entries are sorted
    ordinally below the comment lines, however few either side has."""
    b, o, t = keyed(base, columns), keyed(ours, columns), keyed(theirs, columns)

    def count(line):
        if line is None:
            return 0
        last = line.split("\t")[-1]
        if not last.isdigit():
            raise Conflict(line)
        return int(last)

    def rest(line, other):
        # Whether only the counts differ: a reason beside one is not guessed (#5828).
        return line is None or other is None or line.split("\t")[:-1] == other.split("\t")[:-1]

    taken = {}
    for key in list(o) + [k for k in t if k not in o] + [k for k in b if k not in o and k not in t]:
        was, mine, yours = b.get(key), o.get(key), t.get(key)
        if mine == yours or yours == was:
            line = mine
        elif mine == was:
            line = yours
        elif counted and key[0] and not key[0].startswith("#") and rest(mine, yours):
            line = mine if count(mine) <= count(yours) else yours
            if line is not None and count(line) == 0:
                line = None
        else:
            raise Conflict(key[0])
        if line is not None:
            taken[key] = line

    # Ours in its order; a row only theirs has goes after the row before it there.
    result = [k for k in o if k in taken]
    their_keys = list(t)
    for i, key in enumerate(their_keys):
        if key in o or key not in taken:
            continue
        before = next((k for k in reversed(their_keys[:i]) if k in taken and k in result), None)
        result.insert(result.index(before) + 1 if before else 0, key)
    lines = [taken[k] for k in result]

    if in_order:
        return [l for l in lines if l.startswith("#")] + sorted(l for l in lines if l and not l.startswith("#"))

    # Sorted tables stay sorted, whatever both sides put in the same place.
    ours_order, theirs_order = order_of(ours), order_of(theirs)
    if ours_order and theirs_order and ours_order[0] is theirs_order[0]:
        order, first = ours_order
        first = min(first, len(lines))
        if not any(r.startswith("#") or not r for r in lines[first:]):
            lines = lines[:first] + sorted(lines[first:], key=order)
    return lines


def proved_at(revision, card):
    """Whether the card's record at that commit proves every line, which is what
    made it playable there. A failed git raises: it is no answer."""
    def output(*args, none=()):
        run = subprocess.run(["git", "-c", "core.quotePath=false", *args], capture_output=True)
        if run.returncode != 0 and run.returncode not in none:
            raise RuntimeError(f"git {args[0]}: {run.stderr.decode('utf-8', 'replace').strip()}")
        return split(run.stdout.decode("utf-8"))

    # git grep: exit 1 is "no record of that card".
    reading = card_records()
    for found in output("grep", "-l", "-F", "-e", f"{card}\thash\t", revision, "--", RECORDS, none=(1,)):
        if reading.proved_card("\n".join(output("cat-file", "blob", found))) == card:
            return True
    return False


def card_records():
    """card_records.py beside this script. Loaded by path and only for a judge:
    the merge driver runs with -I, which leaves this folder off the import path."""
    path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "card_records.py")
    spec = importlib.util.spec_from_file_location("card_records", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def worse(base, ours, theirs, new, columns, judge, playable=lambda card: False):
    """The rows of new that are worse than what merging ours and theirs gives.
    For "total": each name (the first column) whose sum is above both sides'."""
    if judge == "total":
        def sums(lines):
            found = collections.Counter()
            for line in lines:
                if line and not line.startswith("#"):
                    fields = line.split("\t")
                    found[fields[0]] += int(fields[-1])
            return found

        mine, yours = sums(ours), sums(theirs)
        return [f"{name}\t{n}" for name, n in sums(new).items() if n > max(mine[name], yours[name])]
    if judge == "count":
        def bad(line, expected):
            allowed = min(int(e.split("\t")[-1]) if e else 0 for e in expected)
            return int(line.split("\t")[-1]) > allowed
    elif any(sign in judge for sign in "=!~"):
        sign = next(sign for sign in "=!~" if sign in judge)
        column, values = judge.split(sign, 1)
        column, values = int(column) - 1, values.split(",")

        def field(line):
            fields = line.split("\t")
            return fields[column] if column < len(fields) else None

        def bad(line, expected):
            value = field(line)
            if (value in values) != (sign != "!"):
                return False
            had = [field(e) for e in expected if e is not None]
            # "N=v" is a row turning into v; a new row has nothing to turn from.
            # "N~v" is an inventory of the unusual cards: no row means the usual
            # verdict, if the card was playable and so had one.
            if value in had:
                return False
            return sign == "!" or bool(had) or (sign == "~" and playable(line.split("\t")[0]))
    else:
        return []

    b, o, t = keyed(base, columns), keyed(ours, columns), keyed(theirs, columns)
    found = []
    for index, (key, line) in enumerate(keyed(new, columns).items()):
        # A comment, a blank line or the heading row.
        if not line or line.startswith("#") or (index == 0 and "!" in judge):
            continue
        was, mine, yours = b.get(key), o.get(key), t.get(key)
        expected = [yours] if mine == was else [mine] if yours == was else [mine, yours]
        if line not in expected and bad(line, expected):
            found.append(line)
    return found


def table_blobs(refs):
    """Read the existing tables in one Git process. A missing table has no rows."""
    if not refs:
        return {}
    request = "".join(f"{revision}:{path}\n" for revision, path in refs).encode("utf-8")
    raw = subprocess.run(["git", "cat-file", "--batch"], input=request,
                         capture_output=True, check=True).stdout
    blobs, offset = {}, 0
    for ref in refs:
        end = raw.index(b"\n", offset)
        header = raw[offset:end]
        offset = end + 1
        if header.endswith(b" missing"):
            blobs[ref] = []
            continue
        _, kind, length = header.split()
        size = int(length)
        if kind != b"blob" or raw[offset + size:offset + size + 1] != b"\n":
            raise ValueError(f"expected a table blob at {ref[0]}:{ref[1]}")
        try:
            blobs[ref] = split(raw[offset:offset + size].decode("utf-8"))
        except UnicodeDecodeError as error:
            raise ValueError(f"{ref[0]}:{ref[1]}: {error}") from error
        offset += size + 1
    return blobs


def report_worse(base, ours, theirs):
    proof_revisions = tuple(dict.fromkeys((theirs, base)))

    @functools.lru_cache(maxsize=None)
    def has_records(revision):
        # In the self-test both revisions are the empty tree. Skip each card's
        # git grep when that revision cannot have a record for any card.
        return bool(git("ls-tree", revision, "--", RECORDS))

    @functools.lru_cache(maxsize=None)
    def playable(card):
        # On main or at the merge base: a card only the branch plays is new.
        return any(has_records(rev) and proved_at(rev, card) for rev in proof_revisions)

    tables = []
    rows = [r for r in list_rows() if r[3] not in NOT_ROWS and r[2] != "-"]
    for path in sys.stdin.read().splitlines():
        # A table with no row columns (a list in a source file) has nothing to judge.
        row = next((r for r in rows if fnmatch.fnmatchcase(path, r[1])), None)
        if row is not None and os.path.exists(path):
            tables.append((path, int(row[2]), row[3]))

    revisions = (base, ours, theirs)
    try:
        blobs = table_blobs(dict.fromkeys((rev, path) for path, _, _ in tables for rev in revisions))
    except (OSError, subprocess.CalledProcessError, ValueError) as error:
        print(f"merge-rows --worse could not read table blobs: {error}", file=sys.stderr)
        return 3

    status = 0
    for path, columns, judge in tables:
        try:
            before, mine, yours = (blobs[rev, path] for rev in revisions)
            found = worse(before, mine, yours, split(read(path)), columns, judge, playable)
        except Exception as error:
            # Not a regression: the caller says which of the two it was (exit 3).
            traceback.print_exc()
            print(f"merge-rows --worse failed on {path}: {type(error).__name__}: {error}", file=sys.stderr)
            return 3
        for line in found:
            sys.stdout.buffer.write(f"{path}: {line}\n".encode("utf-8"))
            status = 1
    return status


def read(path):
    with open(path, encoding="utf-8", newline="") as f:
        return f.read()


def split(text):
    lines = text.replace("\r\n", "\n").split("\n")
    return lines[:-1] if lines and lines[-1] == "" else lines


def merged_text(base, ours, theirs, path):
    columns, counted = table_of(path)
    newline = "\r\n" if "\r\n" in ours else "\n"
    in_order = any(fnmatch.fnmatchcase(path.replace("\\", "/"), pattern) for pattern in SORTED)
    lines = merge(split(base), split(ours), split(theirs), columns, counted, in_order)
    return newline.join(lines) + (newline if lines else "")


def write(path, text):
    with open(path, "w", encoding="utf-8", newline="") as f:
        f.write(text)


def driver(base_path, ours_path, theirs_path, path):
    try:
        if table_of(path) is None:
            raise Conflict(path)
        write(ours_path, merged_text(read(base_path), read(ours_path), read(theirs_path), path))
        return 0
    except (Conflict, UnicodeDecodeError):
        # Git's own text merge, with its conflict markers.
        return subprocess.run(["git", "merge-file", "-L", "ours", "-L", "base", "-L", "theirs",
                               ours_path, base_path, theirs_path]).returncode


def git(*arguments):
    return subprocess.run(["git", *arguments], check=True, capture_output=True, text=True, encoding="utf-8").stdout


def resolve():
    stages = {}
    for entry in git("ls-files", "-u", "-z").split("\0"):
        if entry:
            meta, path = entry.split("\t", 1)
            stages.setdefault(path, set()).add(meta.split(" ")[2])
    left = 0
    for path, have in sorted(stages.items()):
        if table_of(path) is None:
            print(f"not a generated table, left as it is: {path}")
            left += 1
        elif have != {"1", "2", "3"}:
            print(f"added or deleted on one side, left as it is: {path}")
            left += 1
        else:
            try:
                text = merged_text(*(git("show", f":{n}:{path}") for n in "123"), path)
            except Conflict as conflict:
                print(f"both sides changed the row \"{conflict}\", regenerate it: {path}")
                left += 1
                continue
            write(path, text)
            git("add", "--", path)
            print(f"merged by row: {path}")
    if not stages:
        print("no conflicted file")
    return 1 if left else 0


def install():
    command = f'"{sys.executable}" scripts/merge-rows.py %O %A %B %P'.replace("\\", "/")
    git("config", "merge.majik-rows.name", "generated tables, merged row by row")
    git("config", "merge.majik-rows.driver", command)
    print("merge driver majik-rows installed for this clone: " + command)
    return 0


def self_test():
    def check(base, ours, theirs, expected, columns=2, counted=True, in_order=False):
        try:
            got = merge(base, ours, theirs, columns, counted, in_order)
        except Conflict:
            got = "conflict"
        assert got == expected, f"\n base   {base}\n ours   {ours}\n theirs {theirs}\n got    {got}\n wanted {expected}"

    head = "# symbol\tfile\tcount"
    a, b, c, d = "S\ta.cs\t5", "S\tb.cs\t4", "S\tc.cs\t3", "S\td.cs\t2"
    low = lambda row, n: row.rsplit("\t", 1)[0] + f"\t{n}"
    base = [head, a, b, c, d]
    # Neighbouring rows, each lowered by one side: git's text merge conflicts here.
    check(base, [head, low(a, 4), b, c, d], [head, a, low(b, 1), c, d], [head, low(a, 4), low(b, 1), c, d])
    # Neighbouring rows, each removed by one side.
    check(base, [head, b, c, d], [head, a, c, d], [head, c, d])
    # One removed, its neighbour lowered.
    check(base, [head, b, c, d], [head, a, low(b, 2), c, d], [head, low(b, 2), c, d])
    # The same row lowered by both: the lower count; removed by one: removed.
    check(base, [head, low(a, 4), b, c, d], [head, low(a, 2), b, c, d], [head, low(a, 2), b, c, d])
    check(base, [head, low(a, 4), b, c, d], [head, b, c, d], [head, b, c, d])
    # Both add a row in the same place: both, sorted.
    e, f = "S\tbb.cs\t1", "S\tba.cs\t1"
    check(base, [head, a, b, e, c, d], [head, a, b, f, c, d], [head, a, b, f, e, c, d])
    # A table of verdicts: neighbours merge, the same row changed twice does not.
    x, y = "Card A\tkept", "Card B\tkept"
    check(["card\tverdict", x, y], ["card\tverdict", "Card A\tlost", y], ["card\tverdict", x, "Card B\tlost"],
          ["card\tverdict", "Card A\tlost", "Card B\tlost"], columns=1, counted=False)
    check(["card\tverdict", x, y], ["card\tverdict", "Card A\tlost", y], ["card\tverdict", "Card A\tdiffers", y],
          "conflict", columns=1, counted=False)
    # A list of names: each side removes one, one side adds one.
    check(["# only falls", "A", "B", "C"], ["# only falls", "B", "C"], ["# only falls", "A", "C", "D"],
          ["# only falls", "C", "D"], columns=0, counted=False)
    # Numbered lines sort as numbers.
    check(["c\tl", "X\t2", "X\t10"], ["c\tl", "X\t2", "X\t3", "X\t10"], ["c\tl", "X\t2", "X\t10", "X\t11"],
          ["c\tl", "X\t2", "X\t3", "X\t10", "X\t11"], columns=2, counted=False)
    # #5828 — an exception list. Each side removes its own entry, neighbours
    # included: both stay removed, none comes back (the merge is three-way).
    listed = ["# why", "Ape\t1", "Bear\t2", "Cat\t3", "Dog\t4"]
    check(listed, ["# why", "Bear\t2", "Cat\t3", "Dog\t4"], ["# why", "Ape\t1", "Cat\t3", "Dog\t4"],
          ["# why", "Cat\t3", "Dog\t4"], columns=1, counted=False, in_order=True)
    # Each side adds to a list too short to show its order: still sorted.
    check(["# why"], ["# why", "Bear\t2"], ["# why", "Ape\t1"], ["# why", "Ape\t1", "Bear\t2"],
          columns=1, counted=False, in_order=True)
    check(["# why", "Cat\t3"], ["# why", "Cat\t3", "Dog\t4"], ["# why", "Ape\t1"], ["# why", "Ape\t1", "Dog\t4"],
          columns=1, counted=False, in_order=True)
    # The same entry changed by both, or removed by one and changed by the other, is not guessed.
    check(listed, ["# why", "Ape\t5"] + listed[2:], ["# why", "Ape\t6"] + listed[2:], "conflict",
          columns=1, counted=False, in_order=True)
    check(listed, ["# why"] + listed[2:], ["# why", "Ape\t6"] + listed[2:], "conflict",
          columns=1, counted=False, in_order=True)
    # A count with a reason beside it: the counts merge, two sides with different reasons do not.
    why = ["# why", "A.cs\told\t3"]
    check(why, ["# why", "A.cs\told\t2"], ["# why", "A.cs\told\t1"], ["# why", "A.cs\told\t1"], columns=1, in_order=True)
    check(why, ["# why", "A.cs\tmine\t3"], ["# why", "A.cs\tyours\t3"], "conflict", columns=1, in_order=True)
    check(why, ["# why", "A.cs\tmine\t3"], ["# why", "A.cs\told\t2"], "conflict", columns=1, in_order=True)
    # A list of three columns keyed by all but the last.
    check(["A\tx\t1\t9", "B\tx\t1\t9"], ["B\tx\t1\t9"], ["A\tx\t1\t9"], [], columns=3, counted=False, in_order=True)
    assert table_of("Majik.Core/BannedApiBaseline.tsv") == (2, True)
    assert table_of("Majik.Core.Api.Tests\\DeckValidation\\yawg-validation.tsv") == (2, False)
    assert table_of("README.md") is None
    # A regeneration may lower a count and prove a row, never the other way.
    def judged(judge, merged, new, columns=2):
        return worse(merged, merged, merged, new, columns, judge)

    assert judged("count", [head, a, b], [head, low(a, 4)]) == []
    assert judged("count", [head, a], [head, low(a, 6), b]) == [low(a, 6), b]
    # Each side lowered it: the merge allows the lower.
    assert worse([head, a], [head, low(a, 3)], [head, low(a, 4)], [head, low(a, 4)], 2, "count") == []
    assert worse([head, a], [head, low(a, 3)], [head, a], [head, low(a, 4)], 2, "count") == [low(a, 4)]
    # A total: uses may move between files and a new name starts at one side's
    # count, but no name may end above both sides.
    assert worse([head], [head, a], [head], [head, b], 2, "total") == []
    assert worse([head, a], [head, low(a, 3), low(b, 2)], [head, a], [head, c, d], 2, "total") == []
    assert worse([head], [head, a], [head, b], [head, a, b], 2, "total") == ["S\t9"]
    # A row only one side has stays: it is not a count of none on the other.
    check([head, a], [head, a, "T\ta.cs\t2"], [head, low(a, 4)], [head, low(a, 4), "T\ta.cs\t2"])
    proofs = ["card\tline\tproved by", "A\t1\tT.One", "B\t1\t-"]
    assert judged("3=-", proofs, ["card\tline\tproved by", "A\t1\tT.Two", "B\t1\t-"]) == []
    # A proof lost is worse; a new row with none is the guards' to judge.
    assert judged("3=-", proofs, ["card\tline\tproved by", "A\t1\t-", "C\t1\t-"]) == ["A\t1\t-"]
    verdicts = ["card\tverdict", "A\tpresent", "B\tcannot tell"]
    assert judged("2!present", verdicts, ["card\tverdict", "A\tpresent", "B\tpresent"], columns=1) == []
    assert judged("2!present", verdicts, ["card\tverdict", "A\tabsent", "B\tcannot tell"], columns=1) == ["A\tabsent"]
    assert judged("-", verdicts, ["card\tverdict", "A\tabsent"], columns=1) == []
    kept = ["# card\tverdict", "A\tkept", "B\tkept"]
    assert judged("2=differs,unmeasured", kept,
                  ["# card\tverdict", "A\tunmeasured", "B\tduration", "C\tdiffers"], columns=1) == ["A\tunmeasured"]
    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    # 356284192 — an inventory that lists only the unusual cards (#6988): a new row
    # of a card that was not playable is measured for the first time; a card that
    # was playable had the usual verdict, and a listed row may still turn worse.
    def listed_judge(path):
        row = next(r for r in list_rows() if r[1].endswith("/" + path))
        return int(row[2]), row[3]

    for name, good, bad_verdicts in (
            ("enters-trigger-inventory.tsv", "duration",
             ("differs", "no-effect", "unmeasured", "lost", "duration-exiled")),
            ("hand-choice-inventory.tsv", "-", ("unmeasured", "not-asked", "pick-ignored", "partial-reveal")),
            ("triggered-may-inventory.tsv", "permission", ("not-asked", "unmeasured"))):
        columns, judge = listed_judge(name)
        had = ["# card\tverdict", f"A\t{good}"]
        for verdict in bad_verdicts:
            added = judged(judge, had, had + [f"B\t{verdict}"], columns)
            assert added == [], f"{name}: a new row is not worse: {added}"
            known = worse(had, had, had, had + [f"B\t{verdict}"], columns, judge, lambda card: card == "B")
            assert known == [f"B\t{verdict}"], f"{name}: a playable card gaining {verdict} is worse: {known}"
            turned = judged(judge, had, ["# card\tverdict", f"A\t{verdict}"], columns)
            assert turned == [f"A\t{verdict}"], f"{name}: a row turning into {verdict} is worse: {turned}"
        usual = worse(had, had, had, had + [f"B\t{good}"], columns, judge, lambda card: True)
        assert usual == [], f"{name}: a new row with a good verdict is not worse: {usual}"
    columns, judge = listed_judge("deck-coverage.tsv")
    deck = ["deck\tlist\tcard\tcopies\tstatus", "Burn\tmain\tBolt\t4\tworks"]
    new_card = "Burn\tmain\tSpike\t4\tcannot be cast"
    assert judged(judge, deck, deck + [new_card], columns) == [new_card]
    # --worse reads every listed table without an exception: with no earlier
    # revision every row of the file is new. The tables with no row columns first,
    # and last a row that is worse, which must still be reported.
    # One file for each row of the list: a folder of records is thousands.
    firsts = (sorted(glob.glob(os.path.join(root, row[1])))[:1] for row in list_rows())
    files = sorted({os.path.relpath(found, root).replace("\\", "/") for some in firsts for found in some},
                   key=lambda path: (table_of(path) is not None, path))
    assert any(table_of(path) is None for path in files)
    coverage = "Majik.Core.Api.Tests/DeckCoverage/deck-coverage.tsv"
    files.remove(coverage)
    # The empty tree: a revision that holds no table and no record.
    none = "4b825dc642cb6eb9a060e54bf8d69288fbee4904"
    run = subprocess.run([sys.executable, os.path.abspath(__file__), "--worse", none, none, none],
                         input="\n".join(files + [coverage]), capture_output=True, text=True, encoding="utf-8", cwd=root)
    assert run.returncode == 1 and coverage + ": " in run.stdout and "Traceback" not in run.stderr, \
        f"--worse did not read every table (exit {run.returncode}):\n{run.stderr}"
    # .gitattributes and TABLES name the same files, and each names a file that exists
    # (a table renamed in one place only would silently fall back to git's text merge).
    with open(os.path.join(root, ".gitattributes"), encoding="utf-8") as f:
        attributed = {line.split()[0] for line in f if "merge=majik-rows" in line.split()[1:]}
    listed = {pattern for pattern, _, _ in TABLES}
    assert attributed == listed, f".gitattributes and TABLES differ: {sorted(attributed ^ listed)}"
    # A folder that takes one file for each branch (its README.md says so) may hold none.
    missing = sorted(pattern for pattern in listed if not glob.glob(os.path.join(root, pattern))
                     and not os.path.isfile(os.path.join(root, os.path.dirname(pattern), "README.md")))
    assert not missing, f"no such table: {missing}"
    print("merge-rows: self-test passed")
    return 0


if __name__ == "__main__":
    arguments = sys.argv[1:]
    if arguments == ["--install"]:
        sys.exit(install())
    if arguments == ["--resolve"]:
        sys.exit(resolve())
    if arguments == ["--self-test"]:
        sys.exit(self_test())
    if arguments == ["--check-lowering"]:
        sys.exit(check_lowering())
    if len(arguments) == 4 and arguments[0] == "--worse":
        sys.exit(report_worse(*arguments[1:]))
    if len(arguments) == 4:
        sys.exit(driver(*arguments))
    sys.exit(__doc__)
