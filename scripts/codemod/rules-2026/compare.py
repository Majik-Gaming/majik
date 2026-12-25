"""Compare two local CR editions. Only numbers leave this process."""
import argparse
import re
from collections import defaultdict
from pathlib import Path

HERE = Path(__file__).parent


def edition(path):
    result = {}
    for line in path.read_text(encoding="utf-8-sig").splitlines():
        if match := re.fullmatch(r"([1-9]\d\d(?:\.\d+[a-z]*)?)\.?\s+(.+)", line):
            number, wording = match.groups()
            result[number] = wording.strip()  # body supersedes contents
    return result


def compare(old, new, reviewed):
    # Match unchanged numbers first. A repeated sentence in a different section
    # is not evidence that the rule moved (e.g. 107.15a and 714.2b).
    changed = {n for n in old if old[n] != new.get(n)}
    by_text = defaultdict(list)
    for n in new:
        if old.get(n) != new[n]:
            by_text[new[n]].append(n)
    result = {}
    for n in old:
        if n not in changed:
            continue
        matches = by_text[old[n]]
        if len(matches) == 1:
            result[n] = matches[0]
        else:
            target = reviewed.pop(n, None)
            if target not in new and target != "removed" or matches and target not in matches:
                raise ValueError(f"review {n}, exact candidates {matches}")
            result[n] = target
    if reviewed:
        raise ValueError(f"unused judgements: {list(reviewed)}")
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("old", type=Path)
    parser.add_argument("new", type=Path)
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()
    old, new = edition(args.old), edition(args.new)
    if sum("." in n for n in old) != 3109 or sum("." in n for n in new) != 3183:
        parser.error("expected the November 2025 and November 2026 editions, in that order")
    reviewed = dict(line.split() for line in (HERE / "reviewed.tsv").read_text().splitlines())
    changes = compare(old, new, reviewed)
    output = HERE / "moves.tsv"
    body = "".join(f"{n}\t{t}\n" for n, t in changes.items() if n != t)
    if args.check:
        if output.read_text() != body:
            parser.error("moves.tsv is stale")
    else:
        output.write_text(body, encoding="ascii", newline="\n")
    print(f"{len(changes)} changed entries including sections, {len(body.splitlines())} moves/removals")


if __name__ == "__main__":
    main()
