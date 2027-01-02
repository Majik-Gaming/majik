using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class BorrowCreatureThreeSeatTests
{
    private const string Spell = "Act of Aggression";

    [Fact]
    [ThreeSeatProof("Grilka, Widowed Warrior", 1, OpponentWordings.AnOpponent)]
    public async Task TheEntryBorrowsFromOneOpponentAndTheCreatureCanHitAnother()
    {
        using var game = new TestGame(carol: new());
        var own = game.Place(game.Alice, "Grizzly Bears");
        var first = (Permanent)game.Place(game.Bob, "Hill Giant");
        var second = (Permanent)game.Place(game.Carol, "Craw Wurm");
        Fx.Tap(second, game.Carol);
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueTargets([second]);
        await game.EnterAsync(game.Alice, "Grilka, Widowed Warrior");
        await game.ResolveAsync();

        var offered = Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates;
        Assert.Contains(first, offered);
        Assert.Contains(second, offered);
        Assert.DoesNotContain(own, offered);
        Assert.Same(game.Bob, first.Controller);
        Assert.Same(game.Alice, second.Controller);
        Assert.False(second.IsTapped);
        Assert.True(second.HasEffectiveKeyword("Haste"));
        Assert.True(second.HasEffectiveKeyword("Trample"));
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(second, game.Bob)]));
        await game.PlayOnAsync(game.Alice, 1, 1);

        Assert.Equal(14, game.Bob.LifeTotal);
        Assert.Equal(20, game.Carol.LifeTotal);
        var treasures = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(card => card.IsToken && card.Name == PredefinedToken.Treasure.TokenName).ToArray();
        Assert.Equal(6, treasures.Length);
        Assert.All(treasures, token => Assert.True(token.IsTapped));
        Assert.Same(game.Carol, second.Controller);
    }

    [Fact]
    [ThreeSeatProof("Willbreaker", 1, OpponentWordings.AnOpponent)]
    public async Task Willbreaker_TakesCreaturesFromEitherOpponentWhenTheyBecomeTargets()
    {
        using var game = new TestGame(carol: new());
        var willbreaker = game.Place(game.Alice, "Willbreaker");
        var own = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var first = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        game.SetTurn(game.Alice);

        foreach (var creature in new[] { own, first, second })
        {
            var growth = game.Place(game.Alice, "Giant Growth", ZoneType.Hand);
            game.AddMana(game.Alice, "G");
            Assert.True(await game.CastAsync(game.Alice, growth, creature));
            await game.ResolveAsync();

            Assert.Same(game.Alice, creature.Controller);
        }

        game.Services.Zones.MoveCardTo(willbreaker, ZoneType.Graveyard);
        Assert.Same(game.Alice, own.Controller);
        Assert.Same(game.Bob, first.Controller);
        Assert.Same(game.Carol, second.Controller);
    }

    [Fact]
    [ThreeSeatProof(Spell, 1, OpponentWordings.AnOpponent)]
    public async Task EitherOpponentCanBeTargetedAndOnlyTheChosenCreatureIsBorrowed()
    {
        using var game = new TestGame(carol: new());
        var own = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var first = (Permanent)game.Place(game.Bob, "Hill Giant");
        var second = (Permanent)game.Place(game.Carol, "Llanowar Elves");
        Fx.Tap(second, game.Carol);
        var card = game.Place(game.Alice, Spell, ZoneType.Hand);
        game.AddMana(game.Alice, "3RR");

        Assert.True(await game.CastAsync(game.Alice, card, second));
        var candidates = Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates;
        Assert.Contains(first, candidates);
        Assert.Contains(second, candidates);
        Assert.DoesNotContain(own, candidates);
        await game.ResolveAsync();

        Assert.Same(game.Bob, first.Controller);
        Assert.Same(game.Alice, second.Controller);
        Assert.False(second.IsTapped);
        Assert.True(second.HasEffectiveKeyword("Haste"));
        game.Services.Effects.ExpireEndOfTurn();
        Assert.Same(game.Carol, second.Controller);
        Assert.False(second.HasEffectiveKeyword("Haste"));
    }
}
