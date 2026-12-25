#!/usr/bin/env python3
"""The one reading of a card's done record for the scripts (#4884).

A record is Majik.Core/CardData/Records/<card>.tsv, written by
CardRecords.Format: a header, a hash row, and one row for each printed line.
"proved by" is a comma-separated list, or "-" for a line nothing proves. This
reads it as CardRecords.Parse and Judge do, so a script and the engine agree on
which card is playable (the printed text's hash is the writer's to judge).

proved      read one record on stdin and print the card's name when it lists a
            line and every line is proved. Exit 1 when it is not a record.
--check DIR every record in the folder must be read, and written back by
            format_record as it is: the committed records are CardRecords.Format's
            own output (CardRecordGuardTests), so this fails when that drifts.
--self-test the reading's own cases.
"""

import os
import sys
import tempfile

HEADER = "card\tline\tproved by\ttext"
HASH_ROW = "hash"
UNPROVED = "-"


def proofs_of(cell):
    """The proofs a "proved by" cell names; none for an unproved line."""
    if cell == UNPROVED:
        return []
    return [proof.strip() for proof in cell.split(",") if proof.strip()]


def parse(text):
    """(card, hash, [(line number, "proved by" cell, text)]). ValueError when the
    text is not a record."""
    rows = [row for row in text.replace("\r\n", "\n").split("\n") if row]
    if len(rows) < 2 or rows[0] != HEADER:
        raise ValueError("a card record starts with the header row")
    card = digest = None
    lines = []
    for row in rows[1:]:
        cells = row.split("\t")
        if len(cells) != 4:
            raise ValueError(f"a card record row has four columns: {row!r}")
        if card is None:
            card = cells[0]
        if cells[0] != card:
            raise ValueError(f"a card record is of one card: {card!r} and {cells[0]!r}")
        if cells[1] == HASH_ROW:
            digest = cells[2]
        elif cells[1].isdigit():
            lines.append((int(cells[1]), cells[2], cells[3]))
        else:
            raise ValueError(f"a card record line has a number: {row!r}")
    if card is None or digest is None:
        raise ValueError("a card record names its card and its hash")
    return card, digest, lines


def format_record(card, digest, lines):
    """The record as CardRecords.Format writes it."""
    rows = [HEADER, f"{card}\t{HASH_ROW}\t{digest}\t"]
    for number, cell, text in lines:
        proved_by = ", ".join(proofs_of(cell)) or UNPROVED
        rows.append(f"{card}\t{number}\t{proved_by}\t{text}")
    return "".join(row + "\n" for row in rows)


def proved_card(text):
    """The card's name when its record proves every line it lists, else None."""
    card, _, lines = parse(text)
    return card if lines and all(proofs_of(cell) for _, cell, _ in lines) else None


def check(folder):
    """The records of the folder that are not as format_record writes them."""
    bad, found = [], 0
    for name in sorted(os.listdir(folder)):
        if not name.endswith(".tsv"):
            continue
        found += 1
        with open(os.path.join(folder, name), "rb") as f:
            raw = f.read()
        try:
            text = raw.decode("utf-8")
            if format_record(*parse(text)) != text.replace("\r\n", "\n"):
                bad.append(f"{name}: not as CardRecords.Format writes it")
        except ValueError as error:
            bad.append(f"{name}: {error}")
    if not found:
        bad.append(f"{folder}: no record")
    return bad


def self_test():
    record = lambda *cells: format_record("A Card", "0f", [(i, cell, "Text") for i, cell in enumerate(cells)])
    assert record("-", "family:a") == HEADER + "\nA Card\thash\t0f\t\nA Card\t0\t-\tText\nA Card\t1\tfamily:a\tText\n"
    assert proved_card(record("family:a", "T.One, T.Two")) == "A Card"
    for unproved in (record("-"), record("family:a", "-"), record()):
        assert proved_card(unproved) is None, unproved
    assert proved_card(record("family:a").replace("\n", "\r\n")) == "A Card"
    # An empty cell proves nothing, as CardRecords.Parse reads it.
    assert proved_card(HEADER + "\nA\thash\t0\t\nA\t0\t\tText\n") is None
    for broken in ("", "card\tline\tproof\nA\thash\t0\t\n", HEADER + "\nA\t0\tT.One\tText\n",
                   HEADER + "\nA\thash\t0\t\nA\t0\tT.One\n", HEADER + "\nA\thash\t0\t\nB\t0\t-\tText\n",
                   HEADER + "\nA\thash\t0\t\nA\tline\t-\tText\n"):
        try:
            parse(broken)
        except ValueError:
            continue
        raise AssertionError(f"read as a record: {broken!r}")
    with tempfile.TemporaryDirectory() as folder:
        assert check(folder), "an empty folder passes no check"
        path = os.path.join(folder, "a.tsv")
        for text, ok in ((record("family:a", "-"), True), (record("-").replace("\t-\t", "\t\t"), False),
                         (record("-").replace(HEADER, HEADER + "\tnew"), False)):
            with open(path, "w", encoding="utf-8", newline="") as f:
                f.write(text)
            assert (not check(folder)) == ok, text
    print("card_records: self-test passed")
    return 0


def main(argv):
    if argv == ["--self-test"]:
        return self_test()
    if len(argv) == 2 and argv[0] == "--check":
        bad = check(argv[1])
        for problem in bad[:20]:
            print(problem, file=sys.stderr)
        return 1 if bad else 0
    if argv == ["proved"]:
        raw = sys.stdin.buffer.read()
        # No record at that revision: the caller's git says so by its own status.
        if not raw:
            return 0
        try:
            card = proved_card(raw.decode("utf-8"))
        except ValueError as error:
            print(f"card_records: {error}", file=sys.stderr)
            return 1
        # Bytes: Windows would write CRLF, and the name is compared as it is.
        if card:
            sys.stdout.buffer.write(f"{card}\n".encode("utf-8"))
        return 0
    print(__doc__, file=sys.stderr)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
