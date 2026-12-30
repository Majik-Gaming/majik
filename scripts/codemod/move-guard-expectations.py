#!/usr/bin/env python3
"""Move the handwritten guard expectations, or record a reversible historical mapping."""

import argparse
import hashlib
import json
from pathlib import Path
import re
import subprocess
import sys

API = "Majik.Core.Api.Tests"
TAP = f"{API}/TapCostClassGuardTests.cs"
UNBUILT = f"{API}/DoneRecords/UnbuiltLineGuardTests.cs"
UNPROVEN = f"{API}/DeckValidation/UnprovenKeywordsGuardTests.cs"
PARTIAL = "Majik.Core.Tests/CardData/SpellTemplates/PartialTemplateBindsTests.cs"
TABLE = f"{API}/Fixtures/guard-expectations.tsv"
RETIRED = str(Path(PARTIAL).with_name("retired-lossy.tsv").as_posix())
PATHS = (TAP, UNBUILT, UNPROVEN, PARTIAL)
STRING = r'"(?:[^"\\]|\\.)*"'
BOARD = rf'(?:\[(?:(?:\s|,)*{STRING})*\s*\]|\[\.\. Enumerable\.Repeat\({STRING}, \d+\)\]|null)'
BOARD_ROW = re.compile(
    rf'new\(({STRING}),\s*({BOARD}),\s*({BOARD})'
    r'(?:, ZoneType\.(\w+))?(?:, CreatureDied: (true|false))?\),'
)
REASON_ROW = re.compile(rf"\[({STRING})\] = ({STRING}),")
REPEAT = re.compile(rf"\[\.\. Enumerable\.Repeat\(({STRING}), (\d+)\)\]")


def compact(value):
    return json.dumps(value, ensure_ascii=False, separators=(",", ":"))


def entries(text, pattern):
    """Require a complete parse so an unfamiliar initializer cannot drop an entry."""
    while text := text.lstrip():
        if text.startswith("//"):
            text = text.partition("\n")[2]
            continue
        match = pattern.match(text)
        if not match:
            raise ValueError(f"unrecognized guard initializer: {text[:120]!r}")
        yield match
        text = text[match.end():]


def split_member(text, member, dictionary=False):
    assignment = re.search(rf"(?m)^( +)[^\n]*\b{member}\s*=\s*", text)
    if not assignment:
        raise ValueError(f"could not locate {member}")
    if dictionary:
        opener = re.match(r"new\(StringComparer.Ordinal\)\s*\{", text[assignment.end():])
        if not opener:
            raise ValueError(f"unexpected dictionary initializer for {member}")
        start = assignment.end() + opener.end()
        end = re.compile(r"(?m)^ +\};").search(text, start)
    else:
        start = assignment.end() + 1
        if text[start - 1] != "[":
            raise ValueError(f"unrecognized list for {member}")
        end = re.compile(r"\];").search(text, start)
    if not end:
        raise ValueError(f"unclosed initializer for {member}")
    return assignment.start(), end.end(), text[start:end.start()]


def decode_board(value):
    if repeat := REPEAT.fullmatch(value):
        return [json.loads(repeat[1])] * int(repeat[2])
    return json.loads(value)


def list_values(text):
    values = [json.loads(match[1]) for match in entries(text, re.compile(rf"({STRING})\s*(?:,|$)"))]
    if len(set(values)) != len(values):
        raise ValueError("duplicate name")
    return values


