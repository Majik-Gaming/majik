using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Combat;

public sealed class CombatDamagePriorityTests
{
    private const StepStateType Damage = StepStateType.CombatDamage;

    // CR 510.4, 702.4c–d, 702.7c: retain eligibility from the first step
    // and check current double strike in the second.
    [Theory]
    [InlineData("", "First strike", false, true)]
    [InlineData("First strike", "", true, false)]
    [InlineData("Double strike", "First strike", true, false)]
    [InlineData("Double strike", "", true, false)]
    [InlineData("First strike", "Double strike", true, true)]
    [InlineData("", "Double strike", false, true)]
    [InlineData("Both", "Both", true, true)]
    public async Task AChangeInStrikeAbilitiesUsesBothStepsRules(
        string initially, string later, bool earlyHit, bool lateHit)
    {
        using var game = Table();
        var early = Creature(game, game.Alice, "Early", 1, 1, "First strike");
        var changing = Creature(game, game.Alice, "Changing", 2, 2);
        var markers = AddKeywords(changing, initially);
        var hits = game.Record<CombatDamageDealtEvent>();
        Attack(game, early, changing);
        game.Script(game.Alice).QueuePriorityAt(Damage, _ =>
        {
            Assert.Equal(earlyHit ? 17 : 19, game.Bob.LifeTotal);
            foreach (var marker in markers) changing.RemoveAbility(marker);
            AddKeywords(changing, later);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(new[] { true, false }.Where(first => first ? earlyHit : lateHit),
            hits.Where(hit => hit.Source == changing).Select(hit => hit.IsFirstStrike));
        Assert.Equal(19 - (earlyHit ? 2 : 0) - (lateHit ? 2 : 0), game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData("blocker", 2)]
    [InlineData("zero power", 2)]
    [InlineData("ordinary", 1)]
    [InlineData("bench", 1)]
    [InlineData("lost strike", 1)]
    [InlineData("no attack", 0)]
    public async Task OnlyCurrentCombatantsCreateASplit(string setup, int expected)
    {
        using var game = Table();
        var attacker = Creature(game, game.Alice, "Attacker", setup == "zero power" ? 0 : 1, 1);
        if (setup is "zero power" or "lost strike")
        {
            var markers = AddKeywords(attacker, "First strike");
            if (setup == "lost strike")
                game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
                {
                    attacker.RemoveAbility(Assert.Single(markers));
                    return PriorityAction.Pass;
                });
        }
        if (setup == "bench") Creature(game, game.Alice, "Bench", 1, 1, "First strike");
        if (setup == "blocker")
        {
            var blocker = Creature(game, game.Bob, "Blocker", 1, 1, "First strike");
            game.Script(game.Bob).QueueBlockers(new([new(blocker, attacker)]));
        }
        if (setup != "no attack") Attack(game, attacker);
        var steps = game.Record<StepStartedEvent>();
        var decisions = new List<(int Step, string Seat)>();
        foreach (var player in game.Players)
        for (var round = 0; round < 3; round++)
            game.Script(player).QueuePriorityAt(Damage, _ =>
            {
                decisions.Add((steps.Count(step => step.StepType == Damage), player.Name));
                return PriorityAction.Pass;
            });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(expected, steps.Count(step => step.StepType == Damage));
        Assert.Equal(Enumerable.Range(1, expected).SelectMany(round =>
            game.Players.Select(player => (round, player.Name))), decisions);
        Assert.Single(steps, step => step.StepType == StepStateType.EndOfCombat);
    }

    [Fact]
    public async Task StepManaEmptiesBeforeSecondAssignmentAndExtraCombatRescans()
    {
        using var game = Table();
        var striker = Creature(game, game.Alice, "Striker", 1, 1, "First strike");
        var regular = Creature(game, game.Alice, "Regular", 1, 1);
        game.Services.Registries.AdditionalCombats.EnqueueAdditional();
        Attack(game, striker);
        Attack(game, regular);
        var starts = new List<ManaDuration[][]>();
        ManaDuration[][]? main = null;
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType == Damage) starts.Add(Pools());
            if (step.StepType == StepStateType.PostCombatMain) main = Pools();
        });
        foreach (var player in game.Players)
            game.Script(player).QueuePriorityAt(Damage, _ =>
            {
                foreach (var duration in Enum.GetValues<ManaDuration>())
                    player.AddManaToPool(ManaCost.Parse("{R}"), default, duration);
                return PriorityAction.Pass;
            });

