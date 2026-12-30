#!/usr/bin/env python3
"""Record and compare evidence for migrations of card proof tests."""

import argparse
from collections import Counter, defaultdict
from itertools import combinations
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
from uuid import uuid4
from xml.etree import ElementTree

DATA = Path(__file__).resolve().with_suffix("")
ROOT = DATA.parent.parent
ENGINE_CONFLICTS = {
    "Majik.Core/Definitions/Effects/AtNextMainPhase.cs",
    "Majik.Core/Rules/CastKeywordGrants.cs",
    "Majik.Core/Simulation/TriggerProgram.cs",
}


def git(root, *args, allowed=(0,), timeout=120):
    result = subprocess.run(
        ["git", *args], cwd=root, encoding="utf-8", capture_output=True, timeout=timeout
    )
    if result.returncode not in allowed:
        raise ValueError(f"git {args[0]} exited {result.returncode}: {result.stderr.strip()}")
    return result


def merge_paths(root, left, right):
    result = git(root, "merge-tree", "--write-tree", "--name-only", "--no-messages",
                 left, right, allowed=(0, 1))
    tree, *paths = result.stdout.splitlines()
    if len(tree) != 40 or bool(paths) != bool(result.returncode):
        raise ValueError("unexpected merge-tree output")
    return paths


def collisions():
    heads = [line.split() for line in (DATA / "original-heads.txt").read_text(
        encoding="utf-8").splitlines()]
    for number, sha in heads:
        present = git(ROOT, "cat-file", "-e", f"{sha}^{{commit}}", allowed=(0, 1, 128))
        if present.returncode:
            if number == "main":
                raise ValueError(f"historical main commit {sha} is missing")
            ref = f"refs/proof-parity/original/{uuid4().hex}"
            try:
                git(ROOT, "fetch", "--no-tags", "--no-write-fetch-head", "origin", f"refs/pull/{number}/head:{ref}")
                if git(ROOT, "rev-parse", ref).stdout.strip() != sha:
                    raise ValueError(f"pull request {number} no longer points to {sha}")
            finally:
                git(ROOT, "update-ref", "-d", ref)
    branch_conflicts = main_conflicts = hits = 0
    conflicted = set()
    for (left, left_sha), (right, right_sha) in combinations(heads, 2):
        paths = merge_paths(ROOT, left_sha, right_sha)
        print(f"{left} x {right}: {', '.join(paths) if paths else 'clean'}")
        if paths:
            main_conflicts += right == "main"
            branch_conflicts += right != "main"
            hits += len(paths)
            conflicted.update(paths)
    extra = conflicted - ENGINE_CONFLICTS
    print(f"{branch_conflicts}/36 branch pairs, {main_conflicts}/9 main pairs, "
          f"{hits} pair/path hits in {len(conflicted)} paths, {len(extra)} outside engine allowlist")
    return int(bool(extra))



API = "Majik.Core.Api.Tests"
CORE = "Majik.Core.Tests"
TAP = "TapCostClassGuardTests"
UNBUILT = "UnbuiltLineGuardTests"
PARTIAL = "PartialTemplateBindsTests"
UNPROVEN = "UnprovenKeywordsGuardTests"
CONSTRUCTED = "ConstructedLineGuardTests"
TRIGGER = "ConstructedTriggerTests"
KEYWORD_FAMILY = "KeywordLineFamilyGuardTests"
COUNTED = "CountedAmountsInAGameTests"
PUMP = "PumpUntilEndOfTurnProofTests"
GROUPS = {
    "counts": {API: (COUNTED, PUMP)},
    "guards": {API: (TAP, UNBUILT, UNPROVEN), CORE: (PARTIAL,)},
    "keywords": {API: (UNPROVEN, CONSTRUCTED, TRIGGER, KEYWORD_FAMILY)},
    TAP: {API: (TAP,)},
    UNBUILT: {API: (UNBUILT,)},
    UNPROVEN: {API: (UNPROVEN,)},
    PARTIAL: {CORE: (PARTIAL,)},
}

KEYWORD_EVIDENCE = {"mechanisms", "enforcement-row", "proof-result", "keyword-split",
                    "public-constants", "snapshot-allocations", "constructed-card", "constructed-report",
                    "constructed-expectation"}


