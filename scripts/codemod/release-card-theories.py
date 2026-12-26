"""Declare the existing family card rows and scenario sweeps as release-cohort checks."""
import importlib
from pathlib import Path
import sys

root = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(root / "scripts"))
cohort = importlib.import_module("release-cohort")


def declare(match):
    attrs = match["attributes"]
    if cohort.COHORT_CHECK in attrs:
        return match[0]
    if "[Theory]" in attrs and cohort.is_family_card_row(match):
        return match[0].replace("[Theory]", f"[ReleaseCardTheory]\n    {cohort.COHORT_CHECK}", 1)
    if cohort.is_family_sweep(match):
        return f'    {cohort.COHORT_CHECK}\n{match[0]}'
    return match[0]


def rewrite(source):
    updated = cohort.CARD_THEORY.sub(declare, source)
    if updated == source:
        return source
    if "[ReleaseCardTheory]" in updated and "using Majik.TestSupport;" not in source:
        updated = f"using Majik.TestSupport;\n{updated}"
    return updated


def main():
    for path in sorted((root / "Majik.Core.Api.Tests/Families").glob("*.cs")):
        data = path.read_bytes()
        line_end = "\r\n" if b"\r\n" in data else "\n"
        source = data.decode("utf-8").replace("\r\n", "\n")
        updated = rewrite(source)
        if updated != source:
            path.write_bytes(updated.replace("\n", line_end).encode("utf-8"))


if __name__ == "__main__":
    main()
