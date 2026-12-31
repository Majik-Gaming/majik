using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class TopCardThreeSeatTests
{
    [Theory]
    [ThreeSeatCase("Cutthroat Negotiator", 1, OpponentWordings.EachPlayer, "Treasure")]
    [ThreeSeatCase("Storm Fleet Negotiator", 2, OpponentWordings.EachPlayer, "Map")]
    [ThreeSeatCase("Rousing of Souls", 1, OpponentWordings.EachPlayer, "Spirit")]
    [ThreeSeatCase("Selvala's Charge", 1, OpponentWordings.EachPlayer, "Elephant")]
    public async Task ParleyMakesTokensBeforeAllThreePlayersDraw(string name, string token)
    {
        using var game = new TestGame(new(Deck: ["Grizzly Bears", "Grizzly Bears"]), new(Deck: ["Island"]),
            new(Deck: ["Air Elemental"]));
        var you = game.Alice;
        game.SetTurn(you);
        var attacks = token is "Treasure" or "Map";
        var source = game.Place(you, name, attacks ? ZoneType.Battlefield : ZoneType.Hand);
        var reveals = game.Record<CardRevealedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        var tokenCounts = new List<int>();
        game.Services.EventBus.Subscribe<CardDrawnEvent>(_ =>
        {
            if (reveals.Count == 3) tokenCounts.Add(Tokens());
        });

        if (source is Permanent attacker)
        {
            attacker.ClearSummoningSickness();
            game.Script(you).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Bob)]));
            await game.RunTurnAsync(you);
        }
        else
        {
            game.AddMana(you, name == "Rousing of Souls" ? "{2}{W}" : "{4}{G}");
            Assert.True(await game.CastAsync(you, source));
            await game.ResolveAsync();
        }

        Assert.Equal(game.Players, reveals.Select(e => e.Player));
        Assert.All(reveals, e => Assert.Null(e.Viewers));
        Assert.Equal(reveals.Select(e => e.Card), draws.TakeLast(3).Select(e => e.Card));
        Assert.Equal(new[] { 2, 2, 2 }, tokenCounts);
        Assert.Equal(2, Tokens());

        int Tokens() => you.Zones.Battlefield.CardsView.Count(card => card.Name == token + " Token");
    }

    [Fact]
    [ThreeSeatProof("Duskmantle Seer", 2, OpponentWordings.EachPlayer)]
    public async Task EachPlayersOwnTopCardSetsTheirLossBeforeItMoves()
    {
        using var game = new TestGame(new(Deck: ["Grizzly Bears"]), new(Deck: ["Island"]), new(Deck: ["Air Elemental"]));
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Duskmantle Seer");
        var reveals = game.Record<CardRevealedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        var before = game.Players.Select(player => player.LifeTotal).ToArray();
        var tops = game.Players.Select(player => player.Zones.Library.CardsView[0]).ToArray();
        // The bus contains what a subscriber throws, so it records and the test asserts.
        var allInLibrary = new List<bool>();
        game.Services.EventBus.Subscribe<LifeChangedEvent>(_ => allInLibrary.Add(tops.All(top => top.Zone == ZoneType.Library)));

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal([true, true], allInLibrary);

        Assert.Equal(tops, reveals.Select(e => e.Card));
        Assert.Equal(new[] { 2, 0, 5 }, before.Zip(game.Players, (life, player) => life - player.LifeTotal));
        Assert.All(tops, top => Assert.Equal(ZoneType.Hand, top.Zone));
        Assert.Empty(draws);
    }

    [Theory]
    [ThreeSeatCase("Ink Dissolver", 1, OpponentWordings.EachOpponent, 1, 3, 0)]
    [ThreeSeatCase("Nightshade Schemers", 2, OpponentWordings.EachOpponent, 1, 0, 2)]
    [ThreeSeatCase("Squeaking Pie Grubfellows", 1, OpponentWordings.EachOpponent, 0, 1, 0)]
    [ThreeSeatCase("Sensation Gorger", 1, OpponentWordings.EachPlayer, 4, 1, 0)]
    public async Task RevealingForKinshipReachesTheNamedSeats(string name, int hand, int graveyard, int loss)
    {
        using var game = new TestGame(new(), new(), new());
        var you = game.Alice;
        game.SetTurn(you);
        game.Place(you, name);
        foreach (var seat in game.Players)
        {
            game.Place(seat, "Forest", ZoneType.Hand);
            var cards = Enumerable.Range(0, 5).Select(_ =>
                game.Place(seat, seat == you ? "Woodland Changeling" : "Forest", ZoneType.Library)).ToArray();
            ((Zone)seat.Zones.Library).ReorderLibraryTop(cards);
        }

        var before = game.Bob.LifeTotal;
        game.Script(you).QueueYesNo(true);
        game.Script(you).QueueLibraryPick(offered => offered.SingleOrDefault());
        var reveals = game.Record<CardRevealedEvent>();

        await game.BeginStepAsync(StepStateType.Upkeep);

        var reveal = Assert.Single(reveals, e => e.Viewers is null);
        Assert.Equal("Woodland Changeling", reveal.Card.Name);
        Assert.Equal(hand == 4 ? 4 : 1, you.Zones.Hand.Count);
        Assert.Equal(hand == 4 ? 1 : 0, you.Zones.Graveyard.Count);
        Assert.All(game.Players.Skip(1), opponent =>
        {
            Assert.Equal(hand, opponent.Zones.Hand.Count);
            Assert.Equal(graveyard, opponent.Zones.Graveyard.Count);
            Assert.Equal(before - loss, opponent.LifeTotal);
        });
    }
}