REQUIRED_EVIDENCE = {
    COUNTED: {"size", "claimed-card", "size-game", "theory-row"},
    PUMP: {"reading", "played-card", "claim", "partition-claim", "refused", "named-game",
           "family", "registry-claim", "proof-cell", "exclusion", "mutation-floor", "lane-case",
           "mutation", "theory-row"},
    TAP: {"activated-board", "mana-board", "spell-cost", "crew-games", "morbid-game",
          "EveryActivatedTapCostIsOfferedOnlyWhenItCanBePaid", "EveryManaAbilityTapCostCanBeActivatedOnlyWhenItCanBePaid",
          "theory-row"},
    UNBUILT: {"card", "bare-keyword", "word-mutant", "theory-row"},
    UNPROVEN: {"unproven.deck", "unproven.cast", "deck-found", "cast-found",
               "keyword-proof", "keyword-inventory", "theory-row"},
    PARTIAL: {"partial-expected", "retired-lossy", "kept"},
    CONSTRUCTED: {"constructed-card", "constructed-report", "constructed-expectation"},
    TRIGGER: {"theory-row"},
    KEYWORD_FAMILY: {"theory-row"},
}

def hook(tree, file, member, anchor, inserted, *, replace=False):
    path = tree / (file + ".cs")
    text = path.read_text(encoding="utf-8")
    members = list(re.finditer(
        rf"(?m)^( +)(?:public|private|protected|internal) [^\n=]*\b{member}\(", text))
    if len(members) != 1:
        raise ValueError(f"{file}.{member}: expected one member, got {len(members)}")
    start = members[0].end()
    end = text.index("\n" + members[0][1] + "}", start)
    body = text[start:end]
    if body.count(anchor) != 1:
        raise ValueError(f"{file}.{member}: insertion anchor changed ({body.count(anchor)} matches)")
    body = body.replace(anchor, inserted if replace else anchor + "\n" + inserted, 1)
    path.write_text(text[:start] + body + text[end:], encoding="utf-8", newline="\n")


