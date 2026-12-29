using Majik.Bot;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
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
        game.SetAgent(owner, Bot(client, owner));
        game.Place(game.Bob, "Grizzly Bears");
        if (price != "{0}") game.AddMana(owner, price);
        var casts = game.Record<SpellCastEvent>();

        Fx.DiscardCard(owner, card, wasCost: false);
        await game.ResolveAsync();

        Assert.True(Assert.Single(casts, entry => entry.Spell.Card == card).FromExile);
        Assert.True(owner.ManaPool.IsEmpty);
    }

    // CR 601.2h. The mana of the outlet is in the pool while its discard is chosen.
    [Theory]
    [InlineData(false, 2, "Mountain")]
    [InlineData(true, 2, "Mountain")]
    [InlineData(false, 3, "Fiery Temper")]
    [InlineData(true, 3, "Fiery Temper")]
    public async Task BotsCountThePriceOfTheOutletBeforeTheyDiscardAMadnessCard(bool client, int lands, string discarded)
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library));
        var owner = game.Alice;
        for (var i = 0; i < lands; i++) game.Place(owner, "Mountain");
        var outlet = game.Place(owner, "Thrill of Possibility", ZoneType.Hand);
        game.Place(owner, "Fiery Temper", ZoneType.Hand);
        for (var i = 0; i < 3; i++) game.Place(owner, "Mountain", ZoneType.Hand);
        game.SetAgent(owner, Bot(client, owner));
        game.SetTurn(owner);
        var discards = game.Record<DiscardedEvent>();

        Assert.True(await game.CastAsync(owner, outlet));
        await game.ResolveAsync();

        Assert.Equal(discarded, Assert.Single(discards).Card.Name);
        Assert.Equal(lands == 3 ? 17 : 20, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    public async Task BotsDiscardOnlyTheMadnessCardsTheirManaCovers(bool client, int lands)
    {
        using var game = new TestGame();
        var owner = game.Alice;
        for (var i = 0; i < lands; i++) game.Place(owner, "Mountain");
        // Without the madness policy the bots discard the costliest cards first.
        for (var i = 0; i < 2; i++) game.Place(owner, "Craw Wurm", ZoneType.Hand);
        for (var i = 0; i < 2; i++) game.Place(owner, "Fiery Temper", ZoneType.Hand);
        game.SetAgent(owner, Bot(client, owner));
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "2B");
        var discards = game.Record<DiscardedEvent>();

        Assert.True(await game.CastAsync(game.Bob, game.Place(game.Bob, "Mind Rot", ZoneType.Hand), owner));
        await game.ResolveAsync();

        Assert.Equal(lands, discards.Count(entry => entry.Card.Name == "Fiery Temper"));
        Assert.Equal(20 - 3 * lands, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(false, "Raging Goblinoids", true)]
    [InlineData(true, "Raging Goblinoids", true)]
    [InlineData(false, "Electro's Bolt", true)]
    [InlineData(true, "Electro's Bolt", true)]
    [InlineData(false, "Raging Goblinoids", false)]
    [InlineData(true, "Raging Goblinoids", false)]
    public async Task BothBotsCastADiscardedMayhemCardInTheirMainPhaseAtFourSeats(bool client, string name, bool discard)
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library), carol: new TestSeat(), dave: new TestSeat());
        var owner = game.Alice;
        for (var i = 0; i < 3; i++) game.Place(owner, "Mountain");
        game.Place(game.Bob, "Hill Giant");
        var card = game.Place(owner, name, discard ? ZoneType.Hand : ZoneType.Library);
        game.SetAgent(owner, Bot(client, owner));
        var casts = game.Record<SpellCastEvent>();
        var gone = false;
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (gone || step.StepType != StepStateType.Draw) return;
            gone = true;
            if (discard) Fx.DiscardCard(owner, card, wasCost: false);
            else game.Services.Zones.MoveCard(card, ZoneType.Library, ZoneType.Graveyard);
        });

        await game.RunTurnAsync(owner);

        Assert.True(gone);
        Assert.Equal(discard, casts.Any(entry => entry.Spell.Card == card));
    }

    private static IPlayerAgent Bot(bool client, Player owner) => client
        ? new BotPlayerAgent(owner, new BotConfig("Burn", Strategy: "heuristic", RandomSeed: 37)) : new HeuristicBotAgent();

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
