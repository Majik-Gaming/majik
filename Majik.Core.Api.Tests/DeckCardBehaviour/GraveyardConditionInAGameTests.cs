using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class GraveyardConditionInAGameTests
{
    private const string Bridge = "Bridge from Below";
    public enum Journey { Stayed, Left, Returned }

    public static TheoryData<int, bool, Journey> Cases
    {
        get
        {
            var cases = new TheoryData<int, bool, Journey>();
            foreach (var seats in new[] { 2, 3, 4 })
            foreach (var mine in new[] { true, false })
            foreach (var journey in Enum.GetValues<Journey>())
                cases.Add(seats, mine, journey);
            return cases;
        }
    }

    private static TestGame Table(int seats) => new(bob: new(Deck: ["Island", "Island"]),
        carol: seats >= 3 ? new() : null, dave: seats >= 4 ? new() : null, playersGame: true);

    private static async Task Cast(TestGame game, Player caster, string name, string mana, params object[] targets)
    {
        var spell = game.Place(caster, name, ZoneType.Hand);
        game.AddMana(caster, mana);
        Assert.True(await game.CastAsync(caster, spell, targets), name);
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context());
    }

    private static async Task StackTriggers(TestGame game) =>
        Assert.True(await game.Services.Triggers.PutPendingTriggersOnStackAsync(
            game.Alice, game.Players.ToDictionary(p => p, p => (IPlayerAgent)game.Script(p)), game.Context()));

    private static async Task Kill(TestGame game, Card victim)
    {
        await Cast(game, game.Bob, "Murder", "1BB", victim);
        await StackTriggers(game);
    }

    private static async Task Respond(TestGame game, Card source, Journey journey)
    {
        if (journey == Journey.Stayed) return;
        var original = source.Ref;
        game.Script(game.Alice).QueueTargets([game.Alice]);
        await Cast(game, game.Alice, "Endurance", "1GG");
        await StackTriggers(game);
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context());
        Assert.Equal(ZoneType.Library, source.Zone);
        if (journey == Journey.Left) return;

        await Cast(game, game.Bob, "Thought Scour", "U", game.Alice);
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.NotEqual(original, source.Ref);
    }

    // CR 400.7, 603.4, 603.10a, 608.2a. Both printed conditions ask about the firing's own object.
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task BothAbilitiesRecheckTheOriginalObject(int seats, bool mine, Journey journey)
    {
        using var game = Table(seats);
        var bridge = game.Place(game.Alice, Bridge, ZoneType.Graveyard);
        var original = bridge.Ref;
        var failed = game.Record<TriggeredAbilityCounteredEvent>();
        var moves = game.Record<CardMovedEvent>();
        await Kill(game, game.Place(mine ? game.Alice : game.Players[^1], "Grizzly Bears"));
        var trigger = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Stack.GetAll()));
        Assert.Equal(original, trigger.SourceObject);
        await Respond(game, bridge, journey);
        Assert.Same(trigger, Assert.Single(game.Services.Stack.GetAll()));
        await game.ResolveAsync();

        bool stayed = journey == Journey.Stayed;
        Assert.Equal(stayed && mine ? 1 : 0, Zombies(game.Alice));
        Assert.Equal(journey == Journey.Left ? ZoneType.Library :
            stayed && !mine ? ZoneType.Exile : ZoneType.Graveyard, bridge.Zone);
        Assert.Equal(stayed && !mine ? 1 : 0, moves.Count(m => m.Card == bridge && m.ToZone == ZoneType.Exile));
        if (stayed) Assert.Empty(failed);
        else Assert.Equal(TriggeredAbilityCounteredEvent.InterveningIfFailed, Assert.Single(failed).Reason);
    }

    private static int Zombies(Player player) => player.Zones.Battlefield.CardsView.Count(c => c.Name == "Zombie Token");

    // CR 603.3b, 603.4. Both Bridges watch every death. A firing whose own Bridge has been exiled does nothing.
    [Theory]
    [InlineData(2, true, 1)]
    [InlineData(4, true, 1)]
    [InlineData(2, true, 2)]
    [InlineData(2, false, 2)]
    [InlineData(4, true, 2)]
    [InlineData(4, false, 2)]
    public async Task SeveralBridgesAndDeathsTogetherFollowTheChosenOrder(int seats, bool zombiesFirst, int ownDeaths)
    {
        using var game = Table(seats);
        Card[] bridges = [game.Place(game.Alice, Bridge, ZoneType.Graveyard), game.Place(game.Alice, Bridge, ZoneType.Graveyard)];
        for (var i = 0; i < ownDeaths; i++) game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Players[^1], "Grizzly Bears");
        game.Script(game.Alice).QueueTriggerOrder(mine =>
        {
            Assert.Equal(bridges.Length * (ownDeaths + 1), mine.Count);
            var exiles = mine.Where(t => ReferenceEquals(t.Condition,
                ((Card)t.Source).Abilities.OfType<TriggeredAbility>().Last().Condition)).ToList();
            Assert.Equal(2, exiles.Count);
            var zombies = mine.Except(exiles).ToList();
            // The last one put on the stack resolves first.
            return zombiesFirst ? [.. exiles, .. zombies] : [.. zombies, .. exiles];
        });
        await Cast(game, game.Alice, "Damnation", "2BB");
        await StackTriggers(game);
        await game.ResolveAsync();
        Assert.Equal(zombiesFirst ? bridges.Length * ownDeaths : 0, Zombies(game.Alice));
        Assert.All(bridges, bridge => Assert.Equal(ZoneType.Exile, bridge.Zone));
    }

    // CR 113.6b. Neither ability works from the battlefield, and neither watches a permanent that is no creature.
    [Theory]
    [InlineData(ZoneType.Battlefield, "Grizzly Bears")]
    [InlineData(ZoneType.Hand, "Grizzly Bears")]
    [InlineData(ZoneType.Graveyard, "Sol Ring")]
    public void BridgeWatchesOnlyCreaturesAndOnlyFromTheGraveyard(ZoneType zone, string leaving)
    {
        using var game = Table(2);
        var bridge = game.Place(game.Alice, Bridge, zone);
        foreach (var owner in new[] { game.Alice, game.Bob })
            game.Leave(game.Place(owner, leaving), ZoneType.Graveyard);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        Assert.Equal(zone, bridge.Zone);
    }

    // CR 603.10a. The trigger looks back, when Bridge was still on the battlefield.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ABridgeDestroyedWithTheCreatureDoesNotTrigger(bool mine)
    {
        using var game = Table(2);
        var bridge = game.Place(game.Alice, Bridge);
        game.Place(mine ? game.Alice : game.Bob, "Grizzly Bears");
        await Cast(game, game.Alice, "Akroma's Vengeance", "4WW");
        Assert.Equal(ZoneType.Graveyard, bridge.Zone);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        await Kill(game, game.Place(game.Alice, "Grizzly Bears"));
        await game.ResolveAsync();
        Assert.Equal(1, Zombies(game.Alice));
    }

    // CR 800.4a. The creature's owner leaving does not stop the exile. Bridge's owner leaving takes the firing along.
    [Theory]
    [InlineData(3, true)]
    [InlineData(3, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task APlayerLeavesWhileTheExileWaits(int seats, bool bridgeOwner)
    {
        using var game = Table(seats);
        var bridge = game.Place(game.Alice, Bridge, ZoneType.Graveyard);
        await Kill(game, game.Place(game.Players[^1], "Grizzly Bears"));
        Assert.Single(game.Services.Stack.GetAll());
        (bridgeOwner ? game.Alice : game.Players[^1]).LoseLife(50);
        game.CheckStateBasedActions();
        await game.ResolveAsync();
        Assert.Empty(game.Services.Stack.GetAll());
        Assert.Equal(bridgeOwner, bridge.HasLeftTheGame);
        if (!bridgeOwner) Assert.Equal(ZoneType.Exile, bridge.Zone);
    }

    [Fact]
    public async Task ATeammatesGraveyardIsNeitherYoursNorAnOpponents()
    {
        using var game = new TestGame(carol: new(), dave: new(), playersGame: true,
            seatTeams: System.Collections.Immutable.ImmutableDictionary<int, int>.Empty
                .Add(0, 1).Add(1, 2).Add(2, 1).Add(3, 2));
        var bridge = game.Place(game.Alice, Bridge, ZoneType.Graveyard);
        var bear = game.Place(game.Carol, "Grizzly Bears");
        await Cast(game, game.Bob, "Murder", "1BB", bear);
        Assert.Equal(ZoneType.Graveyard, bear.Zone);
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        Assert.Equal(ZoneType.Graveyard, bridge.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void StrictAdmission(int seats)
    {
        Assert.Empty(CardPlayability.RefusedIn([Bridge, "Murder", "Grizzly Bears", "Thought Scour", "Endurance"],
            EmbeddedCardRepository.Shared, seats));
        Assert.Single(CardPlayability.RefusedIn(["Prized Amalgam"], EmbeddedCardRepository.Shared, seats));
    }

    // CR 603.3, 603.4. Exercise the same condition in each zone, including before the
    // first firing goes on the stack. Only the new object's own trigger can gain life.
    [Theory]
    [InlineData(ZoneType.Graveyard)]
    [InlineData(ZoneType.Exile)]
    [InlineData(ZoneType.Hand)]
    [InlineData(ZoneType.Command)]
    public async Task WaitingFiringKeepsItsSourceAcrossZoneChangesAndAFork(ZoneType zone)
    {
        using var game = new TestGame();
        var frame = new TriggeredAbilityDef(
            new TriggerDef.ObjectLeaves(TriggerPlayer.APlayer, ObjectFilter.Is(CardType.Creature), DepartureEvent.Dies),
            new EffectDef.GainLife(new QuantityDef.Fixed(1)))
        {
            FunctionsIn = zone,
            If = new ConditionDef.SourceInZone(zone),
        };
        var source = game.Place(game.Alice, (Card)DefinitionBuild.Build(
            CardDefinition.Enchantment("Zone watcher", "").WithAbility(frame), game.Alice), zone);
        var first = game.Place(game.Alice, "Grizzly Bears");
        var second = game.Place(game.Alice, "Grizzly Bears");
        var original = source.Ref;
        game.Leave(first, ZoneType.Graveyard);
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        game.Services.Zones.MoveCard(source, zone, ZoneType.Library);
        game.Services.Zones.MoveCard(source, ZoneType.Library, zone);
        Assert.NotEqual(original, source.Ref);
        var fork = SandboxGame.From(game.Players, new GameRandom(104), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete, string.Join(", ", fork.State.OccurrenceIssues));
        Assert.Equal(1, fork.Game.Services.Triggers.PendingCount);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Equal(0, fork.Game.Services.Triggers.PendingCount);
        Assert.Empty(fork.Game.Services.Stack.GetAll());
        Assert.Equal(20, fork.Game.Players[0].LifeTotal);
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.Equal(20, game.Alice.LifeTotal);
        game.Leave(second, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(21, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task ReturnedCardFiresIndependentlyAboveTheOldFiring(int seats, bool mine)
    {
        using var game = Table(seats);
        var bridge = game.Place(game.Alice, Bridge, ZoneType.Graveyard);
        var original = bridge.Ref;
        var first = game.Place(mine ? game.Alice : game.Bob, "Grizzly Bears");
        var second = game.Place(mine ? game.Alice : game.Bob, "Grizzly Bears");
        var failed = game.Record<TriggeredAbilityCounteredEvent>();
        await Kill(game, first);
        await Respond(game, bridge, Journey.Returned);
        var returned = bridge.Ref;
        await Kill(game, second);
        var sources = game.Services.Stack.GetAll().Cast<TriggeredAbility>().Select(t => t.SourceObject).ToArray();
        Assert.Equal(2, sources.Length);
        Assert.Contains(original, sources);
        Assert.Contains(returned, sources);
        await game.ResolveAsync();

        Assert.Equal(mine ? 1 : 0, Zombies(game.Alice));
        Assert.Equal(mine ? ZoneType.Graveyard : ZoneType.Exile, bridge.Zone);
        Assert.Equal(original, Assert.IsType<TriggeredAbility>(Assert.Single(failed).Ability).SourceObject);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ForkCarriesTheOriginalSourceAndResolvesOnlyInTheCopy(int seats, bool mine, Journey journey)
    {
        using var game = Table(seats);
        var bridge = game.Place(game.Alice, Bridge, ZoneType.Graveyard);
        var original = bridge.Ref;
        await Kill(game, game.Place(mine ? game.Alice : game.Bob, "Grizzly Bears"));
        await Respond(game, bridge, journey);

        var fork = SandboxGame.From(game.Players, new GameRandom(103), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete, string.Join(", ", fork.State.StackCopyIssues) + string.Join(", ", fork.State.OccurrenceIssues));
        var copied = Assert.IsType<TriggeredAbility>(Assert.Single(fork.Game.Services.Stack.GetAll()));
        Assert.Equal(original, copied.SourceObject);
        Assert.Same(fork.State.CardMap[bridge.InstanceId], copied.Source);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Empty(fork.Game.Services.Stack.GetAll());
        Assert.Equal(journey == Journey.Stayed && mine ? 1 : 0, Zombies(fork.Game.Players[0]));
        Assert.Equal(journey == Journey.Left ? ZoneType.Library :
            journey == Journey.Stayed && !mine ? ZoneType.Exile : ZoneType.Graveyard, fork.State.CardMap[bridge.InstanceId].Zone);
        Assert.Equal(0, Zombies(game.Alice));
        Assert.Equal(journey == Journey.Left ? ZoneType.Library : ZoneType.Graveyard, bridge.Zone);
        Assert.Single(game.Services.Stack.GetAll());
    }

    // The entry condition concerns the arriving creature. The delayed return must name the original
    // graveyard object even if it already left before the delay was created (CR 603.7c).
    [Theory]
    [InlineData(2, Journey.Stayed)]
    [InlineData(2, Journey.Left)]
    [InlineData(2, Journey.Returned)]
    [InlineData(4, Journey.Stayed)]
    [InlineData(4, Journey.Left)]
    [InlineData(4, Journey.Returned)]
    public async Task DelayedReturnCannotAcquireANewGraveyardObject(int seats, Journey journey)
    {
        using var game = new TestGame(bob: new(Deck: ["Island"]), carol: seats == 4 ? new() : null,
            dave: seats == 4 ? new() : null);
        var source = game.Place(game.Alice, "Prized Amalgam", ZoneType.Graveyard);
        var bear = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        await Cast(game, game.Alice, "Zombify", "3B", bear);
        await StackTriggers(game);
        await Respond(game, source, journey);
        var failed = game.Record<TriggeredAbilityCounteredEvent>();
        await game.ResolveAsync();
        Assert.Empty(failed);
        await game.BeginStepAsync(Majik.Core.StateMachine.StepStateType.End);
        Assert.Equal(journey == Journey.Left ? ZoneType.Library :
            journey == Journey.Stayed ? ZoneType.Battlefield : ZoneType.Graveyard, source.Zone);
        if (journey == Journey.Stayed) Assert.True(((Permanent)source).IsTapped);
    }
}