def guard_hooks(tree, cls):
    tap = f"{API}/{TAP}"
    unbuilt = f"{API}/DoneRecords/{UNBUILT}"
    unproven = f"{API}/DeckValidation/{UNPROVEN}"
    partial = f"{CORE}/CardData/SpellTemplates/{PARTIAL}"

    def add(file, member, anchor, kind, payload, owner=cls):
        hook(tree, file, member, anchor, f'        ProofParity.{kind}("{owner}", {payload});')

    if cls == TAP:
        method = "EveryImplementedCardWithATapCostIsListed"
        moved = "var printed =" in (tree / (tap + ".cs")).read_text(encoding="utf-8")
        found = "printed.Select(card => card.Name)" if moved else "found"
        spell = ("printed.Where(card => (card.Lines.Any(IsAdditionalCastCost) || card.Lines.Any(IsFlashback)) "
                 "&& HasSpellTapCost(card.Name, NamedCardFactory.DeclaredDefinitionOf(card.Name), "
                 "card.Lines.Count(IsAdditionalCastCost), card.Lines.Count(IsFlashback))).Select(card => card.Name)"
                 if moved else "SpellCosts")
        for kind, value in (
            ("printed-tap-card", found), ("activated-board", "Activated.Select((row, order) => BoardEvidence(row, order))"),
            ("mana-board", "Mana.Select((row, order) => BoardEvidence(row, order))"), ("spell-cost", spell),
            ("crew-exclusion", "Unbound"),
        ):
            anchor = "            .ToList();"
            if kind != "printed-tap-card":
                anchor = f'        ProofParity.Rows("{cls}", "printed-tap-card", {found});'
            add(tap, method, anchor, "Rows", f'"{kind}", {value}')
        hook(tree, tap, method, "            .ToList();", """        static object BoardEvidence(TapCard row, int order) =>
            new object?[] { row.Name, row.Payable, row.Short, row.Zone.ToString(), row.CreatureDied, order };""")
        for name, observed in (
            ("EveryActivatedTapCostIsOfferedOnlyWhenItCanBePaid", "offered"),
            ("EveryManaAbilityTapCostCanBeActivatedOnlyWhenItCanBePaid", "usable"),
        ):
            check = f"                if ({observed} != expected)"
            hook(tree, tap, name, check,
                 f'                ProofParity.Write("{cls}", "{name}", card.Name, board, '
                 f'card.Zone.ToString(), card.CreatureDied, expected, {observed}, 2);\n{check}', replace=True)
        add(tap, "Rule702_122_702_171_EveryVehicleAndMountIsOfferedWhenPayable_AndResolves",
            '            failures.AddRange(t.Problems.Select(x => $"{name}: {x}"));',
            "Write", '"crew-games", name, keyword, number, offeredShort, offered, outcome, shortTable.Problems, t.Problems, 2')
        add(tap, "ThePriestsMorbidCostTapsNewCreaturesAndNeverCountsThePriestTwice",
            "        Majik.Core.Combat.CombatAbilities.HasFlying(demon).Should().BeTrue();",
            "Write", '"morbid-game", seats')
    elif cls == UNBUILT:
        method = "EveryLineOfAPlayableCard_IsBuilt"
        for kind, value in (
            ("card", "playable.Select(row => row.Name)"), ("unbuilt.read", "ReadAnotherWay"),
            ("bare-keyword", "BareKeywords"), ("hand-built", "HandBuiltLines.Value"),
            ("hand-built-actual", "notByPart"), ("unread", "unread"), ("uncounted", "uncounted"),
            ("shown-by-shape", "toPlay.Select(entry => new[] { entry.Row.Name, entry.Line })"),
        ):
            add(unbuilt, method, '            + "or a factory that builds the line, or refuse it");',
                "Rows", f'"{kind}", {value}')
        text = (tree / (unbuilt + ".cs")).read_text(encoding="utf-8")
        for member in ("PartlyInCode", "WithoutAnAbility"):
            if f"Dictionary<string, string> {member} =" in text:
                add(unbuilt, method, '            + "or a factory that builds the line, or refuse it");',
                    "Rows", f'"{member}", {member}')
        hook(tree, unbuilt, "Unread",
             "            if (!Builds(oracle[..index] + other + oracle[(index + length)..])) return;",
             f"""            var unchanged = Builds(oracle[..index] + other + oracle[(index + length)..]);
            ProofParity.Write("{cls}", "word-mutant", row.Name, index, length, other, unchanged);
            if (!unchanged) return;""", replace=True)
    elif cls == UNPROVEN:
        path = tree / (unproven + ".cs")
        text = path.read_text(encoding="utf-8")
        if "using Majik.TestSupport;" not in text:
            path.write_text("using Majik.TestSupport;\n" + text, encoding="utf-8", newline="\n")
        deck = "TheValidatedDecks_UnprovenKeywords_AreEachTiedToAnOpenItem"
        deck_anchor = '        var keys = found.Select(x => $"{x.card}|{x.k}").Distinct().ToList();'
        add(unproven, deck, deck_anchor, "Rows", '"unproven.deck", KnownOnValidatedDecks')
        add(unproven, deck, deck_anchor, "Rows", '"deck-found", found.Select(x => new[] { x.deck, x.card, x.k })')
        cast = "ACastOptionKeyword_ListedAsProven_IsOnASpellTheGameCanCast"
        cast_anchor = '        foreach (var name in found) output.WriteLine($"NO DEFINITION: {name}");'
        add(unproven, cast, cast_anchor, "Rows", '"unproven.cast", CastOptionOnASpellWithNoDefinition')
        add(unproven, cast, cast_anchor, "Rows", '"cast-found", found')
        add(unproven, "EveryKeywordInEveryRow_HasARealGameTest_OnACardItEnforces",
            "        var proofs = Proofs();", "Rows",
            '"keyword-proof", proofs.Select(p => new[] { p.Test, p.Proof.Card, p.Proof.Keyword, p.Proof.Mechanism })')
        add(unproven, "Inventory_ImplementedCardsWithAKeywordNotShownToWork",
            "            var unproven = UnprovenOf(name);", "Write", '"keyword-inventory", name, unproven')
    elif cls == PARTIAL:
        method = "EverySpellBoundWithTextLeftOver_IsListed_AndEveryListedSpellStillIs"
        for kind, value in (
            ("retired-lossy", "retiredLossyBindings"), ("partial", "partial"),
            ("not-castable", "notCastable"), ("not-castable-expected", "known"),
            ("partial-expected", "Listed(Ratchet.Working)"),
            ("partial-unimplemented", "PartialTemplateBinds.UnimplementedNames"),
            ("partial-implemented", "PartialTemplateBinds.ImplementedCards"),
            ("partial-built-in", "PartialTemplateBinds.BuiltInDeckCards"),
        ):
            add(partial, method, '        partial.Except(listed).Should().BeEmpty("only a listed spell is bound by a template that drops part of its text");',
                "Rows", f'"{kind}", {value}')
        add(partial, "EverySpellKeepingItsTemplate_HasABuilderToMoveTo",
            "        kept.Should().OnlyContain(n => PartialTemplateBinds.KeepsItsTemplate(n));",
            "Rows", '"kept", kept')
        add(partial, "EveryAdaptedBuilder_WithoutTheServicesItNeeds_GivesNoDefinition_AndDoesNotThrow",
            "        thrown.Should().BeEmpty();", "Rows", '"adapted", NamedSpellDefinitions.AdaptedNames')
    elif cls not in (CONSTRUCTED, TRIGGER, KEYWORD_FAMILY):
        raise ValueError(f"unknown guard schema {cls}")


