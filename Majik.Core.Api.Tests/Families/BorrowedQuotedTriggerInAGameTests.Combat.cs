using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class BorrowedQuotedTriggerInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Grilka, 1)]
    public async Task GrilkaBorrowsUntapsAndTramplesForOneDoubledTappedTreasureBatch(int seats)
    {
        using var game = Table(seats);
        var target = (Permanent)game.Place(game.Bob, "Craw Wurm");
        var blocker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        Fx.Tap(target, game.Bob);
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        await CastGrilka(game, target);
        AssertBorrowed(target, game.Alice);
        Assert.False(target.IsTapped);
        Assert.True(BlockLegality.CanAttack(target, out _));

        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(blocker, target)]));
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (intent, _) => intent.IsCombatDamage && intent.TargetPlayer == game.Bob,
            (intent, _) => intent.ReduceByPrevention(1)));
        var batches = game.Record<CardsMovedTogetherEvent>();
        await Attack(game, target, game.Bob);

        Assert.Equal(17, game.Bob.LifeTotal);
        var batch = Assert.Single(batches.Select(e => e.Moves.Moves), moves => moves.Any(move =>
            move.ToZone == ZoneType.Battlefield && move.Card.Name == PredefinedToken.Treasure.TokenName));
        Assert.Equal(6, batch.Count);
        var tokens = AssertTreasures(game.Alice, 6);
        AssertRestored(target, game.Bob);
        var mana = tokens[0].Abilities.OfType<ManaAbility>().First();
        Assert.False(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(tokens[0], mana)));
        await game.RunTurnAsync(game.Alice, turn: 3);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(tokens[0], mana)));
        Assert.Equal(5, Treasures(game.Alice).Length);
        Assert.Single(game.Alice.ManaPool.Units);
    }

    [Theory]
    [InlineData(2, "stun")]
    [InlineData(4, "stun")]
    [InlineData(2, "illegal")]
    [InlineData(4, "illegal")]
    [InlineData(2, "blink")]
    [InlineData(4, "blink")]
    [InlineData(2, "blink after")]
    [InlineData(4, "blink after")]
    public async Task OneSlotIsCheckedAtResolutionAndLaterChangesHoldOnlyTheOriginalObject(int seats, string change)
    {
        using var game = Table(seats);
        var target = (Permanent)game.Place(game.Bob, "Hill Giant");
        var source = await AnnounceEntry(game, target);

        if (change == "stun")
        {
            Fx.Tap(target, game.Bob);
            target.Counters.Add(CounterType.Stun);
        }
        else if (change == "illegal")
        {
            target.ChangeController(game.Alice);
            Fx.Tap(target, game.Alice);
        }
        else if (change == "blink") Blink(game, target);
        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();

        if (change == "stun")
        {
            AssertBorrowed(target, game.Alice);
            Assert.True(target.IsTapped);
            Assert.Equal(0, target.Counters.Count(CounterType.Stun));
        }
        else if (change == "illegal")
        {
            AssertRestored(target, game.Alice);
            Assert.True(target.IsTapped);
        }
        else
        {
            if (change == "blink after")
            {
                AssertBorrowed(target, game.Alice);
                Blink(game, target);
            }
            AssertRestored(target, game.Bob);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheNewControllerGetsBothDoubleStrikeFiringsEvenAfterTheBorrowerIsGone(int seats)
    {
        using var game = Table(seats);
        var target = (Permanent)game.Place(game.Bob, "Hill Giant");
        var later = game.Players.Last();
        var source = await AnnounceEntry(game, target, later);
        await game.ResolveAsync();
        game.Leave(source, ZoneType.Graveyard);
        game.Services.Effects.Register(ControlEffects.GainUntilEndOfTurn(target, later));
        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(target, "Double strike"));
        AssertBorrowed(target, later);
        var firings = new List<(object Source, Player Controller, int? Amount)>();
        game.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(fired =>
        {
            var trigger = Assert.IsType<TriggeredAbility>(fired.Ability);
            firings.Add((trigger.Source, trigger.Controller, trigger.TriggeringAmount));
        });
        await Attack(game, target, game.Alice);

        Assert.Equal([(target, later, 3), (target, later, 3)], firings);
        Assert.Equal(14, game.Alice.LifeTotal);
        AssertTreasures(later, 6);
        Assert.Empty(game.Players.Where(p => p != later).SelectMany(Treasures));
        AssertRestored(target, game.Bob);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task FullPreventionAndDamageToAPlaneswalkerDoNotFireTheQuote(int seats, bool walker)
    {
        using var game = Table(seats);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        await CastGrilka(game, target);
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        if (walker)
        {
            var attacked = PlaceWalker(game);
            game.Script(game.Alice).QueueAttackers(new CombatPlan([new(target, attacked)]));
            await game.PlayOnAsync(game.Alice, 1, 1);
            Assert.Equal(1, attacked.GetEffectiveLoyalty());
        }
        else
        {
            game.Services.Replacements.Register(new PreventAllCombatDamageShield());
            await Attack(game, target, game.Bob);
        }
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Empty(firings);
        Assert.Empty(game.Players.SelectMany(Treasures));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BothAnnouncedTriggersCanForkAndTheHitCanBeCopiedAfterItsBearerLeaves(int seats)
    {
        using var game = Table(seats);
        var target = (Permanent)game.Place(game.Bob, "Hill Giant");
        var source = await AnnounceEntry(game, target);
        var entry = Fork(game);
        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();
        AssertBorrowed(target, game.Alice);

        using (entry.Driver.Open()) await entry.Driver.PriorityRoundAsync();
        var forkTarget = Assert.IsAssignableFrom<Permanent>(entry.State.CardMap[target.InstanceId]);
        AssertBorrowed(forkTarget, entry.Game.Players[0]);

        SandboxGame? hit = null;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            hit = Fork(game);
            var stack = game.Services.Stack;
            var original = Assert.Single(stack.TargetableEntries().OfType<StackEntry>());
            var copy = OntoTheStack.TryCopyTrigger(stack, original, game.Bob, game.Services.EventBus);
            Assert.NotNull(copy);
            Assert.Equal(3, copy.TriggeringAmount);
            game.Leave(target, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });
        await Attack(game, target, game.Bob);

        AssertTreasures(game.Alice, 3);
        AssertTreasures(game.Bob, 3);
        Assert.NotNull(hit);
        using (hit.Driver.Open()) await hit.Driver.PriorityRoundAsync();
        AssertTreasures(hit.Game.Players[0], 3);
        Assert.Empty(Treasures(hit.Game.Players[1]));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DamageRedirectedFromALoyaltyTargetToAPlayerFiresTheQuote(int seats)
    {
        using var game = Table(seats);
        var target = (Permanent)game.Place(game.Bob, "Hill Giant");
        var walker = PlaceWalker(game);
        var actual = game.Players.Last();
        await CastGrilka(game, target);
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (intent, _) => intent.IsCombatDamage && intent.TargetPlaneswalker == walker,
            (intent, _) => intent with { TargetPlaneswalker = null, TargetPlayer = actual }));
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(target, walker)]));
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();

        await game.PlayOnAsync(game.Alice, 1, 1);

        var firing = Assert.IsType<TriggeredAbility>(Assert.Single(firings).Ability);
        Assert.Same(actual, firing.TriggeringPlayer);
        Assert.Equal(3, firing.TriggeringAmount);
        Assert.Equal(17, actual.LifeTotal);
        Assert.Equal(3, walker.GetEffectiveLoyalty());
        AssertTreasures(game.Alice, 3);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheObjectStillGetsTheQuoteIfItStopsBeingACreatureAsItUntaps(int seats)
    {
        using var game = Table(seats);
        var target = (Permanent)game.Place(game.Bob, "Ornithopter");
        Fx.Tap(target, game.Bob);
        game.Services.EventBus.Subscribe<PermanentUntappedEvent>(untapped =>
        {
            if (untapped.Permanent == target)
                game.Services.Effects.Register(TypeEffects.NotACreature(target));
        });

        await CastGrilka(game, target);

        Assert.False(target.IsEffectivelyCreature());
        AssertBorrowed(target, game.Alice);
    }

    [Fact]
    public async Task AHitOnABattleDoesNotFireTheQuote()
    {
        using var game = Table(4);
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Script(game.Carol).QueueChoice(_ => [game.Bob]);
        var battle = (Permanent)await game.EnterAsync(game.Carol, "Invasion of Gobakhan");
        await game.ResolveAsync();
        await CastGrilka(game, target);

        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(target, battle)]));
        await game.PlayOnAsync(game.Alice, 1, 1);

        Assert.Equal(1, battle.Counters.Count(CounterType.Defense));
        Assert.Empty(game.Players.SelectMany(Treasures));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASecondCleanupDoesNotBringBackTheGrant(int seats)
    {
        using var game = Table(seats);
        var target = (Permanent)game.Place(game.Bob, "Hill Giant");
        var traveler = (Permanent)game.Place(game.Alice, "Doomed Traveler");
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(traveler, 0, 1));
        game.Services.Effects.Register(PtEffects.BecomesPt(traveler, 1, 0));
        await CastGrilka(game, target);
        var steps = game.Record<StepStartedEvent>();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.Cleanup, _ =>
        {
            AssertRestored(target, game.Bob);
            return PriorityAction.Pass;
        });

        await game.PlayOnAsync(game.Alice, 1, 1);

        Assert.Equal(2, steps.Count(step => step.StepType == StepStateType.Cleanup));
        Assert.Contains(game.Alice.Zones.Battlefield.CardsView, card => card is Permanent { IsToken: true } && card.Name.Contains("Spirit", StringComparison.Ordinal));
        AssertRestored(target, game.Bob);
    }

    private static Permanent PlaceWalker(TestGame game) =>
        (Permanent)game.Place(game.Bob, DefinitionBuild.Build(
            CardDefinition.Planeswalker("Fixture Walker", "{3}", 3).Build(), game.Bob));

    private static TestGame Table(int seats)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        return new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null);
    }

    private static async Task<Permanent> CastGrilka(TestGame game, Permanent target)
    {
        game.SetTurn(game.Alice);
        var source = (Permanent)game.Place(game.Alice, Grilka, ZoneType.Hand);
        game.Script(game.Alice).QueueTargets([target]);
        game.AddMana(game.Alice, "5R");
        Assert.True(await game.CastAsync(game.Alice, source));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        return source;
    }

    private static async Task<Permanent> AnnounceEntry(TestGame game, Permanent target, Player? active = null)
    {
        active ??= game.Alice;
        game.SetTurn(active);
        game.Script(game.Alice).QueueTargets([target]);
        var source = (Permanent)await game.EnterAsync(game.Alice, Grilka);
        await DefendingPlayerDamageInAGameTests.Announce(game, active);
        Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        return source;
    }

    private static Task Attack(TestGame game, Permanent target, Player defender)
    {
        var controller = target.Controller!;
        game.Script(controller).QueueAttackers(new CombatPlan([new(target, defender)]));
        return game.PlayOnAsync(controller, 1, 1);
    }

    private static void Blink(TestGame game, Permanent target)
    {
        var original = target.Ref;
        game.Leave(target, ZoneType.Exile);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(target, ZoneType.Exile, ZoneType.Battlefield, target.Owner!);
        Assert.NotEqual(original, target.Ref);
    }

    private static SandboxGame Fork(TestGame game)
    {
        var fork = SandboxGame.From(game.Players, new GameRandom(17), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        Assert.Empty(fork.State.StackCopyIssues);
        Assert.True(fork.State.IsComplete);
        return fork;
    }

    private static void AssertBorrowed(Permanent target, Player controller)
    {
        Assert.Same(controller, target.Controller);
        Assert.True(target.HasEffectiveKeyword("Haste"));
        Assert.True(target.HasEffectiveKeyword("Trample"));
        Assert.Single(target.Abilities.OfType<TriggeredAbility>());
    }

    private static void AssertRestored(Permanent target, Player controller)
    {
        Assert.Same(controller, target.Controller);
        Assert.False(target.HasEffectiveKeyword("Haste"));
        Assert.False(target.HasEffectiveKeyword("Trample"));
        Assert.Empty(target.Abilities.OfType<TriggeredAbility>());
    }

    private static Permanent[] Treasures(Player player) =>
        [.. player.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card =>
            card.IsToken && card.Name == PredefinedToken.Treasure.TokenName)];

    private static Permanent[] AssertTreasures(Player player, int count)
    {
        var made = Treasures(player);
        Assert.Equal(count, made.Length);
        Assert.All(made, token =>
        {
            Assert.True(token.IsTapped);
            Assert.Same(player, token.Controller);
            Assert.Same(player, token.Owner);
        });
        return made;
    }
}
