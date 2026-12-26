using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DoneRecords;

[Trait("Category", "Guard")]
public sealed class ConstructedStationTriggerTests
{
    public enum Damage { None, Missing, WrongThreshold, NoThreshold, Duplicate, UnrelatedGrant, SwappedGates }

    [Theory]
    [InlineData(Damage.None)]
    [InlineData(Damage.Missing)]
    [InlineData(Damage.WrongThreshold)]
    [InlineData(Damage.NoThreshold)]
    [InlineData(Damage.Duplicate)]
    [InlineData(Damage.UnrelatedGrant)]
    [InlineData(Damage.SwappedGates)]
    public void ConstructedComparisonRequiresEveryPrintedStationTrigger(Damage damage) =>
        Visit(damage, (row, card, record) =>
        {
            var found = ConstructedTriggers.Check(row, card, record, new HashSet<IAbility>(ReferenceEqualityComparer.Instance));
            if (damage == Damage.None)
            {
                Assert.Empty(found.Problems);
                Assert.Equal(2, found.Compared.GetValueOrDefault("triggered: station frame"));
            }
            else Assert.Contains(found.Problems, problem => problem.Contains("station trigger", StringComparison.Ordinal));
        });

    [Theory]
    [InlineData(Damage.None)]
    [InlineData(Damage.Missing)]
    [InlineData(Damage.WrongThreshold)]
    [InlineData(Damage.NoThreshold)]
    [InlineData(Damage.Duplicate)]
    [InlineData(Damage.UnrelatedGrant)]
    [InlineData(Damage.SwappedGates)]
    public void UnbuiltComparisonRequiresEveryPrintedStationTrigger(Damage damage) =>
        Visit(damage, (row, card, _) =>
        {
            var problems = UnbuiltLineGuardTests.Uncounted(row, card);
            if (damage == Damage.None) Assert.Empty(problems);
            else Assert.Contains(problems, problem => problem.Contains("station trigger", StringComparison.Ordinal));
        });

    [Theory]
    [InlineData("Shuttlecraft Galileo")]
    [InlineData("Starship Enterprise")]
    public void TheJoinedSymbolStillComparesItsCreatureBoxAndBothInstalledSiblings(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        NamedDeckBuild.Visit([row], (_, canonical, built, seat) =>
        {
            var card = Assert.IsAssignableFrom<Card>(built);
            var comparisons = ConstructedLineComparison.Discover();
            var intact = Compare();
            Assert.True(intact.Problems.Count == 0, string.Join(Environment.NewLine, intact.Problems));
            Assert.Equal(1, intact.Compared.GetValueOrDefault("triggered: station frame"));
            Assert.Empty(UnbuiltLineGuardTests.Uncounted(canonical, built));

            var trigger = Assert.Single(card.AbilitiesOfEveryFace.OfType<ConditionalSelfGrant>(),
                grant => grant.Ability is TriggeredAbility);
            card.RemoveAbility(trigger);
            Assert.Contains(Compare().Problems, problem => problem.Contains("not installed: ConditionalSelfGrant", StringComparison.Ordinal));
            Assert.Contains(UnbuiltLineGuardTests.Uncounted(canonical, built),
                problem => problem.Contains("station trigger", StringComparison.Ordinal));

            ConstructedLineReport Compare()
            {
                var report = new ConstructedLineReport();
                var build = new ConstructedLineBuild(canonical, canonical, card, seat, "generated definition",
                    CardRecords.All[name], null, report.Problems);
                foreach (var comparison in comparisons) build.Run(comparison, report);
                return report;
            }
        });
    }

    private static void Visit(Damage damage, Action<CardEntity, Card, CardRecord> check)
    {
        var galileo = EmbeddedCardRepository.Shared.GetByName("Shuttlecraft Galileo")!;
        var paragraphs = galileo.OracleText!.Split('\n');
        // The two inner lines of the fixture are real Galileo readings. Put them under different symbols
        // so exchanging the gates preserves their counts and still installs both abilities.
        var row = BuiltFingerprint.Printing(galileo, $"{paragraphs[1]}\n3+ | {paragraphs[0]}\n6+ | {paragraphs[3]}");
        var sections = StationSections.Of(row, out _)!;
        var inner = new TriggeredLineFamily();
        var wrapper = new StationSymbolFamily();
        var builder = CardDefinition.Artifact(row.Name, row.ManaCost!).WithSubtypes(CardSubtype.Spacecraft);
        var station = PrintedLines.Of(row)[1];
        foreach (var family in DefinitionGenerator.Readers)
            if (family.Read(row, station) is { } reading && family.DefineOn(row, reading) is { } abilities)
                foreach (var ability in abilities) builder.WithAbility(ability);

        var citations = new Dictionary<int, string>();
        foreach (var line in sections.Lines)
        {
            var isolated = sections.ReadingCardOf(row, line);
            var reading = inner.Read(isolated, PrintedLines.Of(isolated)[1])!;
            var box = sections.BoxOf(line.Counters);
            var readingBox = box is null ? "-" : $"{box.Power}/{box.Toughness}";
            var wrapped = new LineReading(wrapper.Name, $"{line.Counters}|{readingBox}|1|{inner.Cite(reading)}", reading.Self);
            var symbol = Assert.IsType<StationSymbolDef>(Assert.Single(wrapper.DefineOn(row, wrapped)!.Value));
            builder.WithAbility(symbol);
            citations.Add(line.Line.Number, wrapper.Cite(wrapped));
        }

        var record = new CardRecord(row.Name, CardRecords.TextHash(row), [.. PrintedLines.Of(row)
            .Select(line => new CardRecordLine(line.Number,
                citations.TryGetValue(line.Number, out var citation) ? [citation] : [], line.RecordText))]);
        using var game = new TestGame();
        var card = Assert.IsAssignableFrom<Card>(DefinitionBuild.Build(builder.Build(), game.Alice));
        var lower = GrantAt(3);
        var attack = GrantAt(6);
        if (damage != Damage.None && damage != Damage.Duplicate) card.RemoveAbility(attack);
        switch (damage)
        {
            case Damage.WrongThreshold:
                card.AddFrontFaceAbility(AbilityCondition.ChargeCounters(5, creature: true).Grant(attack.Ability));
                break;
            case Damage.NoThreshold:
                card.AddFrontFaceAbility(new ConditionalSelfGrant(attack.Ability, _ => true, null, attack.Text, null)
                {
                    IsUnderOwnSymbol = true,
                });
                break;
            case Damage.Duplicate:
                card.AddFrontFaceAbility(AbilityCondition.ChargeCounters(6, creature: true).Grant(attack.Ability));
                break;
            case Damage.UnrelatedGrant:
                var other = AbilityCondition.ChargeCounters(6, creature: true);
                card.AddFrontFaceAbility(new ConditionalSelfGrant(attack.Ability, other.Holds, null, attack.Text, attack.GrantedText)
                {
                    ChargeThreshold = 6,
                    Reads = other.Reads,
                    StartsAt = other.StartsAt,
                });
                break;
            case Damage.SwappedGates:
                card.RemoveAbility(lower);
                card.AddFrontFaceAbility(AbilityCondition.ChargeCounters(6, creature: true).Grant(lower.Ability));
                card.AddFrontFaceAbility(AbilityCondition.ChargeCounters(3, creature: false).Grant(attack.Ability));
                break;
        }
        check(row, card, record);

        ConditionalSelfGrant GrantAt(int count) => Assert.Single(card.AbilitiesOfEveryFace
            .OfType<ConditionalSelfGrant>(), grant => grant.ChargeThreshold == count && grant.Ability is TriggeredAbility);
    }
}
