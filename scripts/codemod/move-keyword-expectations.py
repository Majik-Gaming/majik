#!/usr/bin/env python3
"""Extract keyword membership, or emit reversible mappings of the old initializers."""

import argparse
from dataclasses import dataclass
import hashlib
import json
from pathlib import Path
import re
import subprocess
import sys

ENFORCEMENT = "Majik.Core/Abilities/KeywordEnforcement.cs"
CONSTRUCTED = "Majik.Core.Api.Tests/DoneRecords/ConstructedTriggers.cs"
ENFORCEMENT_TABLE = "Majik.Core/Abilities/keyword-enforcement.tsv"
GUARD_TABLE = "Majik.Core.Api.Tests/Fixtures/guard-expectations.tsv"
STRING = r'"(?:[^"\\]|\\.)*"'
NAME = rf'{STRING}|(?:\w+\.)+\w+'
SPREAD = ".. KeywordTriggers.Names.Order(StringComparer.Ordinal)"
GROUPS = {
    "OtherTriggeredKeywords": "constructed.trigger",
    "LaterKeywords": "constructed.later",
    "BattlefieldActivations": "constructed.activation",
}


def git(*args):
    return subprocess.check_output(["git", *args]).decode("utf-8")


class Sources:
    def __init__(self, ref=None):
        self.ref = ref
        paths = (git("ls-tree", "-r", "--name-only", ref, "Majik.Core").splitlines() if ref
                 else (file.as_posix() for file in Path("Majik.Core").rglob("*.cs")))
        self.files = {}
        for path in paths:
            self.files.setdefault(Path(path).stem, []).append(path)

    def read(self, path):
        if self.ref:
            return git("show", f"{self.ref}:{path}")
        return Path(path).read_text(encoding="utf-8")

    def keyword(self, token):
        if token.startswith('"'):
            return json.loads(token)
        *_, owner, name = token.split(".")
        return self.constant(owner, name)

    def constant(self, owner, name):
        pattern = rf'\bconst string {name} = ({STRING});'
        matches = [match for path in self.files.get(owner, ())
                   for match in re.findall(pattern, self.read(path))]
        if len(matches) != 1:
            raise ValueError(f"expected one constant for {owner}.{name}, got {len(matches)}")
        return json.loads(matches[0])


@dataclass
class Edit:
    member: str
    start: int
    end: int
    replacement: str
    table: str
    rows: list
    derived: str | None = None

    def mapping(self, path, source):
        old = source[self.start:self.end]
        return {
            "path": path, "member": self.member, "old": old,
            "sha256": hashlib.sha256(old.encode("utf-8")).hexdigest(),
            "preceding": source[:self.start].splitlines()[-2:],
            "following": source[self.end:].splitlines()[1:3],
            "destination": self.table, "replacement": self.replacement,
            "rows": self.rows, "derived": self.derived,
        }


def initializer(source, member):
    pattern = rf"(?m)^    (?:public|private) static readonly [^\n]+ {member} = [^\n]*\n    \{{\n(.*?)\n    \}};"
    match = re.search(pattern, source, re.DOTALL)
    if not match:
        raise ValueError(f"missing initializer for {member}")
    return match


def entries(body, pattern):
    """Consume the whole initializer so new syntax cannot silently drop an entry."""
    body = re.sub(r"(?m)^[ \t]*//[^\n]*", "", body)
    while body := body.lstrip():
        match = re.match(rf"(?:{pattern})\s*(?:,|$)", body)
        if not match:
            raise ValueError(f"unrecognized keyword entry: {body[:100]!r}")
        yield match
        body = body[match.end():]


