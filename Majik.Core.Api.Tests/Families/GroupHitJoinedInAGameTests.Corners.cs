using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GroupHitJoinedInAGameTests
{
    [Fact]
    public async Task DamageBatchesUseEffectiveTypesAndIgnoreIneligibleReceipts()
    {
        using var game = Seats(4);
        var source = (Permanent)game.Place(game.Alice, Janeway);
        var lethal = Officer(game, "Creature with borrowed type", CardSubtype.Human);
        var early = Officer(game, "First strike officer");
        var prevented = Officer(game, "Prevented officer");
        var zero = Officer(game, "Zero-power officer");
        var other = Officer(game, "Ordinary human", CardSubtype.Human);
        var walkerAttacker = Officer(game, "Officer attacking a planeswalker");
        var battleAttacker = Officer(game, "Officer attacking a battle");
        var walker = game.Place(game.Carol, "Jace Beleren");
        var dave = game.Players[3];
        game.Script(dave).QueueChoice(_ => [game.Carol]);
        var battle = (Permanent)await game.EnterAsync(dave, "Invasion of Gobakhan // Lightshield Array");
        await game.ResolveAsync();
        var blocker = (Permanent)game.Place(game.Bob, "Goblin Piker");
        game.Services.Effects.Register(TypeEffects.AddSubtype(lethal, CardSubtype.Officer));
        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(lethal, "Trample"));
        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(early, "First strike"));
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(zero, -2, 0));
        var shield = (Permanent)game.Place(dave, "Sol Ring");
        game.Services.Replacements.Register(new PreventAllDamageToPlayerShield(shield));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(blocker, lethal)]));
        game.Script(game.Alice).QueueAttackers(new CombatPlan(
            [new(lethal, game.Bob), new(early, game.Bob), new(zero, game.Carol), new(other, game.Carol),
                new(walkerAttacker, walker), new(battleAttacker, battle), new(prevented, dave)]));
        var grouped = new List<(Player? Player, int? Amount)>();
        game.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(record =>
        {
            if (record.Ability is TriggeredAbility firing && firing.Source == source)
                grouped.Add((firing.TriggeringPlayer, firing.TriggeringAmount));
        });
        var order = new List<string>();
        game.Services.EventBus.Subscribe<CardDrawnEvent>(draw =>
        {
            if (draw.Player == game.Alice && draw.Ordinal > 1) order.Add("draw");
        });
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true, Name: "Officer Token" })
                order.Add("token");
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(ZoneType.Graveyard, lethal.Zone);
        Assert.Equal((17, 18, 20), (game.Bob.LifeTotal, game.Carol.LifeTotal, dave.LifeTotal));
        Assert.Equal(1, battle.Counters.Count(CounterType.Defense));
        Assert.Equal(new int?[] { 2, 1 }, grouped.Select(firing => firing.Amount));
        Assert.All(grouped, firing => Assert.Same(game.Bob, firing.Player));
        Assert.Equal(new[] { "draw", "token", "draw", "token" }, order);

        var token = OfficerTokens(game.Alice).First();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(token, game.Bob)]));
        await game.RunTurnAsync(game.Alice, turn: 3);
        Assert.Equal(16, game.Bob.LifeTotal);
        Assert.Equal(3, OfficerTokens(game.Alice).Count());
    }

    [Fact]
    public async Task AnEmptyLibraryStillLetsTheTokenEnterBeforeThePlayerLoses()
    {
        using var game = new TestGame(alice: new(Deck: ["Island"]), carol: new(), dave: new());
        game.Place(game.Alice, Janeway);
        var attacker = Officer(game, "Officer");
        var moved = game.Record<CardMovedEvent>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));

        await game.RunTurnAsync(game.Alice);

        Assert.True(game.Alice.HasLost);
        Assert.Single(moved, move => move.ToZone == ZoneType.Battlefield && move.Card.Name == "Officer Token");
    }

    [Fact]
    public async Task CopiedFiringAndForkKeepTheirControllersAfterTheSourceBlinks()
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library),
            carol: new(Deck: ScenarioKit.Library), dave: new());
        var source = (Permanent)game.Place(game.Bob, Janeway);
        source.ChangeController(game.Alice);
        var oldSource = source.Ref;
        var attacker = Officer(game, "Officer");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        SandboxGame? fork = null;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            var entry = Assert.Single(game.Services.Stack.TargetableEntries().OfType<StackEntry>());
            var original = Assert.IsType<TriggeredAbility>(entry.Object);
            var copy = OntoTheStack.CopyTriggeredMode(game.Services.Stack, entry, game.Carol, game.Services.EventBus);
            Assert.Same(game.Alice, original.ControllerWhenTriggered);
            Assert.Same(game.Carol, copy.Controller);
            game.Leave(source, ZoneType.Exile);
            game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
            Assert.NotEqual(oldSource, source.Ref);
            Assert.Same(game.Bob, source.Controller);
            fork = SandboxGame.From(game.Players, new GameRandom(19), _ => new ScriptedAgent { PlainAnswers = true },
                game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
            Assert.True(fork.State.IsComplete);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Single(OfficerTokens(game.Alice));
        Assert.Single(OfficerTokens(game.Carol));
        Assert.Empty(OfficerTokens(game.Bob));
        Assert.Equal(2, game.Alice.Zones.Hand.Count);
        Assert.Equal(1, game.Carol.Zones.Hand.Count);

        var branch = Assert.IsType<SandboxGame>(fork);
        Assert.Equal(2, branch.Game.Services.Stack.Count);
        using (branch.UncheckedDriver.Open())
        {
            _ = branch.Game.ConcedeWhenNextChecked(branch.Game.Players[2]);
            await branch.UncheckedDriver.PriorityRoundAsync();
        }
        Assert.Single(OfficerTokens(branch.Game.Players[0]));
        Assert.Empty(OfficerTokens(branch.Game.Players[2]));
        Assert.Single(OfficerTokens(game.Carol));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void GroupingVisitsTheHitReceiptsAndAnnouncesOneFiring(int count)
    {
        using var game = new TestGame(bob: new(Life: 200));
        game.Place(game.Alice, Janeway);
        var attackers = Enumerable.Range(0, count).Select(i => Officer(game, $"Officer {i}")).ToArray();
        var groups = game.Record<CreaturesHitPlayer>();

        using (DamageFunnel.Simultaneously())
            foreach (var attacker in attackers)
                DamageFunnel.Deal(game.Bob, 1, attacker, combat: true);

        Assert.Equal(count, groups.Sum(group => group.Hits.Count));
        Assert.Equal(count == 0 ? 0 : 1, game.Services.Triggers.PendingCount);
        Assert.Equal(200 - count, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PhasingDoesNotChangeTheSourceIdentityOrCancelAQueuedFiring(int seats)
    {
        using var game = Seats(seats);
        var source = (Permanent)game.Place(game.Alice, Janeway);
        var attacker = Officer(game, "Officer");
        var original = source.Ref;
        source.SetPhasedStatus(new(game.Alice.Id));
        using (DamageFunnel.Simultaneously())
            DamageFunnel.Deal(game.Bob, 1, attacker, combat: true);
        Assert.Equal(0, game.Services.Triggers.PendingCount);

        source.SetPhasedStatus(null);
        using (DamageFunnel.Simultaneously())
            DamageFunnel.Deal(game.Bob, 1, attacker, combat: true);
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        source.SetPhasedStatus(new(game.Alice.Id));

        await game.ResolveAsync();

        Assert.Equal(original, source.Ref);
        Assert.Single(game.Alice.Zones.Hand.GetCards());
        Assert.Single(OfficerTokens(game.Alice));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AJoinedSubtypeHitCanAskAnInterveningCondition(bool hold)
    {
        const string head = "Whenever one or more Warriors you control deal combat damage to an opponent";
        var frame = TriggerProductGame.Frame(head, "if you control an artifact, scry 1 and create a Treasure token");
        Assert.NotNull(TriggeredLineFamily.ProofOf(frame));
        using var game = Seats(4);
        game.Place(game.Alice, DefinitionBuild.Build(
            CardDefinition.Creature("Fixture look-out", "", 1, 4).WithAbility(frame).Build(), game.Alice));
        var relic = game.Place(game.Alice, "Sol Ring");
        var warrior = Officer(game, "Warrior", CardSubtype.Warrior);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(warrior, game.Bob)]));
        if (!hold)
            game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
            {
                game.Leave(relic, ZoneType.Graveyard);
                return PriorityAction.Pass;
            });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(hold ? 1 : 0, game.Alice.Zones.Battlefield.CardsView.Count(card => card.Name == "Treasure Token"));
    }

    private static IEnumerable<Permanent> OfficerTokens(Player player) =>
        player.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken && card.Name == "Officer Token");
}
