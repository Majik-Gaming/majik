#!/usr/bin/env python3
"""Rehome counted sizes and pump inventories, or map old changes to their new rows."""

import argparse
from collections import Counter, defaultdict
import hashlib
import json
from pathlib import Path
import re
import subprocess
import sys

API = "Majik.Core.Api.Tests"
COUNTS = f"{API}/DeckCardBehaviour/CountedAmountsInAGameTests.cs"
PUMP = f"{API}/Families/PumpUntilEndOfTurnProofTests"
TABLE = f"{API}/Fixtures/guard-expectations.tsv"
CLAIMS = {
    "Expected": ("", "enters"),
    "ExpectedTeam": (".Activations", "team"),
    "ExpectedLimited": (".Activations", "limited-self"),
    "ExpectedTeamSpells": (".Spells", "spell-team"),
    "ExpectedTrampleSpells": (".Spells", "spell-trample"),
    "ExpectedFirstStrikeSpells": (".Spells", "spell-first-strike"),
}
READINGS = {
    "Team": "team", "LimitedSelf": "limited-self", "SpellTeam": "spell-team",
    "SpellTrample": "spell-trample", "SpellFirstStrike": "spell-first-strike", "SpellGrant": "spell-grant",
}
READ_ASSERTION = '''        foreach (var partition in new[] { Team, LimitedSelf, SpellTeam, SpellTrample, SpellFirstStrike, SpellGrant })
        {
            var group = "pump.read." + partition;
            var expected = GuardExpectations.Rows(group).Select(row =>
            {
                var (card, line) = GuardExpectations.PrintedLineKey(row.Key);
                return (Card: card, Line: line, Text: row.Value.GetString()!);
            }).ToArray();
            var actual = readings.Where(c => PumpUntilEndOfTurnProof.Partition(c.Reading!) == partition)
                .Select(c => (Card: c.Card.Name, Line: c.Line.Number, Text: c.Line.RecordText)).ToArray();
            var format = GuardExpectations.Format(group,
                """pump.read.spell-team | ["Charge",1] | "Creatures you control get +1/+1 until end of turn." """);
            actual.Should().HaveCount(expected.Length, "{0}", format);
            actual.Should().BeEquivalentTo(expected, "{0}", format);
        }'''
STRING = r'"(?:[^"\\]|\\.)*"'


def compact(value):
    return json.dumps(value, ensure_ascii=False, separators=(",", ":"))


def git(*args):
    return subprocess.check_output(["git", *args]).decode("utf-8")


def one(pattern, source):
    matches = list(re.finditer(pattern, source, re.MULTILINE))
    if len(matches) != 1:
        raise ValueError(f"expected one source span for {pattern}, got {len(matches)}")
    return matches[0]


def mapping(path, source, member, match, replacement, rows):
    old = match[0]
    return {
        "path": path, "member": member, "old": old,
        "sha256": hashlib.sha256(old.encode("utf-8")).hexdigest(),
        "preceding": source[:match.start()].splitlines()[-2:],
        "following": source[match.end():].splitlines()[1:3],
        "destination": TABLE, "replacement": replacement, "rows": rows,
    }


def sizes(source):
    match = one(r"^    private static readonly Dictionary<.*> Sizes = new\(StringComparer.Ordinal\)\n"
                r"    \{\n([\s\S]*?)^    \};", source)
    rows = []
    section = None
    for line in match[1].splitlines():
        line = line.strip()
        if not line:
            continue
        if line.startswith("//"):
            section = line[2:].strip()
            continue
        entry = re.fullmatch(rf"\[({STRING})\] = \((-?\d+), (-?\d+)\),\s*(?://\s*(.+))?", line)
        if not entry:
            raise ValueError(f"unrecognized size entry: {line}")
        name, power, toughness, reason = entry.groups()
        row = ("counted.size", json.loads(name), compact([int(power), int(toughness)]))
        # Keep the original heading as a reason as well, so its scope survives sorting.
        reasons = [part for part in (section, reason) if part]
        rows.append((*row, " ".join(reasons)) if reasons else row)
    replacement = (
        "    private static readonly IReadOnlyDictionary<string, (int Power, int Toughness)> Sizes =\n"
        '        GuardExpectations.Rows("counted.size")\n'
        "            // OfOrFirst uses the first card when a filtered run lists none of these cards.\n"
        f"            .OrderBy(row => row.Key != {compact(rows[0][1])})\n"
        "            .ToDictionary(row => row.Key,\n"
        "                row => (row.Value[0].GetInt32(), row.Value[1].GetInt32()), StringComparer.Ordinal);")
    return mapping(COUNTS, source, "Sizes", match, replacement, rows)


def names(body, constants):
    result = []
    body = re.sub(r"(?m)^[ \t]*//[^\n]*", "", body)
    while body := body.lstrip():
        token = re.match(rf"({STRING}|\w+)\s*(?:,|$)", body)
        if not token:
            raise ValueError(f"unrecognized claim entry: {body[:100]}")
        value = token[1]
        result.append(json.loads(value) if value.startswith('"') else constants[value])
        body = body[token.end():]
    return result