def convert(path, source):
    """Yield nonoverlapping edits and their row mappings."""
    if path == TAP:
        for member in ("Activated", "Mana"):
            start, end, body = split_member(source, member)
            if member == "Activated":
                derived = re.match(r"\s*\.\. ((?:TapAndUntapBoards|PrintedTapCostBoards)\(\)),", body)
                if not derived:
                    raise ValueError("expected derived activation boards first")
                body = body[derived.end():]
            group = f"tap.{member.lower()}"
            rows = []
            for order, row in enumerate(entries(body, BOARD_ROW), 1):
                name, payable, short, zone, died = row.groups()
                rows.append((group, json.loads(name), compact([
                    decode_board(payable), decode_board(short), zone or "Battlefield", died == "true", order * 10
                ])))
            boards = f'FixtureBoards("{group}")'
            replacement = f"    private static readonly TapCard[] {member} = " + (
                f"[.. {derived[1]}, .. {boards}];" if member == "Activated" else f"{boards};")
            yield member, start, end, replacement, TABLE, rows
        start, end, body = split_member(source, "SpellCosts")
        yield "SpellCosts", start, end, "", "HasSpellTapCost", list_values(body)
    elif path in (UNBUILT, UNPROVEN):
        members = (("ReadAnotherWay", "unbuilt.read"),) if path == UNBUILT else (
            ("KnownOnValidatedDecks", "unproven.deck"), ("CastOptionOnASpellWithNoDefinition", "unproven.cast"))
        for member, group in members:
            start, end, body = split_member(source, member, dictionary=True)
            rows = []
            for row in entries(body, REASON_ROW):
                key = json.loads(row[1])
                if group == "unproven.deck":
                    parts = key.split("|")
                    if len(parts) != 2 or not all(part.strip() for part in parts):
                        raise ValueError(f"invalid deck exception key: {key}")
                    key = compact(parts)
                rows.append((group, key, "null", json.loads(row[2])))
            decoder = ", DeckKey" if group == "unproven.deck" else ""
            replacement = (f"    private static readonly IReadOnlyDictionary<string, string> {member} =\n"
                           f'        GuardExpectations.Reasons("{group}"{decoder});')
            yield member, start, end, replacement, TABLE, rows
        if path == UNBUILT:
            start, end, body = split_member(source, "BareKeywords")
            replacement = (
                "    private static readonly string[] BareKeywords =\n    [\n"
                + "".join(f"        {compact(word)},\n" for word in sorted(list_values(body))) + "    ];")
            yield "BareKeywords", start, end, replacement, "BareKeywords", list_values(body)
    elif path == PARTIAL:
        start, end, body = split_member(source, "retiredLossyBindings")
        yield "retiredLossyBindings", start, end, "        var retiredLossyBindings = RetiredLossyBindings();", RETIRED, [
            (name,) for name in list_values(body)
        ]


def mapping(source, file, edit):
    member, start, end, replacement, destination, keys = edit
    old = source[start:end]
    return {
        "path": file, "member": member, "old": old, "sha256": hashlib.sha256(old.encode("utf-8")).hexdigest(),
        "preceding": source[:start].splitlines()[-2:], "following": source[end:].splitlines()[1:3],
        "destination": destination, "replacement": replacement, "rows": keys,
    }


def table_text(path, rows, columns):
    keys = [row[:columns] for row in rows]
    if len(keys) != len(set(keys)):
        raise ValueError(f"{path}: duplicate key")
    return "".join("\t".join(row) + "\n" for row in sorted(rows))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--apply", action="store_true", help="extract from the current checkout")
    mode.add_argument("--mapping", metavar="REF", help="emit source spans, replacement and row mapping for REF")
    args = parser.parse_args()
    sys.stdout.reconfigure(encoding="utf-8")
    rewrites = {}
    tables = {TABLE: [], RETIRED: []}
    for file in PATHS:
        if args.mapping:
            source = subprocess.check_output(["git", "show", f"{args.mapping}:{file}"]).decode("utf-8")
        else:
            source = Path(file).read_text(encoding="utf-8")
        edits = sorted(convert(file, source), key=lambda edit: edit[1])
        if args.mapping:
            for edit in edits:
                print(compact(mapping(source, file, edit)))
        else:
            for _, start, end, replacement, destination, rows in reversed(edits):
                source = source[:start] + replacement + source[end:]
                if destination in tables:
                    tables[destination].extend(rows)
            rewrites[file] = source
    if args.apply:
        rewrites.update({path: table_text(path, rows, 2 if path == TABLE else 1)
                         for path, rows in tables.items()})
        for path, source in rewrites.items():
            Path(path).parent.mkdir(parents=True, exist_ok=True)
            Path(path).write_text(source, encoding="utf-8", newline="\n")


if __name__ == "__main__":
    main()
