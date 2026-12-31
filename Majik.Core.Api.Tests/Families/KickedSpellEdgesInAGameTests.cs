using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What a kicked spell does when part of what it names has gone.</summary>
[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("targets that leave, offers without enough targets, and copies of a kicked permanent")]
public sealed class KickedSpellEdgesInAGameTests
{
    // CR 601.2c, 608.2b: exactly two are named, and the one that is left still returns.
    [Theory]
    [InlineData("Blood Beckoning", true)]
    [InlineData("Death's Duet", false)]
    [InlineData("Restock", false)]
    public async Task APairOfGraveyardCards_LosesOnlyTheOneThatLeft(string name, bool kicked)
    {
        foreach (var gone in new[] { 0, 1, 2 })
        {
            using var game = NewGame();
            var you = game.Alice;
            var pair = new[] { game.Place(you, "Hill Giant", ZoneType.Graveyard), game.Place(you, "Grizzly Bears", ZoneType.Graveyard) };
            var other = game.Place(you, "Wind Drake", ZoneType.Graveyard);
            var spell = await Cast(game, name, kicked, pair);
            foreach (var card in pair.Take(gone)) Move(game, card, ZoneType.Graveyard, ZoneType.Exile);
            await game.ResolveAsync();

            Assert.Equal(pair.Select((_, index) => index < gone ? ZoneType.Exile : ZoneType.Hand), pair.Select(card => card.Zone));
            Assert.Equal(ZoneType.Graveyard, other.Zone);
            // Restock exiles itself only as it resolves.
            Assert.Equal(name == "Restock" && gone < 2 ? ZoneType.Exile : ZoneType.Graveyard, spell.Zone);
        }
    }

    // CR 601.2c, 702.33g: without a second target only the form that needs one of them can be cast.
    [Theory]
    [InlineData("Jilt", 1)]
    [InlineData("Blood Beckoning", 1)]
    [InlineData("Urborg Repossession", 1)]
    [InlineData("Death's Duet", 2)]
    [InlineData("Restock", 2)]
    public void AFormIsOfferedOnlyWithEveryTarget(string name, int plainNeeds)
    {
        for (var count = 0; count <= 2; count++)
        {
            using var game = NewGame();
            var you = game.Alice;
            for (var index = 0; index < count; index++)
                game.Place(name == "Jilt" ? game.Bob : you, "Hill Giant", name == "Jilt" ? ZoneType.Battlefield : ZoneType.Graveyard);
            game.Place(game.Bob, "Hill Giant", ZoneType.Graveyard);
            game.SetTurn(you);
            var card = game.Place(you, name, ZoneType.Hand);
            game.AddMana(you, "UUUBBBRRRGGG");
            var context = game.Context(you);
            var dry = new OfferDryRun(context, game.Services.Effects);
            var offered = CastOptions.Candidates(you, context).Where(way => way.Card == card && dry.Offer(way) is not null)
                .Select(way => way.Kind).ToArray();

            Assert.Equal(count >= plainNeeds, offered.Any(kind => kind != CastOptions.KickedKind));
            Assert.Equal(count == 2 && plainNeeds == 1, offered.Contains(CastOptions.KickedKind));
        }
    }

    // CR 608.2b: the only target is gone, so the sentence without a target does nothing either.
    [Theory]
    [InlineData("Probe")]
    [InlineData("Aggressive Sabotage")]
    [InlineData("Hypnotic Cloud")]
    public async Task NothingHappensWithoutTheNamedPlayer(string name)
    {
        using var game = NewGame();
        var foe = game.Players[^1];
        foreach (var player in game.Players)
            foreach (var card in new[] { "Forest", "Island", "Swamp" }) game.Place(player, card, ZoneType.Hand);
        await Cast(game, name, kicked: true, foe);
        game.Place(foe, "Leyline of Sanctity");
        await game.ResolveAsync();

        Assert.All(game.Players, player => Assert.Equal((3, 20), (player.Zones.Hand.Count, player.LifeTotal)));
    }

    // CR 400.7, 702.33e, 707.2: neither a permanent that copies a kicked one nor a returned one was kicked.
    [Theory]
    [InlineData("Desolation Angel", "Forest")]
    [InlineData("Desolation Giant", "Grizzly Bears")]
    public async Task ACopyingPermanent_WasNotKicked(string name, string swept)
    {
        using var game = NewGame();
        var you = game.Alice;
        var kicked = await Cast(game, name, kicked: true);
        await game.ResolveAsync();
        var held = game.Players.Select(player => game.Place(player, swept)).ToArray();
        var clone = game.Place(you, "Clone", ZoneType.Hand);
        game.AddMana(you, clone.ManaCost);
        game.Script(you).QueueYesNo(true);
        game.Script(you).QueueChoice(_ => [kicked]);
        Assert.True(await game.CastAsync(you, clone));
        await game.ResolveAsync();

        // That its controller loses these at all shows that it has the copied ability.
        Assert.Equal(held.Select(card => card.Owner == you ? ZoneType.Graveyard : ZoneType.Battlefield), held.Select(card => card.Zone));
    }

    private static TestGame NewGame()
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        return new TestGame(seat, seat, seat, dave: seat);
    }

    private static async Task<Card> Cast(TestGame game, string name, bool kicked, params object[] targets)
    {
        var you = game.Alice;
        var card = game.Place(you, name, ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, card.ManaCost);
        KickerAdditionalCost[] kicker = kicked ? [PrintedCastCosts.Kicker(card)!] : [];
        foreach (var cost in kicker) game.AddMana(you, cost.KickerCost.ToBraceString());
        if (targets.Length > 0) game.Script(you).QueueTargets(targets);
        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(card, [], AdditionalCosts: kicker)));
        return card;
    }

    private static void Move(TestGame game, ICard card, ZoneType from, ZoneType to)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCard(card, from, to, game.Alice);
    }
}
