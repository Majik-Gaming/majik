#!/usr/bin/env python3
"""Publish the rules map changes from an API test shard, or print them locally."""

import argparse
import io
import os
import pathlib
import sys
import tempfile


def describe(row):
    kind, rule, old_status, new_status, old_mechanism, new_mechanism, old_owner, new_owner = row.split("\t")
    line = f"{kind} {rule}: {old_status} -> {new_status}"
    if old_mechanism != new_mechanism:
        line += f" | mechanism: {old_mechanism or '—'} -> {new_mechanism or '—'}"
    if old_owner != new_owner:
        line += f" | owner: {old_owner or '—'} -> {new_owner or '—'}"
    return line


def escape(message):
    return message.replace("%", "%25").replace("\r", "%0D").replace("\n", "%0A")


def publish(changes, summary, output):
    if not changes.is_file():
        return
    header, *rows = changes.read_text(encoding="utf-8").splitlines()
    lines = [describe(row) for row in rows]
    if not lines:
        lines = [header.removeprefix("# ") if header.startswith("# ") else "No rule changed."]

    if summary is None:
        print("\n".join(lines), file=output)
        return

    with summary.open("a", encoding="utf-8") as report:
        report.write("\n## Rules map\n\n")
        report.writelines(f"    {line}\n" for line in lines)
    excerpt = lines[:40]
    if len(lines) > len(excerpt):
        excerpt.append(f"and {len(lines) - len(excerpt)} more")
    level = "warning" if any(line.startswith("LOST ") for line in lines) else "notice"
    message = escape("\n".join(excerpt))
    print(f"::{level} title=Rules map::{message}", file=output)


def self_test():
    with tempfile.TemporaryDirectory() as directory:
        changes = pathlib.Path(directory) / "changes.tsv"
        summary = pathlib.Path(directory) / "summary.md"
        output = io.StringIO()
        publish(changes, summary, output)
        assert output.getvalue() == "" and not summary.exists()

        changes.write_text("header\n", encoding="utf-8")
        publish(changes, summary, output)
        assert output.getvalue() == "::notice title=Rules map::No rule changed.\n"

        changes.write_text(
            "header\nLOST\t100.1\timplemented\tnot started\tA%\t\t\t\n"
            + "".join(f"GAINED\t101.{i}\tnot started\timplemented\t\tB\t\t\n" for i in range(40)),
            encoding="utf-8",
        )
        output = io.StringIO()
        publish(changes, summary, output)
        annotation = output.getvalue()
        assert annotation.startswith("::warning title=Rules map::LOST 100.1:")
        assert "A%25" in annotation and "%0A" in annotation and escape("\r\n") == "%0D%0A"
        assert annotation.count("GAINED ") == 39 and annotation.endswith("and 1 more\n")
        assert "GAINED 101.39:" in summary.read_text(encoding="utf-8")

        changes.write_text("# not compared (MAJIK_RATCHET_BASE=none)\n", encoding="utf-8")
        output = io.StringIO()
        publish(changes, None, output)
        assert output.getvalue() == "not compared (MAJIK_RATCHET_BASE=none)\n"
    print("ci-rules-map: every check passed")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("changes", type=pathlib.Path, nargs="?")
    parser.add_argument("--plain", action="store_true")
    parser.add_argument("--self-test", action="store_true")
    args = parser.parse_args()
    if args.self_test:
        self_test()
    elif args.changes:
        summary = None if args.plain else pathlib.Path(os.environ["GITHUB_STEP_SUMMARY"])
        publish(args.changes, summary, sys.stdout)
    else:
        parser.error("pass a changes.tsv path or --self-test")


if __name__ == "__main__":
    main()