def keyword_hooks(tree):
    unproven = f"{API}/DeckValidation/{UNPROVEN}"
    constructed = f"{API}/DoneRecords/ConstructedTriggers"
    guard = f"{API}/DoneRecords/{CONSTRUCTED}"
    proof_method = "EveryKeywordInEveryRow_HasARealGameTest_OnACardItEnforces"
    hook(tree, unproven, proof_method, '        var proofs = Proofs();', f"""
        ProofParity.Rows("{UNPROVEN}", "mechanisms",
            KeywordEnforcement.Mechanisms.Select((row, index) => new object[] {{ index, row.Key, row.Value }}));
        ProofParity.Rows("{UNPROVEN}", "enforcement-row", KeywordEnforcement.Rows.SelectMany((row, index) =>
            row.Value.Select((keyword, rank) => new object[] {{ index, row.Key, rank, keyword }})));
        ProofParity.Rows("{UNPROVEN}", "public-constants", typeof(KeywordEnforcement).GetFields()
            .Where(field => field.IsLiteral).Select(field => new object?[] {{ field.Name, field.GetRawConstantValue() }}));""")
    hook(tree, unproven, proof_method,
         "            KeywordEnforcement.EnforcedBy(BuildLive(proof.Card), proof.Keyword).Should().Be(proof.Mechanism,",
         f"""            var mechanism = KeywordEnforcement.EnforcedBy(BuildLive(proof.Card), proof.Keyword);
            ProofParity.Write("{UNPROVEN}", "proof-result", test, proof.Card, proof.Keyword,
                KeywordEnforcement.Family(proof.Keyword), proof.Mechanism, mechanism);
            mechanism.Should().Be(proof.Mechanism,""", replace=True)
    hook(tree, unproven, proof_method, "        using var activation = ActivatedAbilityRestrictions.PushScope();", f"""
        var sample = BuildLive("Apex Devastator");
        var fingerprint = StateSnapshotter.SplitKeywords(sample);
        foreach (var calls in new[] {{ 0, 1, 100 }})
        {{
            var snapshot = fingerprint;
            var bytes = AllocationMeasurement.MeasureBytes(() =>
            {{
                for (var i = 0; i < calls; i++) snapshot = StateSnapshotter.SplitKeywords(sample);
            }}).RequireClean();
            ProofParity.Write("{UNPROVEN}", "snapshot-allocations", calls, bytes, snapshot.Enforced, snapshot.Unproven);
        }}""")
    for member, result in (("UnprovenOf", "split.Unproven"), ("Split", "split")):
        anchor = "        return StateSnapshotter.SplitKeywords(BuildLive(name))" + (
            ".Unproven;" if member == "UnprovenOf" else ";")
        hook(tree, unproven, member, anchor, f"""        var split = StateSnapshotter.SplitKeywords(BuildLive(name));
        ProofParity.Write("{UNPROVEN}", "keyword-split", name, split.Enforced, split.Unproven);
        return {result};""", replace=True)

    hook(tree, constructed, "Check", "        return found;", f"""        ProofParity.Write("{CONSTRUCTED}", "constructed-card",
            row.Name, record.Card, record.TextHash, found.Compared, found.NotCompared, found.NotComparedLines
                .Select(entry => new object[] {{ entry.Line, entry.Kind }}),
            found.Replay.Select(line => new object?[] {{ line.Number, line.Text, line.Face, line.Proofs,
                line.Triggered, line.UntypedOnly, line.Events?.Alternatives, line.Events?.Later }}),
            found.UncheckedFaces.Order(), found.Problems,
            abilities.Select((ability, index) => (ability, index))
                .Where(entry => consumed.Contains(entry.ability)).Select(entry => entry.index));
        return found;""", replace=True)
    anchor = '        var comparisons = ConstructedLineComparison.Discover();'
    hook(tree, guard, "EveryCompleteRecordHasItsPrintedActivationsInTheNamedDeckBuild", anchor, f"""
        var triggerFields = typeof(ConstructedTriggers).GetFields(System.Reflection.BindingFlags.Static
            | System.Reflection.BindingFlags.NonPublic);
        foreach (var field in triggerFields)
        {{
            if (field.Name is "OtherTriggeredKeywords" or "BattlefieldActivations")
                ProofParity.Rows("{CONSTRUCTED}", "constructed-expectation",
                    ((IReadOnlySet<string>)field.GetValue(null)!).Select(keyword => new[] {{ field.Name, keyword }}));
            if (field.Name == "LaterKeywords")
                ProofParity.Rows("{CONSTRUCTED}", "constructed-expectation",
                    ((IReadOnlyDictionary<string, string>)field.GetValue(null)!)
                        .Select(row => new[] {{ field.Name, row.Key, row.Value }}));
        }}""")
    hook(tree, guard, "EveryCompleteRecordHasItsPrintedActivationsInTheNamedDeckBuild",
         '        output.WriteLine($"{matched} activations matched by replay of their named games, {replay.Runs} test case runs");',
         f"""        ProofParity.Write("{CONSTRUCTED}", "constructed-report", matched, replay.Runs, pool.Count, rows.Length,
            report.CheckedActivations, report.Compared, report.NotCompared, report.Summaries);""")


