using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game.Offering;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.CardData;

[Trait("Category", "Guard")]
public sealed class ZoneCostModifierTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("Avatar of Woe", 1)]
    [InlineData("Bedlam Reveler", 1)]
    [InlineData("Cryptic Serpent", 1)]
    [InlineData("Emrakul, the Promised End", 1)]
    [InlineData("Geistlight Snare", 1)]
    [InlineData("Hagra Mauling // Hagra Broodpit", 1)]
    [InlineData("Hollow Marauder", 1)]
    [InlineData("Leyline Binding", 2)]
    [InlineData("Of One Mind", 1)]
    [InlineData("Pearl of Wisdom", 1)]
    [InlineData("Scion of Draco", 1)]
    [InlineData("Tolarian Terror", 1)]
    public void DeckBuildRegistersOneWholePrintedCostParagraph(string name, int paragraph)
    {
        using var game = new TestGame();
        var card = game.Game.CreateCard(game.Alice, name);
        card.Abilities.Should().NotContain(ability => ability is CostReductionAbility);
        var modifiers = card.Abilities.OfType<CostModifierAbility>().ToArray();
        var printed = PrintedLines.Of(EmbeddedCardRepository.Shared.GetByName(name)!).Single(line => line.Number == paragraph);
        var clauses = OwnSpellCostFamily.Parse(printed.Text);
        Assert.Equal(clauses?.Count ?? 1, modifiers.Length);
        var declared = NamedCardFactory.DeclaredDefinitionOf(name) is not null;
        // A generated definition holds one modifier for each sentence of the paragraph.
        if (declared && clauses is { Count: > 1 } several) Assert.Equal(several, modifiers.Select(modifier => modifier.Definition));
        Assert.All(modifiers, modifier =>
        {
            if (!declared)
            {
                var source = modifier.Definition.SourceParagraph!.Value;
                source.Number.Should().Be(paragraph);
                source.Text.Should().Be(printed.Text);
            }
            // A definition holds no ability word, which has no rules meaning (CR 207.2c). An older card keeps the whole paragraph.
            if (!declared || modifiers.Length == 1)
                new CostModifierFamily().Render(modifier.Definition, null!).Should()
                    .Be(declared && StaticClause.TryStripLabel(printed.Text, out var body, out _) ? body : printed.Text);
            modifier.Definition.Lifetime.Should().Be(ModifierLifetime.ThisSpell);
        });
    }

    public static TheoryData<int, int, int, string> ScaleCases()
    {
        var rows = new TheoryData<int, int, int, string>();
        foreach (var seats in new[] { 2, 5 })
        foreach (var irrelevant in new[] { 0, 1, 100 })
        {
            rows.Add(seats, irrelevant, 0, "{12}");
            rows.Add(seats, irrelevant, 1, "{11}");
            rows.Add(seats, irrelevant, 10, "{2}");
        }
        return rows;
    }

    [Theory]
    [MemberData(nameof(ScaleCases))]
    public void RepeatedOffersRereadTheGraveyardAfterRemoval(int seats, int irrelevant, int count, string before)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new(), erin: new());
        var spell = game.Place(game.Alice, "Blightsteel Colossus", ZoneType.Hand);
        var shock = game.Place(game.Alice, "Shock", ZoneType.Graveyard);
        foreach (var seat in game.Players)
        for (var i = 0; i < irrelevant; i++)
        {
            game.Place(seat, "Forest");
            game.Place(seat, "Forest", ZoneType.Graveyard);
        }
        const string line = "This spell costs {1} less to cast for each instant and sorcery card in your graveyard.";
        for (var i = 1; i <= count; i++)
            CostModifierFamily.Materialize(spell, CostModifierFamily.ReadPrinted(i, line));

        var context = game.Context();
        string Price() => CastOptions.Candidates(game.Alice, context).Single().ManaCost.ToBraceString();
        Assert.Equal(before, Price());
        var fingerprint = 0;
        var allocations = AllocationMeasurement.MeasureBytes(() =>
        {
            fingerprint = 0;
            for (var quote = 0; quote < 128; quote++)
                fingerprint += CostReduction.GetEffectiveCost(spell, game.Alice, context.AllPlayers).TotalValue;
        });
        Assert.Equal(ManaCost.Parse(before).TotalValue * 128, fingerprint);
        output.WriteLine($"Seats {seats}, unrelated objects per zone {irrelevant}, modifiers {count}, bytes per 128 quotes {allocations.ObservedBytes}.");

        game.Services.Zones.MoveCard(shock, ZoneType.Graveyard, ZoneType.Exile, game.Alice);
        shock.Zone.Should().Be(ZoneType.Exile);
        Price().Should().Be("{12}");
    }
}