def pump_claims(sources):
    constants = {
        key: json.loads(value)
        for source in sources.values()
        for key, value in re.findall(rf"\bconst string (\w+) = ({STRING});", source)
    }
    path = PUMP + ".cs"
    source = sources[path]
    for member, (suffix, partition) in CLAIMS.items():
        member_path = PUMP + suffix + ".cs"
        member_source = sources[member_path]
        original = one(rf"^    private static readonly string\[\] {member} =\s*\[([\s\S]*?)\];", member_source)
        cards = names(original[1], constants)
        extras = []
        if member in ("ExpectedTeam", "ExpectedLimited"):
            assertion = one(
                rf"^        claims\[(\w+)\]\.Should\(\)\.BeEquivalentTo\({member}\.Concat\(\s*"
                r"new\[\] \{([\s\S]*?)\}\s*\)\s*(\.Union\(generatedTeam\))?\);",
                source)
            extras = names(assertion[2], constants)
            suffix = assertion[3] or ""
            yield mapping(path, source, f"{member} assertion", assertion,
                          f"        claims[{assertion[1]}].Should().BeEquivalentTo({member}{suffix});", [])
        # Current checks use the concatenation as a whole. The reversible map retains both old spans.
        group = "pump.claim." + partition
        rows = [(group, name, str(count)) for name, count in Counter(cards + extras).items()]
        replacement = f'    private static readonly string[] {member} = GuardExpectations.ClaimCards("{group}");'
        yield mapping(member_path, member_source, member, original, replacement, rows)


def reading_rows(receipt, ref):
    manifest = json.loads((receipt / "receipt.json").read_text(encoding="utf-8"))
    if manifest["group"] != "counts" or manifest["ref"] != git("rev-parse", ref).strip():
        raise ValueError("the counts receipt must come from the source revision being migrated")
    result = defaultdict(list)
    for line in (receipt / f"{API}.probe.jsonl").read_text(encoding="utf-8").splitlines():
        owner, kind, payload = json.loads(line)
        if owner != "PumpUntilEndOfTurnProofTests" or kind != "reading":
            continue
        entry, = payload
        partition = entry["Partition"]
        result[partition].append(("pump.read." + partition, compact([entry["Card"], entry["Number"]]),
                                  compact(entry["RecordText"])))
    return result


def pump_readings(source, readings):
    path = PUMP + ".cs"
    for member, partition in READINGS.items():
        original = one(
            rf"^        readings\.Count\(c => PumpUntilEndOfTurnProof\.Partition\(c\.Reading!\) == {member}\)"
            r"\.Should\(\)\.Be\((\d+)\);", source)
        rows = readings[partition]
        if len(rows) != int(original[1]):
            raise ValueError(f"{member}: the old assertion expected {original[1]} readings, receipt has {len(rows)}")
        replacement = READ_ASSERTION if member == "Team" else ""
        yield mapping(path, source, f"{member} reading count", original, replacement, rows)


def render(rows):
    keys = [row[:2] for row in rows]
    if len(set(keys)) != len(keys) or any(not field or any(c in field for c in "\t\n\r") for row in rows for field in row):
        raise ValueError(f"{TABLE}: duplicate keys or invalid fields")
    return "".join("\t".join(row) + "\n" for row in sorted(rows))


def apply(sources, edits):
    previous = Path(TABLE).read_text(encoding="utf-8").splitlines()
    comments = "".join(line + "\n" for line in previous if line.startswith("#"))
    rows = [tuple(line.split("\t")) for line in previous if line and not line.startswith("#")]
    if any(group.startswith(("counted.", "pump.")) for group, *_ in rows):
        raise ValueError(f"{TABLE} already holds counted or pump rows")
    table = comments + render(rows + [tuple(row) for edit in edits for row in edit["rows"]])
    for edit in edits:
        path, old, replacement = (edit[field] for field in ("path", "old", "replacement"))
        if sources[path].count(old) != 1:
            raise ValueError(f"{path}/{edit['member']}: old span is no longer unique")
        # Remove the whole old count line. The checked-in assertion uses the new groups.
        sources[path] = sources[path].replace(old if replacement else old + "\n", replacement, 1)
    for path, source in {**sources, TABLE: table}.items():
        Path(path).write_text(source, encoding="utf-8", newline="\n")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--apply", action="store_true")
    mode.add_argument("--mapping", metavar="REF")
    parser.add_argument("--receipt", type=Path, help="counts receipt of the old revision (required for extraction)")
    args = parser.parse_args()
    if args.apply and not args.receipt:
        parser.error("--apply requires the original, passing --receipt")
    sys.stdout.reconfigure(encoding="utf-8")
    paths = [COUNTS, *(PUMP + suffix + ".cs" for suffix in ("", ".Activations", ".Spells"))]
    sources = {path: git("show", f"{args.mapping}:{path}") if args.mapping
               else Path(path).read_text(encoding="utf-8") for path in paths}
    edits = [sizes(sources[COUNTS]), *pump_claims(sources)]
    if args.receipt:
        edits.extend(pump_readings(sources[PUMP + ".cs"], reading_rows(args.receipt, args.mapping or "HEAD")))
    if args.apply:
        apply(sources, edits)
    else:
        for edit in edits:
            print(compact(edit))


if __name__ == "__main__":
    try:
        main()
    except (ValueError, KeyError, OSError, subprocess.SubprocessError) as error:
        sys.exit(f"move-count-expectations: {error}")