def counts_hooks(tree):
    counted = f"{API}/DeckCardBehaviour/{COUNTED}"
    pump = f"{API}/Families/{PUMP}"
    path = tree / (counted + ".cs")
    source = path.read_text(encoding="utf-8")
    old = """    public void TheGamesPlayEveryCardTheFamiliesClaim() => AssertSame(
        CardsWithExpectedSize(), ClaimedCards());"""
    if source.count(old) != 1:
        raise ValueError(f"{COUNTED}: inventory probe anchor changed")
    path.write_text(source.replace(old, f"""    public void TheGamesPlayEveryCardTheFamiliesClaim()
    {{
        AssertSame(CardsWithExpectedSize(), ClaimedCards());
        ProofParity.Rows("{COUNTED}", "size", Sizes.Select(row => new {{ Card = row.Key, row.Value.Power, row.Value.Toughness }}));
        ProofParity.Rows("{COUNTED}", "claimed-card", ClaimedCards());
    }}"""), encoding="utf-8", newline="\n")
    hook(tree, counted, "TheCardHasTheSizeItsCountSays",
         "        Assert.Equal(expected, (row.Power, row.Toughness));",
         f'        ProofParity.Write("{COUNTED}", "size-game", name, seats, expected.Item1, expected.Item2);')
    hook(tree, pump, "PoolInventoryAndClaims", "            .Where(c => c.Reading is not null).ToArray();", f"""
        ProofParity.Rows("{PUMP}", "reading", readings.Select(c => new {{
            Partition = PumpUntilEndOfTurnProof.Partition(c.Reading!), Card = c.Card.Name,
            c.Line.Number, c.Line.RecordText, c.Line.Face, c.Reading, Citation = Reader.Cite(c.Reading!)
        }}));
        ProofParity.Rows("{PUMP}", "refused", Refused);""")
    hook(tree, pump, "PoolInventoryAndClaims",
         "            line => PumpUntilEndOfTurnProof.Partition(line.Reading), line => line.Card);", f"""
        ProofParity.Rows("{PUMP}", "played-card", played);
        ProofParity.Rows("{PUMP}", "claim", Reader.Claims().Select(c => new {{ c.Item1.Card, c.Item1.Line, c.Item2 }}));
        ProofParity.Rows("{PUMP}", "partition-claim", claims.SelectMany(g => g.Select(card => new[] {{ g.Key, card }})));""")
    hook(tree, pump, "NamedCard", "            });",
         f'            ProofParity.Write("{PUMP}", "named-game", name, partition);')
    # Reuse the existing lane runner for exactly the affected families, with its own assigned chunks.
    # The synthetic fact exists only in disposable probe trees and on both sides.
    path = tree / (pump + ".Parity.cs")
    path.write_text((DATA / "CountFamilyReceipts.cs.txt").read_text(encoding="utf-8"),
                    encoding="utf-8", newline="\n")
    hook(tree, f"{API}/Families/FamilyAudit", "Survivors", "            if (!await proof.Kills(reading, mutant))",
         f"""        {{
            var killed = await proof.Kills(reading, mutant);
            ProofParity.Write("{PUMP}", "mutation", family.Id, proof.PartitionOf(reading), reading, mutant, killed);
            if (!killed)""", replace=True)
    hook(tree, f"{API}/Families/FamilyAudit", "Survivors", "        return failures;",
         "        }\n        return failures;", replace=True)