def convert(path, source, sources):
    if path == ENFORCEMENT:
        match = initializer(source, "Rows")
        order = []
        rows = []
        derived = None
        for row in entries(match[1], r"\[(\w+)\]\s*=\s*\[([^]]*)\]"):
            mechanism = row[1]
            order.append(mechanism)
            has_prefix = row[2].lstrip().startswith(SPREAD + ",")
            if has_prefix:
                if mechanism != "BinderTrigger" or derived:
                    raise ValueError("the derived prefix must occur once in BinderTrigger")
                derived = SPREAD
            body = row[2].lstrip()[len(SPREAD) + 1:] if has_prefix else row[2]
            value = sources.constant("KeywordEnforcement", mechanism)
            for rank, keyword in enumerate(entries(body, rf"({NAME})"), 1):
                rows.append((sources.keyword(keyword[1]), value, str(rank * 10)))
        # Mechanisms and Rows have different enumeration orders.
        order_lines = ["        " + ", ".join(order[i:i + 5]) + "," for i in range(0, len(order), 5)]
        replacement = (
            "    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Rows = LoadRows();\n\n"
            "    private static string[] MechanismsInRowOrder() =>\n"
            "    [\n" + "\n".join(order_lines) + "\n    ];"
        )
        yield Edit("Rows", *match.span(), replacement, ENFORCEMENT_TABLE, rows, derived)
    else:
        for member, group in GROUPS.items():
            old_member = member
            if member == "OtherTriggeredKeywords" and " OtherTriggeredKeywords = " not in source:
                old_member = "Triggering"  # historical heads before KeywordTriggers.Has
            match = initializer(source, old_member)
            if member == "LaterKeywords":
                rows = [(group, json.loads(row[1]), "null", json.loads(row[2]))
                        for row in entries(match[1], rf"\[({STRING})\] = ({STRING})")]
                value_type = "IReadOnlyDictionary<string, string>"
                reader = f'GuardExpectations.Reasons("{group}", comparer: StringComparer.OrdinalIgnoreCase)'
            else:
                rows = [(group, sources.keyword(row[1]), "true")
                        for row in entries(match[1], rf"({NAME})")]
                value_type = "IReadOnlySet<string>"
                reader = f'GuardExpectations.Membership("{group}", StringComparer.OrdinalIgnoreCase)'
            replacement = f"    private static readonly {value_type} {member} =\n        {reader};"
            if old_member == "Triggering":
                # Give the historical check the same call site as the newer check,
                # keeping each revision's own trigger membership.
                replacement += "\n\n    private static bool IsTriggering(string keyword) => OtherTriggeredKeywords.Contains(keyword);"
            yield Edit(old_member, *match.span(), replacement, GUARD_TABLE, rows)
            if old_member == "Triggering":
                for call in re.finditer(r"(?m)^ +[^\n]*\bTriggering\.Contains\([^\n]+$", source):
                    replacement = call[0].replace("Triggering.Contains(", "IsTriggering(")
                    yield Edit("Triggering call", *call.span(), replacement, "IsTriggering", [])


def table_lines(rows, key_columns):
    keys = [tuple(field.casefold() for field in row[:key_columns]) for row in rows]
    if len(set(keys)) != len(keys):
        raise ValueError("duplicate keyword table key")
    if any(not field or "\t" in field or "\n" in field or "\r" in field for row in rows for field in row):
        raise ValueError("keyword table field cannot be empty or contain a tab or newline")
    return "".join("\t".join(row) + "\n" for row in sorted(rows))


def extract(sources):
    rewrites = {}
    mappings = []
    for path in (ENFORCEMENT, CONSTRUCTED):
        source = sources.read(path)
        edits = sorted(convert(path, source, sources), key=lambda edit: edit.start)
        mappings.extend(edit.mapping(path, source) for edit in edits)
        for edit in reversed(edits):
            source = source[:edit.start] + edit.replacement + source[edit.end:]
        rewrites[path] = source
    return rewrites, mappings


def apply(sources, rewrites, mappings):
    if not mappings[0]["derived"] or mappings[1]["member"] != "OtherTriggeredKeywords":
        raise ValueError("use a base with the derived trigger prefix and independent trigger exceptions")
    production, *guard = mappings
    existing = sources.read(GUARD_TABLE)
    if any(line.split("\t", 1)[0] in GROUPS.values() for line in existing.splitlines()):
        raise ValueError(f"{GUARD_TABLE} already contains constructed groups")
    comments = "".join(line + "\n" for line in existing.splitlines() if line.startswith("#"))
    previous = [tuple(line.split("\t")) for line in existing.splitlines() if line and not line.startswith("#")]
    rewrites[GUARD_TABLE] = comments + table_lines(previous + [row for edit in guard for row in edit["rows"]], 2)
    rewrites[ENFORCEMENT_TABLE] = (
        "# Keyword, mechanism, order within the mechanism (ties use ordinal keyword order).\n"
        + table_lines(production["rows"], 1)
    )
    for path, source in rewrites.items():
        Path(path).write_text(source, encoding="utf-8", newline="\n")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--apply", action="store_true", help="extract the initializers in the current checkout")
    mode.add_argument("--mapping", metavar="REF", help="emit source spans, replacements and rows for REF")
    args = parser.parse_args()
    sys.stdout.reconfigure(encoding="utf-8")
    sources = Sources(args.mapping)
    rewrites, mappings = extract(sources)
    if args.apply:
        apply(sources, rewrites, mappings)
    else:
        for mapping in mappings:
            print(json.dumps(mapping, ensure_ascii=False, separators=(",", ":")))


if __name__ == "__main__":
    try:
        main()
    except (ValueError, OSError, subprocess.SubprocessError) as error:
        sys.exit(f"move-keyword-expectations: {error}")
