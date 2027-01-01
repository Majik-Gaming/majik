using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.CardText;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

[Trait("Category", "Guard")]
public sealed class PhasedBattlefieldGuardTests
{
    [Fact]
    public void OnlyProvedPhasingInstructionsHaveDefinitionReaders()
    {
        var cohort = (from card in AbilityCatalog.Pool()
                      from line in PrintedLines.Of(card)
                      where line.Number > 0 && Regex.IsMatch(LineText.Bare(line.Text),
                          @"\b(?:phases? (?:in|out)|phasing)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
                      select (card, line)).ToArray();
        Assert.NotEmpty(cohort);
        foreach (var (card, line) in cohort)
        {
            var readings = DefinitionGenerator.Readers.Select(reader => (reader, reading: reader.Read(card, line)))
                .Where(entry => entry.reading is not null).ToArray();
            if (readings.Length == 0) continue;
            var (reader, reading) = Assert.Single(readings);
            var spell = reader.DefineSpell(reading!);
            Assert.True(spell is not null && PhaseOutSpellRow.Phases(spell.Effect) is not null
                || reader.DefineOn(card, reading!)?.Any(ability => ability is
                    TriggeredAbilityDef { Effect: EffectDef.PhaseOut }
                    or TriggeredAbilityDef { Effect: EffectDef.Instructions { Steps: [.., EffectDef.PhaseOut] } }
                    or ActivatedAbilityDef { Effect: EffectDef.PhaseOut }
                    or ActivatedAbilityDef { Effect: EffectDef.FlipCoins
                    {
                        Called: true, Clauses: [{ Outcome: CoinOutcome.Win, Effect: EffectDef.PhaseOut }, ..],
                    } }) == true,
                $"{card.Name}, line {line.Number}: {reader.Id}");
        }
    }

    // Every use, declarations and comments included, so a new one in a file that has some is seen too.
    private static readonly Dictionary<string, (string Pattern, string Question, (string File, int Uses)[] Expected)> Uses = new()
    {
        ["retained reads"] = (@"\b(?:RetainedCardsView|TryGetRetained)\b", """
            A read of the battlefield asks one of two questions. Which one is yours?
              1. Which permanents are there under the rules? A phased-out one is not (CR 702.26b).
                 Use CardsView, GetCards, Count, ContainsCard or Game.TryGet. Nearly every read is this one.
              2. Which objects does the zone hold? This applies to copies of the game, taking actions back
                 (CR 734.1), cleanup (CR 514.2), the beginning of a turn (CR 302.6), phasing in (CR 502.1,
                 702.26n), and departures (CR 702.26k,n, 800.4a,c). Views, saves, deck accounting, reveals
                 and commander identity also use this membership.
                 Use RetainedCardsView or Game.TryGetRetained, cite the rule there and change the count here.
            """,
            [
                ("Majik.Core.Api/GameFacade.cs", 1),
                ("Majik.Core.Api/StateSnapshotter.cs", 2),
                ("Majik.Core/Cards/SeatLibrary.cs", 6),
                ("Majik.Core/Game/Game.cs", 4),
                ("Majik.Core/Game/Game.Leaving.cs", 3),
                ("Majik.Core/Game/Proposals/PaidCosts.cs", 3),
                ("Majik.Core/Game/TurnDriver.cs", 2),
                ("Majik.Core/Game/UntapPhasing.cs", 1),
                ("Majik.Core/Simulation/GameStateCloner.cs", 2),
                ("Majik.Core/Simulation/SeatCanonicalForm.cs", 2),
                ("Majik.Core/Simulation/StandingRegistrations.cs", 2),
                ("Majik.Core/Zones/IZone.cs", 1),
                ("Majik.Core/Zones/Zone.cs", 3),
            ]),
        ["trigger zone sets"] = (@"\bActiveZones\.Contains\(\s*\w+\.Zone\s*\)", """
            A live trigger asks ActiveInSourceZone so a phased-out permanent cannot trigger (CR 702.26b).
            Physical registrations and grants use the raw zone so those abilities resume on the same object.
            """,
            [
                ("Majik.Core/Abilities/TriggeredAbility.cs", 1),
                ("Majik.Core/Abilities/TriggerManager.cs", 1),
                ("Majik.Core/Effects/AbilityGrant.cs", 1),
            ]),
        ["changes of the phased status"] = (@"\b(?:SetPhasedStatus|SetFixtureStatus|CommitPhasedStatus|SetPhasing)\b", """
            PhaseGroups is the only rules caller (CR 502.1, 702.26). SetPhasedStatus arranges a single status for fixtures.
            """,
            [
                ("Majik.Core/Cards/Permanent.cs", 4),
                ("Majik.Core/Cards/PermanentState.cs", 1),
                ("Majik.Core/Game/PhaseGroups.cs", 4),
            ]),
    };

    [Theory]
    [InlineData("retained reads")]
    [InlineData("trigger zone sets")]
    [InlineData("changes of the phased status")]
    public void EveryUseIsKnown(string kind)
    {
        var (pattern, question, expected) = Uses[kind];
        var identifiers = new Regex(pattern, RegexOptions.CultureInvariant);
        var root = Ratchet.RepoRoot();
        var known = expected.ToDictionary(row => row.File, row => row.Uses, StringComparer.Ordinal);
        var found = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var project in new[] { "Majik.Core", "Majik.Core.Api", "Majik.Bot", "Majik.Server" })
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, project), "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (relative.Split('/').Any(part => part is "bin" or "obj")) continue;
            var count = identifiers.Count(File.ReadAllText(file));
            if (count != 0) found.Add(relative, count);
        }

        var differences = found.Keys.Union(known.Keys).Order(StringComparer.Ordinal)
            .Where(file => found.GetValueOrDefault(file) != known.GetValueOrDefault(file))
            .Select(file => $"  {file}: {found.GetValueOrDefault(file)} uses, {known.GetValueOrDefault(file)} known")
            .ToArray();
        Assert.True(differences.Length == 0, $"{kind}:\n{string.Join('\n', differences)}\n{question}");
    }
}