def install(tree, group):
    (tree / "Majik.TestSupport/ProofParity.cs").write_bytes((DATA / "ProofParity.cs.txt").read_bytes())
    for project, classes in GROUPS[group].items():
        with (tree / project / "ProofParityAssembly.cs").open("x", encoding="utf-8") as stream:
            stream.write("[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]\n")
            # A test's display name cuts a long argument, so the TRX alone would call two different rows equal.
            names = ", ".join(f'"{cls}"' for cls in classes)
            stream.write("internal static class ProofParityTheories\n{\n"
                         "    [System.Runtime.CompilerServices.ModuleInitializer]\n"
                         "    internal static void Record() => Majik.TestSupport.ProofParity.Theories(\n"
                         f"        typeof(ProofParityTheories).Assembly, {names});\n}}\n")
        if group != "counts":
            for cls in classes:
                guard_hooks(tree, cls)
    if group == "keywords":
        keyword_hooks(tree)
    if group == "counts":
        counts_hooks(tree)
    hook(tree, "Majik.TestSupport/TestGame", "TestGame",
         '        if (erin is not null) seats.Add(Seat("Erin", erin));',
         '        ProofParity.Write("TestGame", "construction", seats.Count, seed);')
    hook(tree, "Majik.TestSupport/SlicedRowsTestCase", "RunTestAsync",
         "                summary.Aggregate(await runner.RunAsync());",
         """                var result = await runner.RunAsync();
                summary.Aggregate(result);
                if (result.Total == 1 && result.Failed == 0 && result.Skipped == 0)
                    ProofParity.Write(TestMethod.DeclaringType!.FullName + "." + TestMethod.Name,
                        "expanded-row", arguments);""", replace=True)
    if API in GROUPS[group]:
        hook(tree, f"{API}/DeckCardBehaviour/LiveTable", "LiveTable", "        Facade = facade;",
             '        ProofParity.Write("LiveTable", "construction", facade.Game.Players.Count);')
        hook(tree, f"{API}/NodePilot/ScenarioSweep", "Run", "            try { await play(card, variant); }",
             """            var before = games.Value;
            try
            {
                await play(card, variant);
                ProofParity.Write(label, "sweep-game", card, variant.ToString(), games.Value - before);
            }""", replace=True)


def write_jsonl(path, rows):
    with path.open("x", encoding="utf-8", newline="\n") as stream:
        for row in sorted(map(canonical, rows)):
            stream.write(row + "\n")


def canonical(value):
    return json.dumps(value, ensure_ascii=False, sort_keys=True, separators=(",", ":"))


def trx_rows(path, classes):
    root = ElementTree.parse(path).getroot()
    methods = {}
    for unit in root.findall("./{*}TestDefinitions/{*}UnitTest"):
        method = unit.find("./{*}TestMethod")
        methods[unit.attrib["id"]] = (method.attrib["className"], method.attrib["name"])
    rows = []
    seen = set()
    for result in root.findall("./{*}Results/{*}UnitTestResult"):
        cls, method = methods[result.attrib["testId"]]
        name, outcome = (result.attrib[field] for field in ("testName", "outcome"))
        if outcome != "Passed" or "release-cohort: no matching card" in "".join(result.itertext()):
            raise ValueError(f"{cls}.{method}: failed, skipped or filtered result ({outcome})")
        seen.add(cls.rsplit(".", 1)[-1])
        rows.append([f"{cls}.{method}", "case", [name, outcome]])
    counters = root.find("./{*}ResultSummary/{*}Counters").attrib
    if seen != set(classes) or any(int(counters[key]) != len(rows)
                                   for key in ("total", "executed", "passed")):
        raise ValueError(f"incomplete TRX results for {', '.join(classes)}")
    return rows


