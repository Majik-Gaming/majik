using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Services;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CountedTargetCapInAGameTests
{
    internal const string Martok = "Martok, Hero of the Empire";

    [Theory]
    [InlineData(2, 1, 1)]
    [InlineData(4, 2, 0)]
    [InlineData(4, 2, 1)]
    [InlineData(4, 2, 2)]
    public async Task MartokChoosesUpToTheNumberOfOpponentsAttacked(int seats, int opponents, int chosen)
    {
        Assert.Null(CardImplementation.RefusalOf(Martok));
        using var table = Table(seats);
        table.Place(table.Alice, Martok);
        table.Place(table.Alice, "Vorinclex, Monstrous Raider");
        var creatures = Enumerable.Range(0, 3).Select(_ => Attacker(table)).ToArray();
        table.Place(table.Bob, "Grizzly Bears");
        Declare(table, creatures.Take(opponents)
            .Select((creature, i) => (creature, (object)table.Players[i + 1])).ToArray());
        var agent = table.Script(table.Alice);
        agent.QueueTargets(creatures.Take(chosen).Cast<object>().ToArray());

        await table.PlayOnAsync(table.Alice, turn: 2, lastTurn: 2);

        var request = Assert.Single(agent.TargetRequestsSeen);
        Assert.Equal(0, request.MinTargets);
        Assert.Equal(opponents, request.MaxTargets);
        Assert.Equal(5, request.LegalCandidates.Count);
        Assert.Equal(creatures.Select((_, i) => i < chosen ? 2 : 0), creatures.Select(Counters));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AttackingOnlyAPlaneswalkerStacksAndResolvesWithZeroTargets(int seats)
    {
        using var table = Table(seats);
        var martok = table.Place(table.Alice, Martok);
        var creature = Attacker(table);
        var walker = table.Place(table.Bob, "Karn, the Great Creator");
        var stacked = false;
        table.Script(table.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            var ability = Assert.IsType<TriggeredAbility>(table.Services.Stack.Top);
            Assert.Empty(Assert.Single(ability.ChosenTargets));
            Assert.Equal(0, Assert.Single(ability.EffectiveTargetRequests)!.MaxTargets);
            stacked = true;
            return PriorityAction.Pass;
        });
        var resolved = table.Record<StackObjectResolvedEvent>();
        Declare(table, (creature, walker));

        await table.PlayOnAsync(table.Alice, turn: 2, lastTurn: 2);

        Assert.True(stacked);
        Assert.Single(resolved.Select(item => item.StackObject).OfType<TriggeredAbility>(),
            trigger => ReferenceEquals(trigger.Source, martok));
        Assert.Empty(table.Script(table.Alice).TargetRequestsSeen);
        Assert.Equal(0, Counters(creature));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    [SecondEffectCase]
    public async Task AChosenCreatureThatBlinksDoesNotGetCountersOrFreeATargetSlot(int seats, bool blinkSource)
    {
        using var table = Table(seats);
        var martok = (Permanent)table.Place(table.Alice, Martok);
        table.Place(table.Alice, "Vorinclex, Monstrous Raider");
        var first = Attacker(table);
        var second = Attacker(table);
        var spare = Attacker(table);
        var blink = (Card)table.Place(table.Alice, "Cloudshift", ZoneType.Hand);
        table.Place(table.Alice, "Plains");
        Declare(table, (first, table.Bob), (second, table.Players[seats == 2 ? 1 : 2]));
        var agent = table.Script(table.Alice);
        var blinked = blinkSource ? martok : first;
        agent.QueueTargets(seats == 2 ? [blinked] : [blinked, second]);
        agent.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            var trigger = Assert.IsType<TriggeredAbility>(table.Services.Stack.Top);
            Assert.Equal(seats == 2 ? 1 : 2, Assert.Single(trigger.HeldTargetsForChange.Slots).Count);
            agent.QueueTargets([blinked]);
            return new PriorityAction.CastSpell(blink, []);
        });

        await table.PlayOnAsync(table.Alice, turn: 2, lastTurn: 2);

        Assert.Equal(0, Counters(blinked));
        Assert.Equal(seats == 2 ? 0 : 2, Counters(second));
        Assert.Equal(0, Counters(spare));
        Assert.Equal(2, agent.TargetRequestsSeen.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [SecondEffectCase]
    public async Task AnAnimatedLandIsOfferedAndReceivesCounters(int seats)
    {
        using var table = Table(seats);
        table.Place(table.Alice, Martok);
        table.Place(table.Alice, "Vorinclex, Monstrous Raider");
        table.Place(table.Alice, "Forest");
        var land = (Permanent)table.Place(table.Alice, "Mutavault");
        var attacker = Attacker(table);
        Declare(table, (attacker, table.Bob));
        var agent = table.Script(table.Alice);
        var animate = land.Abilities.OfType<IActivatedAbility>().Last();
        agent.QueuePriorityAt(StepStateType.BeginningOfCombat, _ => new PriorityAction.ActivateAbility(animate, []));
        agent.OtherTargets = request =>
        {
            Assert.Contains(land, request.LegalCandidates);
            return [land];
        };

        await table.PlayOnAsync(table.Alice, turn: 2, lastTurn: 2);

        Assert.Single(agent.TargetRequestsSeen);
        Assert.Equal(2, Counters(land));
        Assert.Equal(0, Counters(attacker));
    }

    [Fact]
    public async Task ACopyRetargetsOnlyTheAnnouncedPositionAndForksKeepTheBound()
    {
        using var table = Table(4);
        table.Place(table.Alice, Martok);
        var first = Attacker(table);
        var second = Attacker(table);
        var copier = table.Players[2];
        var replacement = (Permanent)table.Place(copier, "Grizzly Bears");
        var spare = (Permanent)table.Place(copier, "Grizzly Bears");
        Declare(table, (first, table.Bob), (second, copier));
        var agent = table.Script(table.Alice);
        agent.QueueTargets([first]);
        SandboxGame? fork = null;
        agent.QueuePriorityAt(StepStateType.DeclareAttackers, view =>
        {
            var stack = table.Services.Stack;
            var original = Assert.IsType<TriggeredAbility>(stack.Top);
            var entry = new StackEntry(original, stack.TopEntryId!.Value);
            var answer = new ScriptedAgent();
            answer.QueueTargets([replacement]);
            var copy = OntoTheStack.CopyTriggeredModeAsync(stack, entry, copier, table.Services.EventBus,
                view.AsSeenBy(copier), AgentDecisions.Of(answer)).AsTask().GetAwaiter().GetResult();

            Assert.Equal(0, table.Services.TurnState.OpponentsAttackedThisTurnBy(copier));
            Assert.Equal(2, Assert.Single(copy.EffectiveTargetRequests)!.MaxTargets);
            Assert.Same(replacement, Assert.Single(Assert.Single(copy.ChosenTargets)));
            Assert.Single(answer.TargetRequestsSeen);
            Assert.False(new TargetChange(copy, view).TryApply([replacement, spare]));
            Assert.Same(first, Assert.Single(Assert.Single(original.ChosenTargets)));
            fork = Fork(table.Game);
            return PriorityAction.Pass;
        });

        await table.PlayOnAsync(table.Alice, turn: 2, lastTurn: 2);

        Assert.NotNull(fork);
        var nested = Fork(fork.Game);
        foreach (var branch in new[] { fork, nested })
        {
            Assert.Empty(branch.State.StackCopyIssues);
            var copied = Assert.IsType<TriggeredAbility>(branch.Game.Services.Stack.Top);
            Assert.Equal(2, Assert.Single(copied.EffectiveTargetRequests)!.MaxTargets);
            var target = Assert.IsAssignableFrom<Permanent>(Assert.Single(Assert.Single(copied.ChosenTargets)));
            Assert.NotSame(replacement, target);
            Assert.Equal(0, Counters(target));
            using (branch.Driver.Open())
                await branch.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
            Assert.Equal(1, Counters(target));
        }
        Assert.Equal(1, Counters(first));
        Assert.Equal(0, Counters(second));
        Assert.Equal(1, Counters(replacement));
        Assert.Equal(0, Counters(spare));
    }

    [Theory]
    [InlineData(2, 1, false)]
    [InlineData(4, 2, false)]
    [InlineData(2, 1, true)]
    [InlineData(4, 2, true)]
    public async Task TheBotFillsTheCapWithItsOwnCreatures(int seats, int cap, bool clientBot)
    {
        using var table = Table(seats);
        var martok = (Permanent)table.Place(table.Alice, Martok);
        var own = new[] { martok, Attacker(table), Attacker(table), Attacker(table) };
        var foe = (Permanent)table.Place(table.Bob, "Colossal Dreadmaw");
        Declare(table, own.Skip(1).Take(cap).Select((creature, i) => (creature, (object)table.Players[i + 1])).ToArray());
        IPlayerAgent bot = clientBot ? BotSeat.Create(table.Alice, "Midrange", seed: 1) : new HeuristicBotAgent();
        table.Script(table.Alice).OtherTargets = request =>
            bot.ChooseTargetsAsync(table.Context(table.Alice), request).GetAwaiter().GetResult();

        await table.PlayOnAsync(table.Alice, turn: 2, lastTurn: 2);

        Assert.Equal(cap, own.Sum(Counters));
        Assert.Equal(0, Counters(foe));
    }

    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 2)]
    public async Task ASpellUsesTheSameCeilingAndItsCopyKeepsTheChosenCount(bool announcedX, int maximum)
    {
        using var table = Table(4);
        var first = Attacker(table);
        var second = Attacker(table);
        var third = Attacker(table);
        var cap = announcedX ? QuantityDef.AnnouncedX : new QuantityDef.Opponents();
        var definition = CardDefinition.Instant("Fixture Counter Spell", announcedX ? "{X}{W}" : "{W}")
            .Spell(slots => slots.Target(TargetSpec.CreaturePermanent.UpTo(cap)),
                new EffectDef.PutCounters(new Affected.Target(0, Distributive: true), CounterType.PlusOnePlusOne, 1));
        var card = (Card)table.Place(table.Alice, (Card)DefinitionBuild.Build(definition, table.Alice), ZoneType.Hand);
        table.SetTurn(table.Alice);
        table.AddMana(table.Alice, announcedX ? "2W" : "W");
        if (announcedX) table.Script(table.Alice).QueueX(maximum);
        table.Script(table.Alice).QueueTargets([first]);

        Assert.True(await table.ActAsync(table.Alice, new PriorityAction.CastSpell(card, [])));
        var spell = Assert.IsType<Spell>(table.Services.Stack.Top);
        Assert.Equal(maximum, Assert.Single(spell.RetargetRequests!)!.MaxTargets);
        table.Script(table.Bob).QueueTargets([second]);
        await SpellCopier.PushCopyOfTopSpellAsync(table.Services.Stack, spell, table.Services.Decisions,
            table.Context(table.Bob), table.Bob);
        var copy = Assert.IsType<Spell>(table.Services.Stack.Top);
        Assert.Equal(maximum, Assert.Single(copy.RetargetRequests!)!.MaxTargets);
        Assert.False(new TargetChange(copy, table.Context(table.Bob)).TryApply([second, third]));

        await table.ResolveAsync();

        Assert.Equal((1, 1, 0), (Counters(first), Counters(second), Counters(third)));
    }

    [Fact]
    public async Task TheNextCombatBindsToTheUnionOfBothDeclarations()
    {
        using var table = Table(4);
        table.Place(table.Alice, Martok);
        var first = Attacker(table);
        var second = Attacker(table);
        Declare(table, (first, table.Bob));
        Declare(table, (second, table.Players[2]));
        table.Services.Registries.AdditionalCombats.EnqueueAdditional();
        var agent = table.Script(table.Alice);
        agent.QueueTargets([first]);
        agent.QueueTargets([first, second]);

        await table.PlayOnAsync(table.Alice, turn: 2, lastTurn: 2);

        Assert.Equal(new[] { 1, 2 }, agent.TargetRequestsSeen.Select(request => request.MaxTargets));
        Assert.Equal((2, 1), (Counters(first), Counters(second)));
    }

    [Theory]
    [InlineData("self-entry")]
    [InlineData("self-death")]
    public async Task ACountedTargetSlotComposesWithOtherTriggerEvents(string eventId)
    {
        using var table = Table(4);
        var when = TriggerEventGame.All.Single(game => game.Id == eventId);
        var instruction = new CountedTargetCountersInstructionGame();
        await TriggerProductGame.Play(table, table.Alice, table.Bob, when, when.Heads[0],
            instruction, Assert.Single(instruction.Words));
    }

    private static SandboxGame Fork(Majik.Core.Game.Game game) => SandboxGame.From(game.Players, new GameRandom(1),
        _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState, game.Services.Cards);

    private static TestGame Table(int seats)
    {
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        return new TestGame(deck, deck, seats >= 3 ? deck : null, dave: seats >= 4 ? deck : null);
    }

    private static Permanent Attacker(TestGame table)
    {
        var creature = (Creature)table.Place(table.Alice, "Grizzly Bears");
        creature.ClearSummoningSickness();
        return creature;
    }

    private static void Declare(TestGame table, params (Permanent Creature, object Defender)[] attacks) =>
        table.Script(table.Alice).QueueAttackers(new CombatPlan(
            [.. attacks.Select(attack => new AttackerDeclaration(attack.Creature, attack.Defender))]));

    private static int Counters(Permanent creature) => creature.Counters.Count(CounterType.PlusOnePlusOne);
}
