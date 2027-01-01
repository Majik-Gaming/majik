using Majik.Core.Abilities;
using Majik.Core.Api.BotReplay;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Rules;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class EvokeLinesInAGameTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task EndurancePitchesOnlyAnotherGreenCardAndOrdersBothTriggers(bool fourSeats, bool sacrificeFirst)
    {
        const string name = "Endurance";
        var generated = DefinitionGenerator.GenerateReplacing(EmbeddedCardRepository.Shared.GetByName(name)!);
        Assert.True(generated.Card is not null, string.Join("; ", generated.Refusals));
        var seat = new TestSeat(Deck: ["Mountain", "Island"]);
        var extra = fourSeats ? seat : null;
        using var game = new TestGame(seat, seat, extra, dave: extra,
            definitions: new Dictionary<string, CardDefinition> { [name] = generated.Card!.Definition });

        var you = game.Alice;
        var target = game.Players[^1];
        game.SetTurn(target);
        var oldLibrary = target.Zones.Library.GetCards().ToArray();
        var first = game.Place(target, "Opt", ZoneType.Graveyard);
        var second = game.Place(target, "Grizzly Bears", ZoneType.Graveyard);
        var card = game.Place(you, name, ZoneType.Hand);
        var offColor = game.Place(you, "Lightning Bolt", ZoneType.Hand);
        Assert.Empty(Offers());

        var green = game.Place(you, "Giant Growth", ZoneType.Hand);
        var way = Assert.Single(Offers());
        Assert.StartsWith("evoke:", way.Id);
        Assert.Equal(ManaCost.Zero, way.ManaCost);
        Assert.Same(green, Assert.IsType<PrintedAlternativeCost>(way.Alternative).NamedCard);

        var ordered = false;
        game.Script(you).OtherTargets = _ => [target];
        game.Script(you).QueueTriggerOrder(triggers =>
        {
            Assert.Equal(2, triggers.Count);
            ordered = true;
            return [.. triggers.OrderBy(trigger => (trigger is TriggeredAbility { KeywordName: "Evoke" }) == sacrificeFirst)];
        });
        var moves = game.Record<CardMovedEvent>();
        var action = Assert.Single(OfferedPriorityActions.For(game.Context(you)).OfType<PriorityAction.CastSpell>(),
            cast => ReferenceEquals(cast.Card, card) && cast.AlternativeCost is PrintedAlternativeCost { Spec.Keyword: AlternativePriceKeyword.Evoke });
        Assert.Equal(way.Id, action.PermissionOfferId);
        var payload = BotDecisionCodec.EncodePriority(action);
        var replayed = Assert.IsType<PriorityAction.CastSpell>(BotDecisionCodec.DecodePriority(payload, game.Context(you), you));
        Assert.Same(green, Assert.IsType<PrintedAlternativeCost>(replayed.AlternativeCost).NamedCard);
        Assert.True(await game.ActAsync(you, replayed));
        Assert.Equal(ZoneType.Exile, green.Zone);
        Assert.Contains(moves, move => ReferenceEquals(move.Card, green)
            && move.FromZone == ZoneType.Hand && move.ToZone == ZoneType.Exile);
        Assert.Equal(ZoneType.Hand, offColor.Zone);
        await game.ResolveAsync();

        Assert.True(ordered);
        Assert.Equal(ZoneType.Graveyard, card.Zone);
        Assert.Empty(target.Zones.Graveyard.GetCards());
        var library = target.Zones.Library.GetCards().ToArray();
        Assert.Equal(oldLibrary, library[..oldLibrary.Length]);
        Assert.Contains(first, library[oldLibrary.Length..]);
        Assert.Contains(second, library[oldLibrary.Length..]);
        var sacrifice = moves.FindIndex(move => ReferenceEquals(move.Card, card) && move.ToZone == ZoneType.Graveyard);
        var movedFirst = moves.FindIndex(move => ReferenceEquals(move.Card, first) && move.ToZone == ZoneType.Library);
        Assert.True(sacrifice >= 0 && movedFirst >= 0);
        Assert.Equal(sacrificeFirst, sacrifice < movedFirst);

        CastOption[] Offers()
        {
            var context = game.Context(you);
            var dryRun = new OfferDryRun(context, game.Services.Effects);
            return [.. CastOptions.Candidates(you, context)
                .Where(way => ReferenceEquals(way.Card, card) && way.Kind == "Evoke")
                .Select(dryRun.Offer).OfType<CastOption>()];
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [SecondEffectCase]
    public async Task TheGraveyardMoveLetsTheCommanderOwnerChooseTheCommandZone(int seats)
    {
        var seat = new TestSeat(Commanders: ["Isamaru, Hound of Konda"]);
        var extra = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, extra, dave: extra, format: GameFormat.Commander);
        var commander = Assert.Single(game.CommandersOf(game.Bob));
        game.Services.Zones.MoveCard(commander, ZoneType.Command, ZoneType.Graveyard);
        var other = game.Place(game.Bob, "Opt", ZoneType.Graveyard);
        var owner = game.Script(game.Bob);
        owner.QueueYesNo(false); // Leave it in the graveyard until the library move.
        owner.QueueYesNo(true);
        game.Script(game.Alice).OtherTargets = _ => [game.Bob];
        var card = game.Place(game.Alice, "Endurance", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "1GG");
        Assert.True(await game.CastAsync(game.Alice, card));
        await game.ResolveAsync();

        Assert.Collection(owner.YesNoAsked,
            question => Assert.Contains("from your graveyard", question, StringComparison.Ordinal),
            question => Assert.Contains("instead of your library", question, StringComparison.Ordinal));
        Assert.Equal(ZoneType.Command, commander.Zone);
        Assert.Equal(ZoneType.Library, other.Zone);
    }

    [Fact]
    public void AFullHandOffersEachPitchCardWithinTheAllocationBudget()
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.Place(game.Alice, "Endurance", ZoneType.Hand);
        for (var i = 0; i < 40; i++) game.Place(game.Alice, "Giant Growth", ZoneType.Hand);
        game.SetTurn(game.Bob);
        using var scope = game.Game.EnterScope();
        var context = game.Context();

        var bytes = AllocationMeasurement.MeasureBytes(() =>
            Assert.Equal(40, OfferedPriorityActions.For(context, game.Services.Effects).OfType<PriorityAction.CastSpell>()
                .Count(cast => cast.AlternativeCost is PrintedAlternativeCost { Spec.Keyword: AlternativePriceKeyword.Evoke }))).AtMost(4_000_000);
        output.WriteLine($"Allocated {bytes:N0} bytes for 40 pitch offers.");
    }

    [Theory]
    [InlineData("white", ManaColor.White)]
    [InlineData("blue", ManaColor.Blue)]
    [InlineData("black", ManaColor.Black)]
    [InlineData("red", ManaColor.Red)]
    [InlineData("green", ManaColor.Green)]
    public void ThePrintedColorIsTheOneExiled(string words, ManaColor color)
    {
        var price = Assert.IsType<PrintedAlternativeCostSpec>(
            PrintedAlternativeCostParser.TryParseKeyword($"Evoke—Exile a {words} card from your hand."));
        Assert.Equal(ManaCost.Zero, price.Mana);
        var part = Assert.Single(price.Parts);
        Assert.Equal(1, part.Count);
        Assert.Equal(AlternativeCostAction.ExileFromHand, part.Action);
        Assert.Equal(color, part.Filter.Color);
    }
}
