using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DoneRecords;

[Trait("Category", "Guard")]
public sealed class ConstructedStationActivationTests
{
    [Fact]
    public void TheReleasedCrusherKeepsItsCreatureBoxAndBothChildren()
    {
        var row = EmbeddedCardRepository.Shared.GetByName("Debris Field Crusher")!;
        NamedDeckBuild.Visit([row], (_, canonical, built, seat) =>
        {
            var card = Assert.IsAssignableFrom<Card>(built);
            var report = new ConstructedLineReport();
            var build = new ConstructedLineBuild(canonical, canonical, card, seat, "generated definition",
                CardRecords.All[canonical.Name], null, report.Problems);
            foreach (var comparison in ConstructedLineComparison.Discover()) build.Run(comparison, report);
            Assert.True(report.Problems.Count == 0, string.Join(Environment.NewLine, report.Problems));
            Assert.Equal(2, report.CheckedActivations);
            Assert.Empty(UnbuiltLineGuardTests.Uncounted(row, card));
        });
    }

    [Theory]
    [InlineData("intact")]
    [InlineData("missing")]
    [InlineData("wrong threshold")]
    [InlineData("forged gate")]
    [InlineData("ungated")]
    [InlineData("duplicate")]
    [InlineData("unrelated grant")]
    [InlineData("swapped gates")]
    [InlineData("cost")]
    [InlineData("timing")]
    [InlineData("target")]
    [InlineData("effect")]
    public void BothGuardsRequireTheInstalledActivationAtItsOwnSymbol(string damage)
    {
        var hub = EmbeddedCardRepository.Shared.GetByName("Transwarp Hub")!;
        var row = BuiltFingerprint.Printing(hub,
            "Station\n3+ | {T}: Target creature can't be blocked this turn.\n6+ | {1}, {T}: Target creature can't be blocked this turn.");
        var wrapper = new StationSymbolFamily();
        var sections = StationSections.Of(row, out _)!;
        var builder = CardDefinition.Artifact(row.Name, row.ManaCost!).WithSubtypes(CardSubtype.Spacecraft).WithStation();
        var citations = new Dictionary<int, string>();
        foreach (var line in sections.Lines)
        {
            var reading = StationSymbolFamily.ReadInner(row, sections, line)!.Value;
            var definition = Assert.IsType<ActivatedAbilityDef>(Assert.Single(reading.Abilities));
            builder.WithStationSymbol(line.Counters, null, definition);
            citations.Add(line.Line.Number, wrapper.Cite(wrapper.UnderSymbol(sections, line, reading.Family, reading.Reading)));
        }

        var record = new CardRecord(row.Name, CardRecords.TextHash(row), [.. PrintedLines.Of(row)
            .Select(line => new CardRecordLine(line.Number,
                citations.TryGetValue(line.Number, out var citation) ? [citation] : ["named game"], line.RecordText))]);
        using var game = new TestGame();
        var card = Assert.IsAssignableFrom<Card>(DefinitionBuild.Build(builder.Build(), game.Alice));
        var lower = GrantAt(3);
        var upper = GrantAt(6);
        if (damage is not ("intact" or "duplicate")) card.RemoveAbility(upper);
        var original = Assert.IsType<ActivatedAbility>(upper.Ability);
        switch (damage)
        {
            case "wrong threshold":
                Add(5, original);
                break;
            case "forged gate":
                card.AddFrontFaceAbility(new ConditionalSelfGrant(original, _ => true, null, upper.Text, upper.GrantedText)
                {
                    IsUnderOwnSymbol = true,
                    ChargeThreshold = 6,
                    Reads = upper.Reads,
                    StartsAt = upper.StartsAt,
                });
                break;
            case "ungated":
                original.RequiresAttachment = false;
                card.AddFrontFaceAbility(original);
                break;
            case "duplicate":
                Add(6, original);
                break;
            case "unrelated grant":
                var condition = AbilityCondition.ChargeCounters(6, creature: false);
                card.AddFrontFaceAbility(new ConditionalSelfGrant(original, condition.Holds, null, upper.Text, upper.GrantedText));
                break;
            case "swapped gates":
                card.RemoveAbility(lower);
                Add(6, lower.Ability);
                Add(3, original);
                break;
            case "cost" or "timing" or "target" or "effect":
                Add(6, new ActivatedAbility(card, game.Alice,
                    costs: damage == "cost" ? [new ManaCostCost("{2}"), original.Costs[1]] : [.. original.Costs],
                    effects: damage == "effect" ? [] : [.. original.Effects],
                    targetRequests: damage == "target" ? [TargetRequest.For(TargetSpec.AnyTarget())] : [.. original.TargetRequests],
                    sorcerySpeed: damage == "timing")
                {
                    Definition = original.Definition,
                    Label = original.Label,
                });
                break;
        }

        var compared = 0;
        var constructed = ConstructedLines.Check(row, card, record, compared: (_, _, count, _) => compared += count);
        var uncounted = UnbuiltLineGuardTests.Uncounted(row, card);
        if (damage == "intact")
        {
            Assert.True(constructed.Count == 0, string.Join(Environment.NewLine, constructed));
            Assert.Empty(uncounted);
            Assert.Equal(2, compared);
        }
        else
        {
            var expected = damage switch
            {
                "duplicate" => "unmatched station activation",
                "cost" => "cost 1 expected",
                "timing" => "the activation window differs",
                "target" => "installed TargetRequest",
                "effect" => "the bound effect or its source differs",
                _ => "missing installed occurrence",
            };
            Assert.Contains(constructed, IsStationActivation);
            Assert.Contains(uncounted, IsStationActivation);

            bool IsStationActivation(string problem) => problem.Contains("station activation", StringComparison.Ordinal)
                && problem.Contains(expected, StringComparison.Ordinal);
        }

        ConditionalSelfGrant GrantAt(int count) => Assert.Single(card.AbilitiesOfEveryFace
            .OfType<ConditionalSelfGrant>(), grant => grant.ChargeThreshold == count && grant.Ability is ActivatedAbility);
        void Add(int count, IAbility child) =>
            card.AddFrontFaceAbility(AbilityCondition.ChargeCounters(count, creature: false).Grant(child));
    }
}