        await game.RunTurnAsync(game.Alice);

        Assert.Collection(starts,
            first => Assert.All(first, pool => Assert.Empty(pool)),
            second => Assert.All(second, pool => Assert.Equal([ManaDuration.Combat, ManaDuration.Turn], pool)),
            extra => Assert.All(extra, pool => Assert.Equal([ManaDuration.Turn], pool)));
        Assert.NotNull(main);
        Assert.All(main, pool => Assert.Equal([ManaDuration.Turn], pool));

        ManaDuration[][] Pools() => game.Players.Select(p => p.ManaPool.Units.Select(u => u.Lasts).ToArray()).ToArray();
    }

    [Theory]
    [InlineData(false, false, 2)]
    [InlineData(true, true, 1)]
    [InlineData(true, false, 2)]
    public async Task PreventionChangesHitsWithoutChangingTheSteps(
        bool competingShield, bool partialFirst, int riderAmount)
    {
        using var game = Table();
        Attack(game, Creature(game, game.Alice, "Striker", 2, 2, "Double strike"));
        var rider = 0;
        var whole = new PreventNextDamageFromChosenSourceShield(game.Bob, (amount, _) => rider += amount);
        var partial = new PreventNextNDamageToAnyTargetShield(1);
        if (competingShield) game.Services.Replacements.Register<DamageIntent>(partial);
        game.Services.Replacements.Register<DamageIntent>(whole);
        if (competingShield) game.Script(game.Bob).QueueReplacementOrder(partialFirst ? 1 : 0);
        var steps = game.Record<StepStartedEvent>();
        var hits = game.Record<CombatDamageDealtEvent>();
        game.Script(game.Alice).QueuePriorityAt(Damage, _ =>
        {
            Assert.Single(steps, step => step.StepType == Damage);
            Assert.Empty(hits);
            Assert.Equal(20, game.Bob.LifeTotal);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(2, steps.Count(step => step.StepType == Damage));
        Assert.Equal(riderAmount, rider);
        var hit = Assert.Single(hits);
        Assert.False(hit.IsFirstStrike);
        Assert.Equal(competingShield && !partialFirst ? 1 : 2, hit.Amount);
    }

    [Fact]
    public async Task StateBasedActionsAndAPNAPTriggersSettleBetweenTheDamageBatches()
    {
        using var game = Table();
        var attacker = Creature(game, game.Alice, "Attacker", 2, 2, "First strike");
        var blocker = Creature(game, game.Bob, "Blocker", 2, 2, "First strike");
        var ace = Creature(game, game.Alice, "Ace", 1, 1, "Double strike");
        var second = Creature(game, game.Alice, "Second", 1, 1, "Double strike");
        var aliceObserver = Creature(game, game.Alice, "Hit observer", 1, 1);
        var bobObserver = Creature(game, game.Bob, "Dies observer", 1, 1);
        var resolved = new List<string>();
        Register(aliceObserver, new EventTriggerCondition<CreaturesHitPlayer>((hit, _) =>
            hit.Controller == game.Alice && hit.Creatures.Count == 2), "hit");
        Register(bobObserver, Triggers.OnLeavesBattlefield((move, _) =>
            move.FromZone == ZoneType.Battlefield && move.ToZone == ZoneType.Graveyard
            && (move.Card == attacker || move.Card == blocker)), "dies");
        Attack(game, attacker, ace, second);
        game.Script(game.Bob).QueueBlockers(new([new(blocker, attacker)]));
        var starts = game.Record<StepStartedEvent>();
        game.Script(game.Alice).QueuePriorityAt(Damage, ctx =>
        {
            Assert.Single(starts, step => step.StepType == Damage);
            Assert.Equal(ZoneType.Graveyard, attacker.Zone);
            Assert.Equal(ZoneType.Graveyard, blocker.Zone);
            Assert.Equal(3, ctx.Stack.Count);
            Assert.Empty(resolved);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(["dies", "dies", "hit", "hit"], resolved);
        Assert.Equal(16, game.Bob.LifeTotal);

        void Register(Permanent source, ITriggerCondition condition, string label)
        {
            var ability = new TriggeredAbility(source, source.Controller!, condition,
                effects: [new Effect(label, () => resolved.Add(label))]);
            source.AddAbility(ability);
            game.Services.Triggers.RegisterTriggeredAbility(ability);
        }
    }

    [Fact]
    public async Task TurnWideFogPreventsBothDamageBatches()
    {
        using var game = Table();
        Attack(game, Creature(game, game.Alice, "Striker", 2, 2, "Double strike"));
        game.Services.Replacements.Register(new PreventAllCombatDamageShield());
        var starts = game.Record<StepStartedEvent>();
        var hits = game.Record<CombatDamageDealtEvent>();
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(2, starts.Count(step => step.StepType == Damage));
        Assert.Empty(hits);
        Assert.Equal(20, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task SplitCombatCountsBothCommanderHits()
    {
        using var game = new TestGame(format: GameFormat.Commander,
            alice: new(Deck: ["Plains"], Commanders: ["Isamaru, Hound of Konda"]),
            bob: new(Commanders: ["Ragavan, Nimble Pilferer"]));
        var commander = (Creature)game.Place(game.Alice, game.CommandersOf(game.Alice).Single());
        AddKeywords(commander, "Double strike");
        Attack(game, commander);
        game.Script(game.Alice).QueuePriorityAt(Damage, _ =>
        {
            Assert.Equal(2, game.Game.Commanders.CombatDamageDealt(commander.InstanceId, game.Bob.Id));
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(4, game.Game.Commanders.CombatDamageDealt(commander.InstanceId, game.Bob.Id));
    }

    [Fact]
    public async Task LifelinkCoalescesDamagePerSourceInEachBatch()
    {
        using var game = Table();
        var striker = Creature(game, game.Alice, "Striker", 3, 3, "Double strike");
        AddKeywords(striker, "Lifelink");
        var left = Creature(game, game.Bob, "Left blocker", 0, 6);
        var right = Creature(game, game.Bob, "Right blocker", 0, 6);
        Attack(game, striker);
        game.Script(game.Bob).QueueBlockers(new([new(left, striker), new(right, striker)]));
        var gains = game.Record<LifeChangedEvent>();
        var hits = game.Record<CombatDamageDealtEvent>();
        game.Script(game.Alice).QueueCombatDamage(1, 2);
        game.Script(game.Alice).QueueCombatDamage(2, 1);

        await game.RunTurnAsync(game.Alice);

        Assert.Equal([1, 2, 2, 1], hits.Select(h => h.Amount));
        Assert.Equal([3, 3], gains.Where(g => g.Player == game.Alice).Select(g => g.NewLife - g.PreviousLife));
    }

    private static TestGame Table() => new(alice: new(Deck: ["Forest"]));

    private static Creature Creature(TestGame game, Player owner, string name, int power, int toughness,
        string keyword = "")
    {
        var creature = game.Place(owner, new Creature(name, "{1}", power, toughness));
        AddKeywords(creature, keyword);
        return creature;
    }

    private static KeywordAbility[] AddKeywords(Creature creature, string keyword)
    {
        string[] names = keyword switch { "" => [], "Both" => ["First strike", "Double strike"], _ => [keyword] };
        var abilities = names.Select(name => new KeywordAbility(name, creature, creature.Controller!)).ToArray();
        foreach (var ability in abilities) creature.AddAbility(ability);
        return abilities;
    }

    private static void Attack(TestGame game, params Creature[] creatures) =>
        game.Script(game.Alice).QueueAttackers(new CombatPlan(creatures.Select(c => new AttackerDeclaration(c, game.Bob)).ToArray()));
}