def read_rows(path):
    rows = []
    for line in path.read_text(encoding="utf-8").splitlines():
        row = json.loads(line)
        if (not isinstance(row, list) or len(row) != 3
                or not all(isinstance(field, str) and field for field in row[:2])):
            raise ValueError(f"{path.name}: unknown receipt row schema")
        rows.append(row)
    if not rows:
        raise ValueError(f"{path.name}: empty receipt collection")
    return rows


def receipt(directory):
    manifest = json.loads((directory / "receipt.json").read_text(encoding="utf-8"))
    group, schema = manifest["group"], manifest["schema"]
    if schema != 1 or group not in GROUPS:
        raise ValueError("unknown receipt schema or group")
    rows = {}
    for name, projects in GROUPS[group].items():
        for collection in ("cases", "probe"):
            file = f"{name}.{collection}.jsonl"
            data = read_rows(directory / file)
            if collection == "cases":
                if {row[0].rpartition(".")[0].rpartition(".")[2] for row in data} != set(projects):
                    raise ValueError(f"{file}: missing test class")
                if any(kind != "case" or not isinstance(result, list) or len(result) != 2
                       or not isinstance(result[0], str) or result[1] != "Passed" for _, kind, result in data):
                    raise ValueError(f"{file}: malformed or non-passing case")
            else:
                evidence = defaultdict(set)
                for owner, kind, _ in data:
                    evidence[owner].add(kind)
                for cls in projects:
                    missing = REQUIRED_EVIDENCE[cls] - evidence[cls]
                    if missing:
                        raise ValueError(f"{file}: {cls} missing {', '.join(sorted(missing))}")
                if group == "keywords":
                    missing = KEYWORD_EVIDENCE - set().union(*evidence.values())
                    if missing:
                        raise ValueError(f"{file}: keywords missing {', '.join(sorted(missing))}")
            rows[file] = Counter(map(canonical, data))
    return group, rows


def totals(rows):
    counts = defaultdict(Counter)
    for collection in rows.values():
        for key, count in collection.items():
            method, kind, _ = json.loads(key)
            counts[method][kind] += count
    return counts


def compare(left, right):
    left_group, before = receipt(left)
    right_group, after = receipt(right)
    if left_group != right_group:
        raise ValueError("receipts are from different groups")
    left_totals, right_totals = totals(before), totals(after)
    for method in sorted(left_totals.keys() | right_totals.keys()):
        counts = left_totals[method] | right_totals[method]
        print(method, " ".join(f"{kind}={left_totals[method][kind]}/{right_totals[method][kind]}"
                               for kind in sorted(counts)))
    changed = False
    for file in before:
        for label, delta in (("missing", before[file] - after[file]),
                             ("extra", after[file] - before[file])):
            # By class and kind: one first difference per file would name a harness construction, not the lost card.
            kinds = defaultdict(list)
            for key in sorted(delta):
                kinds[tuple(json.loads(key)[:2])].append(key)
            for keys in kinds.values():
                changed = True
                print(f"{file}: {sum(delta[key] for key in keys)} {label}; "
                      f"first {keys[0]} ({delta[keys[0]]} occurrence(s))")
                for key in keys[1:5]:
                    print(f"{file}: also {label} {key} ({delta[key]} occurrence(s))")
    print("Receipts differ" if changed else "Receipts match")
    return int(changed)


