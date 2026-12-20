using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class WhiptongueHydraInAGameTests
{
    private const string Hydra = "Whiptongue Hydra";

    [Fact]
    [Validates(Hydra, 2)]
    public async Task AnExiledFlyerCountsAndARegeneratedFlyerDoesNot()
    {
        using var game = new TestGame(carol: new TestSeat(), dave: new TestSeat());
        await game.EnterAsync(game.Alice, "Rest in Peace");
        await game.ResolveAsync();
        var exiled = game.Place(game.Bob, "Serra Angel");
        var protectedFlyer = (Permanent)game.Place(game.Carol, "Cloud Sprite");
        protectedFlyer.AddRegenerationShield();
        var ground = game.Place(game.Players[3], "Grizzly Bears");
        var departures = game.Record<CardMovedEvent>();
        var hydra = (Permanent)await game.EnterAsync(game.Alice, Hydra);

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, exiled.Zone);
        Assert.Equal(ZoneType.Battlefield, protectedFlyer.Zone);
        Assert.Equal(0, protectedFlyer.RegenerationShieldCount);
        Assert.True(protectedFlyer.IsTapped);
        Assert.Equal(ZoneType.Battlefield, ground.Zone);
        Assert.Same(exiled, Assert.Single(departures, move => move.LeavesBattlefield).Card);
        Assert.Equal(1, hydra.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public async Task LiveCreatureAndFlyingCharacteristicsDecideOneBatchAndKalitasContributesAZombie()
    {
        using var game = new TestGame(carol: new TestSeat(), dave: new TestSeat());
        game.Place(game.Alice, "Kalitas, Traitor of Ghet");
        var graveyard = game.Place(game.Alice, "Serra Angel");
        var exiled = (Permanent)game.Place(game.Bob, "Mutavault");
        TypeEffects.RegisterLandAnimation(game.Services.Effects, exiled, CardSubtype.Shapeshifter, 2, 2, grantsHaste: false);
        game.Services.Effects.Register(AbilityEffects.Grant(exiled, "Flying"));
        var lostFlying = (Permanent)game.Place(game.Carol, "Cloud Sprite");
        game.Services.Effects.Register(AbilityEffects.RemoveUntilEndOfTurn(lostFlying, "Flying"));
        var durable = game.Place(game.Players[3], "Zetalpa, Primal Dawn");
        var flyingNoncreature = (Permanent)game.Place(game.Players[3], "Ornithopter");
        game.Services.Effects.Register(TypeEffects.NotACreature(flyingNoncreature));
        var moves = game.Record<CardMovedEvent>();
        var counters = game.Record<CounterAddedEvent>();
        var hydra = (Permanent)await game.EnterAsync(game.Alice, Hydra);

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, graveyard.Zone);
        Assert.Equal(ZoneType.Exile, exiled.Zone);
        Assert.Equal(ZoneType.Battlefield, lostFlying.Zone);
        Assert.Equal(ZoneType.Battlefield, durable.Zone);
        Assert.Equal(ZoneType.Battlefield, flyingNoncreature.Zone);
        var batch = Assert.Single(moves, move => move.Card == exiled).Simultaneous;
        Assert.NotNull(batch);
        Assert.Same(batch, Assert.Single(moves, move => move.Card == graveyard).Simultaneous);
        var zombie = Assert.Single(game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(),
            permanent => permanent.IsToken && permanent.HasSubtype(CardSubtype.Zombie));
        Assert.Same(batch, Assert.Single(moves, move => move.Card == zombie).Simultaneous);
        Assert.Equal(2, Assert.Single(counters, addition => addition.Target == hydra).Amount);
        Assert.Equal(2, hydra.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    [Validates(Hydra, 1)]
    public Task ReachLetsTheHydraBlockAFlyer() => CombatKeywordLinesInAGameTests.Plays(Hydra, "reach");

    [Fact]
    public async Task TheHydrasOwnDepartureDuringTheSweepPreventsItsCounterAward()
    {
        using var game = new TestGame();
        var other = game.Place(game.Bob, "Serra Angel");
        var hydra = (Permanent)await game.EnterAsync(game.Alice, Hydra);
        game.Services.Effects.Register(AbilityEffects.Grant(hydra, "Flying"));
        var counters = game.Record<CounterAddedEvent>();

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, hydra.Zone);
        Assert.Equal(ZoneType.Graveyard, other.Zone);
        Assert.Empty(counters);
    }

    [Fact]
    public async Task APreviousHydraIncarnationDestroysFlyersWithoutAwardingItsCountersToTheReturnedCard()
    {
        using var game = new TestGame();
        var hydra = (Permanent)await game.EnterAsync(game.Alice, Hydra);
        var original = hydra.Ref;
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        var blink = game.Place(game.Alice, "Cloudshift", ZoneType.Hand);
        game.AddMana(game.Alice, "W");
        Assert.True(await game.CastAsync(game.Alice, blink, hydra));
        using (game.Game.EnterScope())
        {
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context());
            Assert.NotEqual(original, hydra.Ref);
            game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context());
        }
        var flyer = game.Place(game.Bob, "Serra Angel");

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, flyer.Zone);
        Assert.Equal(ZoneType.Battlefield, hydra.Zone);
        Assert.Equal(0, hydra.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWaitingOrStackedSweepGivesCountersToItsNestedForksOwnHydra(bool stacked)
    {
        using var live = new TestGame(carol: new TestSeat());
        var flyer = live.Place(live.Bob, "Serra Angel");
        var hydra = (Permanent)await live.EnterAsync(live.Alice, Hydra);
        if (stacked) live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
        var first = Fork(live.Game);
        var nested = Fork(first.Game);

        using (nested.Driver.Open()) await nested.Driver.PriorityRoundAsync();

        Assert.Equal(ZoneType.Graveyard, nested.State.CardMap[flyer.InstanceId].Zone);
        Assert.Equal(1, ((Permanent)nested.State.CardMap[hydra.InstanceId]).Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(ZoneType.Battlefield, first.State.CardMap[flyer.InstanceId].Zone);
        Assert.Equal(0, ((Permanent)first.State.CardMap[hydra.InstanceId]).Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(ZoneType.Battlefield, flyer.Zone);
        Assert.Equal(0, hydra.Counters.Count(CounterType.PlusOnePlusOne));

        static SandboxGame Fork(Majik.Core.Game.Game game)
        {
            var fork = SandboxGame.From(game.Players, new GameRandom(368),
                _ => new ScriptedAgent { PlainAnswers = true },
                game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
            Assert.True(fork.State.IsComplete);
            return fork;
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheHydraCastsAndSweepsInStrictGames(int seats)
    {
        Assert.Empty(CardPlayability.RefusedIn([Hydra], EmbeddedCardRepository.Shared, seats));
        using var game = new TestGame(carol: seats == 4 ? new TestSeat() : null, dave: seats == 4 ? new TestSeat() : null,
            playersGame: true);
        var flyer = game.Place(game.Players[^1], "Serra Angel");
        var hydra = (Permanent)game.Place(game.Alice, Hydra, ZoneType.Hand);
        game.AddMana(game.Alice, "5G");

        Assert.True(await game.CastAsync(game.Alice, hydra));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, hydra.Zone);
        Assert.Equal(ZoneType.Graveyard, flyer.Zone);
        Assert.Equal(1, hydra.Counters.Count(CounterType.PlusOnePlusOne));
    }
}
