"""One-time rewrite of duplicate proof audits for #6573.

Run on the original base f1c99072b to reproduce the family-test changes.
"""

import re
from pathlib import Path

root = Path(__file__).resolve().parents[2] / "Majik.Core.Api.Tests" / "Families"
method = re.compile(r"^    \[Fact\]\n(?:    \[[^\n]*\]\n)*    public [^\n]*\n    \{\n.*?^    \}\n\n?", re.M | re.S)
duplicates = re.compile(r"FamilyAudit\.Mutations\(\[(?:family|Fixture)\]\)")
specific_mutants = {
    "BlockingPairProofTests.cs": "PoolReadings_GenerateMutantsForSimilarPrintedRestrictions",
    "ConditionalCombatRestrictionProofTests.cs": "PoolReadings_GenerateMutantsForSpecificConditions",
}
count_checks = {"BloodthirstProofTests.cs", "BushidoProofTests.cs", "SoulshiftProofTests.cs"}
baseline_proofs = {
    "PumpUntilEndOfTurnProofTests.cs": "PumpUntilEndOfTurnProof",
    "PutCountersOnTargetProofTests.cs": "PutCountersOnTargetProof",
}
comments = {
    "BlockingPairProofTests.cs": (
        '    // The audit of the kit: every changed reading is killed by the games, those that the pool prints beside each other included\n'
        '    // (the reading "creatures with defender" taken for "Walls", the Humans for the legendary creatures).\n',
        '    // Include closely related restrictions among the mutants played by the shared audit.\n',
    ),
    "ConditionalCombatRestrictionProofTests.cs": (
        '    // Every changed reading is told apart by the games, and a card without the line fails them.\n', '',
    ),
    "DrawCardsProofTests.cs": (
        '    // The line removed from the fixture leaves an instant with no spell, which the engine refuses to cast and reports.\n', '',
    ),
    "LandSearchSpellProofTests.cs": (
        '    // The line removed from the fixture leaves a sorcery with no spell, which the engine refuses to cast and reports.\n', '',
    ),
    "TargetedDamageProofTests.cs": (
        '    // The line removed from the fixture leaves an instant with no spell, which the engine refuses to cast and reports.\n', '',
    ),
    "EquippedCreatureGetsProofTests.cs": (
        '    /// <summary>Every reading plays, every mutant of each is killed and every cell is there; the run time is\n'
        '    /// printed and held only when benchmarks are on (#5136, #5564).</summary>\n', '',
    ),
    "EntersGainLifeLineFixtureProofTests.cs": (
        '    // ── The whole family through the three guards ───────────────────────\n\n',
        '',
    ),
}

def rewrite(path, old):
    name = path.name
    if name in specific_mutants:
        body = old.split("        var family = FamilyRegistry.Audited.", 1)[0].rstrip()
        body = re.sub(r"public async Task \w+\(\)", f"public void {specific_mutants[name]}()", body)
    elif name in count_checks:
        body = old.split("        var mutants =", 1)[0].rstrip()
        body = re.sub(r'    \[Trait\("Category", "Benchmark"\)\]\n', "", body)
        body = re.sub(r"public async Task \w+\(\)", "public void ThePoolReadingsAndScenarioCells_HaveTheExpectedCounts()", body)
    elif name == "CombatKeywordProofTests.cs":
        body = old.split("        var mutants =", 1)[0].rstrip()
        body = body.replace("public async Task EveryReadingHasAPartitionAndItsMutantsFail()", "public void EveryPrintedReadingHasAPartition()")
    elif name == "EntersDamageTargetOpponentProofTests.cs":
        body = old.split("        var family = FamilyRegistry.Audited.", 1)[0].rstrip()
        body = body.replace("public async Task EveryPrintedReadingAndItsMutationsAreAudited()", "public void EveryPrintedReading_RendersAndRoundTrips()")
    elif name in baseline_proofs:
        body = old.split("    public async Task ", 1)[0] + f"""    public async Task Baseline_AReadingFromEachPartition()
    {{
        var proof = ProofRunner.For(new {baseline_proofs[name]}());
        // The shared reading audit plays every case. This test supplies a real game for each declared baseline cell.
        foreach (var partition in proof.Cases.GroupBy(proof.PartitionOf))
            await proof.Baseline(partition.First());"""
    else:
        return ""
    return body + "\n    }\n\n"

changed = {}
count = 0
for path in sorted(root.rglob("*ProofTests.cs")):
    original = path.read_bytes()
    content = original.decode("utf-8")
    eol = "\r\n" if b"\r\n" in original else "\n"
    normalized = content.replace("\r\n", "\n")
    hits = [match for match in method.finditer(normalized) if duplicates.search(match[0])]
    if not hits:
        continue
    for hit in reversed(hits):
        if "ProvesFamily(" in hit[0]:
            assert path.name in baseline_proofs, path
        normalized = normalized[:hit.start()] + rewrite(path, hit[0]) + normalized[hit.end():]
    if path.name in comments:
        previous, updated = comments[path.name]
        assert normalized.count(previous) == 1, path
        normalized = normalized.replace(previous, updated)
    if normalized.count("output") == 1 and "(ITestOutputHelper output)" in normalized:
        normalized = normalized.replace("(ITestOutputHelper output)", "")
        normalized = normalized.replace("using Xunit.Abstractions;\n", "")
    changed[path] = normalized.replace("\n", eol).encode("utf-8")
    count += len(hits)

if count not in (0, 28):
    raise SystemExit(f"Expected 28 unchanged-registry audits on the original base, found {count}.")
for path, content in changed.items():
    path.write_bytes(content)
print(f"Rewrote {count} audit methods in {len(changed)} files.")