def capture(ref, group, out):
    for key in os.environ:
        if os.environ[key] and (key in ("MAJIK_GUARD_CARDS", "VSTEST_TESTCASEFILTER")
                                or key.startswith(("MAJIK_RELEASE_COHORT", "MAJIK_UPDATE_", "MAJIK_REGEN_"))):
            raise ValueError(f"unset {key} before capture")
    if not re.fullmatch(r"[0-9a-fA-F]{40}|HEAD", ref):
        raise ValueError("capture requires a full commit SHA or HEAD")
    sha = git(ROOT, "rev-parse", "--verify", f"{ref}^{{commit}}").stdout.strip()
    out = out.resolve()
    out.mkdir()
    scratch = Path(tempfile.mkdtemp(prefix="majik-parity-")).resolve()
    tree = scratch / "tree"
    try:
        # Inside the try: a checkout cut off half way is registered and locked, and is still ours to remove.
        git(ROOT, "worktree", "add", "--quiet", "--detach", str(tree), sha, timeout=900)
        install(tree, group)
        resource_log = scratch / "keyword-resource-loads.txt"
        embedded_keywords = group == "keywords" and (tree / "Majik.Core/Abilities/keyword-enforcement.tsv").exists()
        if embedded_keywords:
            hook(tree, "Majik.Core/Abilities/KeywordEnforcement", "LoadRows",
                 "        using var reader = new StreamReader(stream);",
                 '        File.AppendAllText(Environment.GetEnvironmentVariable("MAJIK_KEYWORD_RESOURCE_PARITY")!, "read\\n");')
        for project, classes in GROUPS[group].items():
            raw = scratch / f"{project}.jsonl"
            env = {**os.environ, "MAJIK_PROOF_PARITY": str(raw), "DOTNET_CLI_UI_LANGUAGE": "en-US"}
            if embedded_keywords:
                env["MAJIK_KEYWORD_RESOURCE_PARITY"] = str(resource_log)
            # No timeout here: the wrapper waits for a slot and then bounds its own run.
            run = ["bash", "tools/test-slot.sh", "--", "dotnet"]
            subprocess.run([*run, "build", project], cwd=tree, env=env, check=True)
            test_filter = "|".join(f"FullyQualifiedName~.{cls}." for cls in classes)
            subprocess.run([*run, "test", project, "--no-build", "--filter", test_filter,
                            "--results-directory", str(scratch), "--logger", f"trx;LogFileName={project}.trx"],
                           cwd=tree, env=env, check=True)
            write_jsonl(out / f"{project}.cases.jsonl", trx_rows(scratch / f"{project}.trx", classes))
            write_jsonl(out / f"{project}.probe.jsonl", read_rows(raw))
        if embedded_keywords:
            reads = resource_log.read_text(encoding="utf-8").splitlines() if resource_log.exists() else []
            if reads != ["read"]:
                raise ValueError(f"expected one keyword resource load, observed {len(reads)}")
            print("Keyword resource loads: 1, including 0 repeat loads across the test process")
        (out / "receipt.json").write_text(canonical({"schema": 1, "group": group, "ref": sha}) + "\n",
                                          encoding="utf-8", newline="\n")
        _, rows = receipt(out)
        print(f"Captured {group}: {sum(sum(collection.values()) for collection in rows.values())} records")
    finally:
        if tree.exists():
            git(ROOT, "worktree", "remove", "--force", "--force", str(tree), timeout=900)
        # Not reached when the removal fails, so that checkout stays inspectable.
        shutil.rmtree(scratch)
    return 0


def public(text):
    """The text without this machine's folders: a report or an error may be posted."""
    for folder, name in ((ROOT, "<engine>"), (Path(tempfile.gettempdir()).resolve(), "<temp>"), (Path.home(), "<home>")):
        for form in (str(folder).replace("\\", "\\\\"), str(folder), folder.as_posix()):
            text = re.sub(re.escape(form), name, text, flags=re.IGNORECASE)
    return text


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("collisions").add_argument("--original", action="store_true", required=True)
    record = commands.add_parser("capture", help="build and run a guard group in a detached worktree")
    record.add_argument("--ref", required=True)
    record.add_argument("--group", choices=GROUPS, required=True)
    record.add_argument("--out", type=Path, required=True, help="new directory for local receipts")
    diff = commands.add_parser("compare", help="compare receipts including repeated and ordered values")
    diff.add_argument("left", type=Path)
    diff.add_argument("right", type=Path)
    args = parser.parse_args()
    if any(os.environ.get(key) for key in ("GIT_DIR", "GIT_WORK_TREE")):
        raise ValueError("run without Git repository overrides")
    if args.command == "capture":
        return capture(args.ref, args.group, args.out)
    if args.command == "compare":
        return compare(args.left, args.right)
    return collisions()


if __name__ == "__main__":
    try:
        sys.exit(main())
    except KeyboardInterrupt:
        sys.exit("proof-parity: interrupted")
    except (ValueError, OSError, KeyError, ElementTree.ParseError, subprocess.SubprocessError) as error:
        sys.exit(public(f"proof-parity: {error}"))
