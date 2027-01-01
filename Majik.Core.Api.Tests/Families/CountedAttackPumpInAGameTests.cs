using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CountedAttackPumpInAGameTests
{
    internal const string Count = ", where X is the number of opponents you attacked this turn";
    internal const string Pump = " get +X/+X until end of turn" + Count;

    [Theory]
    [InlineData(2, "creatures you control", 1, false, false)]
    [InlineData(4, "creatures you control", 2, false, false)]
    [InlineData(4, "other creatures you control", 2, true, false)]
    [InlineData(4, "other attacking creatures", 2, true, true)]
    [InlineData(2, "attacking creatures you control", 1, false, true)]
    public async Task DeclaredOpponentsCountOnceAndOnlyThePrintedGroupGetsTheBonus(
        int seats, string group, int bonus, bool other, bool attacking)
    {
        using var table = Table(seats);
        var you = table.Alice;
        var source = PutSource(table, group);
        var ally = Put(table, you);
        var resting = Put(table, you);
        var foe = Put(table, table.Bob);
        var next = seats == 2 ? table.Bob : table.Players[2];
        Declare(table, (source, table.Bob), (ally, next));
        var observed = false;
        table.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ => PriorityAction.Pass);
        table.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            AssertSize(source, other ? 0 : bonus);
            AssertSize(ally, bonus);
            AssertSize(resting, attacking ? 0 : bonus);
            AssertSize(foe, 0);
            observed = true;
            return PriorityAction.Pass;
        });

        await table.RunTurnAsync(you);

        Assert.True(observed);
        Assert.All(new[] { source, ally, resting, foe }, card => AssertSize(card, 0));
    }

    [Theory]
    [InlineData("When this creature enters", "creatures you control" + Pump)]
    [InlineData("Whenever this creature attacks", "creatures you control get +X/+1 until end of turn" + Count)]
    [InlineData("Whenever this creature attacks", "target creature gets +X/+X until end of turn, where X is the number of opponents you attacked last turn")]
    [InlineData("Whenever this creature attacks", "creatures you control get +X/+X until end of turn, where X is the number of creatures you control with an odd mana value")]
    public void TheReaderLeavesOtherEventsAndAmountsUnclaimed(string head, string words) =>
        Assert.Null(TriggerProductGame.TryFrame(head, words));

    [Fact]
    public void ATargetCanUseTheAttackCount()
    {
        var frame = TriggerProductGame.Frame("Whenever this creature attacks", "target creature gets +X/+X until end of turn" + Count);
        var bound = Assert.IsType<EffectDef.WhereX>(frame.Effect);
        var pump = Assert.IsType<EffectDef.ModifyPt>(bound.Then);
        Assert.IsType<QuantityDef.OpponentsAttackedThisTurn>(bound.Amount);
        Assert.Equal((QuantityDef.AnnouncedX, QuantityDef.AnnouncedX), (pump.Power, pump.Toughness));
        Assert.Equal(0, Assert.IsType<Affected.Target>(pump.Who).Slot);
        Assert.Single(frame.Targets);
    }

    [Fact]
    public void AGroupCanUseTheCreatureCount()
    {
        var frame = TriggerProductGame.Frame("Whenever this creature attacks",
            "creatures you control get +X/+X until end of turn, where X is the number of creatures you control");
        var bound = Assert.IsType<EffectDef.WhereX>(frame.Effect);
        var pump = Assert.IsType<EffectDef.ModifyPt>(bound.Then);
        Assert.IsType<Quantity.CountOf>(Assert.IsType<QuantityDef.InView>(bound.Amount).Expression);
        Assert.Equal((QuantityDef.AnnouncedX, QuantityDef.AnnouncedX), (pump.Power, pump.Toughness));
        Assert.IsType<Affected.Each>(pump.Who);
        Assert.Empty(frame.Targets);
    }

    [Fact]
    public async Task FurtherCombatsStackTheirBonusesAndRememberTheOpponentWhoLeft()
    {
        using var table = Table(4);
        var you = table.Alice;
        var source = PutSource(table);
        var other = PutSource(table);
        var resting = Put(table, you);
        var walker = table.Place(table.Players[3], new Planeswalker("Fixture Walker", "", 12));
        for (var i = 0; i < 3; ++i) table.Services.Registries.AdditionalCombats.EnqueueAdditional();
        table.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType != StepStateType.EndOfCombat) return;
            // CR 701.26b. Untap the creatures that actually tapped in this combat.
            if (source.IsTapped) source.Untap();
            if (other.IsTapped) other.Untap();
        });
        Declare(table, (source, walker));
        Declare(table, (source, table.Bob));
        Declare(table, (source, table.Bob), (other, table.Bob));
        Declare(table, (source, table.Carol));
        var seen = new List<int>();
        var script = table.Script(you);
        script.QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            seen.Add(resting.GetEffectivePower());
            return PriorityAction.Pass;
        });
        script.QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            seen.Add(resting.GetEffectivePower());
            return PriorityAction.Pass;
        });
        script.QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            seen.Add(resting.GetEffectivePower());
            table.Game.Leave(table.Bob, LeaveReason.Conceded);
            return PriorityAction.Pass;
        });
        script.QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            seen.Add(resting.GetEffectivePower());
            return PriorityAction.Pass;
        });

        await table.RunTurnAsync(you);

        Assert.Equal([1, 2, 4, 6], seen);
        AssertSize(resting, 0);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task TheTriggerKeepsItsControllerAndFixesTheCurrentGroup(int seats, bool stealSource)
    {
        using var table = Table(seats);
        var (you, foe) = (table.Alice, table.Bob);
        var source = PutSource(table);
        var stolen = Put(table, you);
        var blinked = Put(table, you);
        var foeCreature = Put(table, foe);
        var layered = Put(table, you);
        var reinforcements = Enumerable.Range(0, seats == 4 ? 100 : 1).Select(_ => Put(table, you)).ToArray();
        Declare(table, (source, foe));
        Permanent? early = null;
        var looked = false;
        var script = table.Script(you);
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.Same(you, Assert.IsType<TriggeredAbility>(table.Services.Stack.Top).Controller);
            if (stealSource) source.ChangeController(foe);
            else table.Services.Zones.MoveCard(source, ZoneType.Battlefield, ZoneType.Graveyard);
            early = Put(table, you);
            table.Services.Effects.Register(PtEffects.BecomesPt(layered, 3, 2));
            layered.Counters.Add(CounterType.PlusOnePlusOne, 1);
            return PriorityAction.Pass;
        });
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            AssertSize(early!, 1);
            Assert.All(reinforcements, creature => AssertSize(creature, 1));
            Assert.Equal((5, 4), (layered.GetEffectivePower(), layered.GetEffectiveToughness()));
            layered.MarkDamage(3);
            stolen.ChangeController(foe);
            foeCreature.ChangeController(you);
            AssertSize(stolen, 1);
            AssertSize(foeCreature, 0);
            AssertSize(Put(table, you), 0);
            AssertSize(blinked, 1);
            var previous = blinked.Ref;
            table.Services.Zones.MoveCard(blinked, ZoneType.Battlefield, ZoneType.Exile);
            table.Services.Zones.MoveCard(blinked, ZoneType.Exile, ZoneType.Battlefield);
            Assert.NotEqual(previous, blinked.Ref);
            AssertSize(blinked, 0);
            looked = true;
            return PriorityAction.Pass;
        });

        await table.RunTurnAsync(you);

        Assert.True(looked);
        Assert.Equal((ZoneType.Battlefield, 4, 3, 0),
            (layered.Zone, layered.GetEffectivePower(), layered.GetEffectiveToughness(), layered.MarkedDamage));
        Assert.All(reinforcements, creature => AssertSize(creature, 0));
    }

    [Fact]
    public async Task ACopyReadsItsOwnControllerAndAForkKeepsThePendingPump()
    {
        using var table = Table(4);
        var (you, foe) = (table.Alice, table.Bob);
        var source = PutSource(table);
        var ally = Put(table, you);
        var theirs = Put(table, foe);
        Declare(table, (source, foe), (ally, table.Carol));
        SandboxGame? fork = null;
        table.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, view =>
        {
            var stack = table.Services.Stack;
            var original = Assert.IsType<TriggeredAbility>(stack.Top);
            var entry = new StackEntry(original, stack.TopEntryId!.Value);
            foreach (var controller in new[] { you, foe })
                OntoTheStack.CopyTriggeredModeAsync(stack, entry, controller, table.Services.EventBus,
                    view.AsSeenBy(controller), AgentDecisions.Of(new ScriptedAgent())).AsTask().GetAwaiter().GetResult();
            fork = SandboxGame.From(table.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
                stack, table.Services.TurnState, table.Services.Cards);
            AssertSize(ally, 0);
            return PriorityAction.Pass;
        });
        table.Script(you).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            AssertSize(ally, 4);
            AssertSize(theirs, 0);
            return PriorityAction.Pass;
        });

        await table.RunTurnAsync(you);

        Assert.NotNull(fork);
        Assert.Empty(fork.State.StackCopyIssues);
        using (fork.Driver.Open())
            await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
        var copiedAlly = fork.State.Players[0].Zones.Battlefield.CardsView.OfType<Permanent>()
            .Single(card => card.InstanceId == ally.InstanceId);
        AssertSize(copiedAlly, 4);
        AssertSize(ally, 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsSpreadSafeAttackersWithoutChangingTheGame(bool clientBot)
    {
        using var table = Table(4);
        var you = table.Alice;
        var source = PutSource(table);
        var ally = Put(table, you);
        var unsafeDefender = table.Players[3];
        table.Place(unsafeDefender, "Colossal Dreadmaw");
        IPlayerAgent bot = clientBot ? BotSeat.Create(you, "Midrange", seed: 1) : new HeuristicBotAgent();
        table.SetTurn(you);
        var request = new AttackRequest(you, [source, ally], table.Players, table.Services.Effects,
            table.Services.AttackRestrictions);
        var context = table.Context(you).Declaring(request);
        var before = StateFingerprint.Of(table.Players, table.Services.Stack, table.Services.Triggers.PendingCount);

        var result = await bot.DeclareAttackersAsync(context, request.Eligible);

        Assert.Null(request.Check(result));
        Assert.Equal(2, result.Attackers.Select(attack => attack.DefendingPlayerOrPlaneswalker).Distinct().Count());
        Assert.DoesNotContain(result.Attackers, attack => attack.DefendingPlayerOrPlaneswalker == unsafeDefender);
        Assert.Equal(before, StateFingerprint.Of(table.Players, table.Services.Stack, table.Services.Triggers.PendingCount));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABotKeepsTheKillItHasOnTheBiggestThreat(bool clientBot)
    {
        using var table = Table(4);
        var attackers = new[] { PutSource(table) }.Concat(Enumerable.Range(0, 5).Select(_ => Put(table, table.Alice))).ToArray();
        for (var i = 0; i < 8; i++) table.Place(table.Bob, "Forest");
        table.Place(table.Bob, "Grizzly Bears");
        table.Bob.LifeTotal = 3;

        var plan = await AskAsync(table, clientBot, attackers);

        // One blocker stops one creature with 1 power.
        Assert.True(plan.Attackers.Count(attack => attack.DefendingPlayerOrPlaneswalker == table.Bob) >= 4);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABotKeepsABlockerHomeAcrossFromABoardThatKillsIt(bool clientBot)
    {
        using var table = Table(4);
        var (source, ally) = (PutSource(table), Put(table, table.Alice));
        table.Place(table.Bob, "Vulpine Goliath");
        table.Alice.LifeTotal = 6;

        var plan = await AskAsync(table, clientBot, source, ally);

        Assert.True(plan.Attackers.Count < 2);
    }

    [Theory]
    [InlineData(4, 1)]
    [InlineData(5, 2)]
    public void AKillTheBonusMakesIsNotTradedForABiggerBonus(int life, int attacked)
    {
        using var table = Table(4);
        var (source, ally) = (PutSource(table), Put(table, table.Alice));
        table.Bob.LifeTotal = life;

        var improved = Improve(table, (source, table.Bob), (ally, table.Bob));

        Assert.Equal(attacked, improved.Attackers.Select(attack => attack.DefendingPlayerOrPlaneswalker).Distinct().Count());
    }

    [Fact]
    public void ACommandersLethalDamageIsNotSentElsewhere()
    {
        TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Plains", 12)], Commanders: ["Korok, Liberated Rage"]);
        using var table = new TestGame(Seat(), Seat(), Seat(), format: GameFormat.Commander, dave: Seat());
        var korok = (Permanent)table.Alice.Zones.Command.GetCards().Single();
        table.Services.Zones.MoveCard(korok, ZoneType.Command, ZoneType.Battlefield);
        korok.ClearSummoningSickness();
        table.Game.Commanders!.NoteCombatDamage(korok, table.Bob, 18);

        var improved = Improve(table, (korok, table.Bob), (Put(table, table.Alice), table.Bob));

        // 18, its 2 power and the bonus of 1 are the 21 of CR 704.6c.
        Assert.Contains(improved.Attackers, attack => attack.Attacker == korok && attack.DefendingPlayerOrPlaneswalker == table.Bob);
    }

    private static CombatPlan Improve(TestGame table, params (Permanent Creature, Player Defender)[] attacks)
    {
        table.SetTurn(table.Alice);
        var request = Request(table, [.. attacks.Select(attack => attack.Creature)]);
        return CountedAttackPumpPolicy.Improve(table.Context(table.Alice).Declaring(request),
            new CombatPlan([.. attacks.Select(attack => new AttackerDeclaration(attack.Creature, attack.Defender))]));
    }

    private static Task<CombatPlan> AskAsync(TestGame table, bool clientBot, params Permanent[] eligible)
    {
        IPlayerAgent bot = clientBot ? BotSeat.Create(table.Alice, "Midrange", seed: 1) : new HeuristicBotAgent();
        table.SetTurn(table.Alice);
        var request = Request(table, eligible);
        return bot.DeclareAttackersAsync(table.Context(table.Alice).Declaring(request), request.Eligible);
    }

    private static AttackRequest Request(TestGame table, Permanent[] eligible) =>
        new(table.Alice, eligible, table.Players, table.Services.Effects, table.Services.AttackRestrictions);

    private static TestGame Table(int seats)
    {
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        return new TestGame(deck, deck, seats == 4 ? deck : null, dave: seats == 4 ? deck : null);
    }

    private static Permanent Put(TestGame table, Player player)
    {
        var creature = TurnChangeWords.Put(table, player);
        creature.ClearSummoningSickness();
        return creature;
    }

    private static Permanent PutSource(TestGame table, string group = "creatures you control")
    {
        const string head = "Whenever this creature attacks";
        var frame = TriggerProductGame.Frame(head, group + Pump);
        Assert.Equal(head + ", " + group + Pump + ".", Grammar.Engine.Start(null).Render(NodeKind.Ability, frame));
        var definition = CardDefinition.Creature("Fixture Captain", "", 1, 4).WithAbility(frame);
        var creature = (Permanent)table.Place(table.Alice, (Card)DefinitionBuild.Build(definition.Build(), table.Alice));
        creature.ClearSummoningSickness();
        return creature;
    }

    private static void Declare(TestGame table, params (Permanent Creature, object Defender)[] attacks) =>
        table.Script(table.Alice).QueueAttackers(new CombatPlan(
            [.. attacks.Select(a => new AttackerDeclaration(a.Creature, a.Defender))]));

    private static void AssertSize(Permanent card, int bonus) =>
        Assert.Equal((1 + bonus, 4 + bonus), (card.GetEffectivePower(), card.GetEffectiveToughness()));
}
