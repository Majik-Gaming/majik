using Majik.Bot;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class DiscardCastStateTests
{
    [Fact]
    public async Task ACardThatLeftTheOriginalExileDoesNotGetAnotherMadnessOffer()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var card = game.Place(you, "Basking Rootwalla", ZoneType.Hand);
        Fx.DiscardCard(you, card, wasCost: false);
        var exiled = card.Ref;
        game.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Graveyard);
        game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Exile);

        await game.ResolveAsync();

        Assert.NotEqual(exiled, card.Ref);
        Assert.Equal(ZoneType.Exile, card.Zone);
    }

    [Fact]
    public void MayhemWithoutAPriceStillNeedsTheLandPlayRule()
    {
        var land = EmbeddedCardRepository.Shared.GetByName("Oscorp Industries")!;
        Assert.Equal("Mayhem", PrintedCastWays.Of(land)?.Text);
    }

    [Fact]
    public void AGraveyardPermissionFollowsTheDiscardedObjectIntoAForkAndEndsAtTheNextMove()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var card = game.Place(you, "Raging Goblinoids", ZoneType.Hand);
        Fx.DiscardCard(you, card, wasCost: false);
        var discarded = card.Ref;
        var turn = game.Context().TurnNumber;
        var fork = SandboxGame.From(game.Players, new GameRandom(91), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        var otherYou = fork.Game.Players[0];
        var copy = Assert.Single(otherYou.Zones.Graveyard.CardsView);
        Assert.Equal(discarded, ((Card)copy).Ref);
        Assert.Same(copy, Assert.Single(PlayPermissions.Casts(otherYou, fork.Game.Players, otherYou, turn)).Card);

        game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Exile);
        game.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Graveyard);
        Assert.NotEqual(discarded, card.Ref);
        Assert.Empty(PlayPermissions.Casts(you, game.Players, you, turn));
        Assert.Same(copy, Assert.Single(PlayPermissions.Casts(otherYou, fork.Game.Players, otherYou, turn)).Card);
    }

    [Fact]
    public void ADiscardOutletIsPreferredWhenTheBotCanPayBothPrices()
    {
        using var game = new TestGame();
        var owner = game.Alice;
        var outlet = game.Place(owner, "Faithless Looting", ZoneType.Hand);
        var temper = game.Place(owner, "Fiery Temper", ZoneType.Hand);
        var rule = new DiscardCastSetup();
        game.AddMana(owner, "R");

        Assert.False(rule.Prefers(game.Context(owner), new(outlet, null), new(temper, null)));

        game.AddMana(owner, "R");

        Assert.True(rule.Prefers(game.Context(owner), new(outlet, null), new(temper, null)));
    }

    [Theory]
    [InlineData(false, "Basking Rootwalla", "{0}")]
    [InlineData(true, "Basking Rootwalla", "{0}")]
    [InlineData(false, "Fiery Temper", "{R}")]
    [InlineData(true, "Fiery Temper", "{R}")]
    public async Task BothBotsUseTheMadnessOfferAtFourSeats(bool client, string name, string price)
    {
        using var game = new TestGame(carol: new TestSeat(), dave: new TestSeat(), seed: 37);
        var owner = game.Alice;
        var card = game.Place(owner, name, ZoneType.Hand);
        game.SetAgent(owner, client
            ? new BotPlayerAgent(owner, new BotConfig("Burn", Strategy: "heuristic", RandomSeed: 37))
            : new HeuristicBotAgent());
        game.Place(game.Bob, "Grizzly Bears");
        if (price != "{0}") game.AddMana(owner, price);
        var casts = game.Record<SpellCastEvent>();

        Fx.DiscardCard(owner, card, wasCost: false);
        await game.ResolveAsync();

        Assert.True(Assert.Single(casts, entry => entry.Spell.Card == card).FromExile);
        Assert.True(owner.ManaPool.IsEmpty);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void UnmarkedGraveyardCardsGiveNoNewAllocationOrOffer(int count)
    {
        using var ordinary = new TestGame();
        using var mayhem = new TestGame();
        for (var i = 0; i < count; i++)
        {
            ordinary.Place(ordinary.Alice, "Grizzly Bears", ZoneType.Graveyard);
            mayhem.Place(mayhem.Alice, "Raging Goblinoids", ZoneType.Graveyard);
        }

        static int Offers(Player player, TestGame game)
        {
            using var scope = game.Game.EnterScope();
            return PlayPermissions.Casts(player, game.Players, player, game.Game.TurnNumber).Count();
        }

        var oldOffers = 0;
        var newOffers = 0;
        var (baseline, candidate) = AllocationMeasurement.MeasurePairedBytes(
            () => oldOffers = Offers(ordinary.Alice, ordinary),
            () => newOffers = Offers(mayhem.Alice, mayhem));
        candidate.AtMost(baseline.ForGrowthBaseline());
        Assert.Equal(0, oldOffers);
        Assert.Equal(oldOffers, newOffers);
    }
}
