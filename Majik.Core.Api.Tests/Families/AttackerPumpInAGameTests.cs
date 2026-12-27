using Majik.Bot;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Abilities;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Xunit.Abstractions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class AttackerPumpInAGameTests(ITestOutputHelper output)
{
    internal const string Head = "Whenever a creature you control attacks";
    internal const string Shared = "it gets +1/+0 until end of turn for each other attacking creature that shares a creature type with it";
    internal const string Fixed = "it gets +2/+2 until end of turn";

    [Theory]
    [InlineData(2, Shared, 1, 2, 1, 0)]
    [InlineData(4, Shared, 1, 2, 1, 0)]
    [InlineData(2, Fixed, 2, 2, 2, 2)]
    [InlineData(4, Fixed, 2, 2, 2, 2)]
    public async Task EachDeclaredAttackerGetsItsOwnBonus(int seats, string words, int first, int middle, int last, int toughness)
    {
        using var game = Table(seats);
        PutSource(game, game.Alice, words);
        var a = Put(game, game.Alice, CardSubtype.Warrior);
        var b = Put(game, game.Alice, CardSubtype.Warrior, CardSubtype.Klingon);
        var c = Put(game, game.Alice, CardSubtype.Klingon);
        var idle = Put(game, game.Alice, CardSubtype.Warrior);
        PutSource(game, game.Bob, words);
        game.Script(game.Alice).QueueAttackers(new CombatPlan(
            [new(a, game.Bob), new(b, game.Bob), new(c, game.Players[seats - 1])]));
        var seen = false;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            seen = true;
            Size(a, first, toughness);
            Size(b, middle, toughness);
            Size(c, last, toughness);
            Size(idle, 0);
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);
        Assert.True(seen);
        Assert.All(new[] { a, b, c }, card => Size(card, 0));
    }

    [Theory]
    [InlineData("Whenever you attack", Shared)]
    [InlineData("Whenever a Warrior you control attacks", Shared)]
    [InlineData(Head, Shared + " you control")]
    [InlineData(Head, "it gets +2/+0 until end of turn and this enchantment deals 1 damage to you")]
    public void OtherHeadsAndUnprovedRidersStayUnclaimed(string head, string words)
    {
        var frame = TriggerProductGame.TryFrame(head, words);
        Assert.True(frame is null || TriggeredLineFamily.ProofOf(frame) is null);
    }

    [Fact]
    [ProvesFamily("line." + TriggeredLineFamily.FamilyName, Scenario.LastKnownInformation, Partition = AttackerPumpRow.Name)]
    public async Task AChangedTypeAndATokenJoiningCombatCountAtResolution()
    {
        using var game = Table(4);
        var source = PutSource(game, game.Alice, Shared);
        var (you, foe) = (game.Alice, game.Bob);
        var warrior = Put(game, you, CardSubtype.Warrior);
        var changed = Put(game, you, CardSubtype.Klingon);
        var removed = Put(game, you, CardSubtype.Warrior);
        var stolen = Put(game, you, CardSubtype.Warrior);
        var blinked = Put(game, you, CardSubtype.Warrior);
        var script = game.Script(you);
        script.QueueAttackers(new CombatPlan([new(warrior, foe), new(changed, foe), new(removed, foe),
            new(stolen, foe), new(blinked, foe)]));
        Creature? token = null;
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.Equal(5, game.Services.Stack.GetAll().Count());
            Assert.All(game.Services.Stack.GetAll(), ability => Assert.Same(you, Assert.IsType<TriggeredAbility>(ability).Controller));
            game.Leave(source, ZoneType.Graveyard);
            removed.RemoveFromCombat();
            stolen.ChangeController(game.Carol);
            game.Leave(blinked, ZoneType.Exile);
            game.Enter(you, blinked);
            game.Services.Effects.Register(TypeEffects.AddSubtype(changed, CardSubtype.Warrior));
            warrior.Counters.Add(CounterType.PlusOnePlusOne, 1);
            token = Assert.Single(TokenFactory.CreateOnBattlefield(new(1, 4, [CardSubtype.Warrior]), you, 1,
                game.Services.Zones, game.Services.Replacements, entersTapped: true));
            game.Game.Combat!.PutAttacking(token, AttackTarget.Player(foe));
            return PriorityAction.Pass;
        });
        var observed = false;
        script.QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            observed = true;
            Size(warrior, 3, 1);
            Size(changed, 2);
            Size(removed, 3);
            Size(stolen, 3);
            Size(blinked, 0);
            Size(Assert.IsAssignableFrom<Permanent>(token), 0);
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(you);
        Assert.True(observed);
    }

    [Theory]
    [InlineData(Shared, 1, 0)]
    [InlineData(Fixed, 2, 2)]
    [ProvesFamily("line." + TriggeredLineFamily.FamilyName, Scenario.Replacement, Partition = AttackerPumpRow.Name)]
    public async Task DamagePreventionDoesNotChangeTheAttackersBonuses(string words, int power, int toughness)
    {
        using var game = Table(2);
        var (you, foe) = (game.Alice, game.Bob);
        PutSource(game, you, words);
        var a = Put(game, you, CardSubtype.Warrior);
        var b = Put(game, you, CardSubtype.Warrior);
        game.Services.Replacements.Register(new PreventAllDamageToYouAndYourPermanentsShield(foe));
        var script = game.Script(you);
        script.QueueAttackers(new CombatPlan([new(a, foe), new(b, foe)]));
        var seen = false;
        script.QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            seen = true;
            Size(a, power, toughness);
            Size(b, power, toughness);
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(you);
        Assert.True(seen);
        Assert.Equal(20, foe.LifeTotal);
    }

    [Fact, SecondEffectCase]
    public async Task OnlyCreatureSubtypesCountIncludingEveryCreatureType()
    {
        using var game = Table(2);
        var (you, foe) = (game.Alice, game.Bob);
        game.Place(you, "Shared Animosity");
        var changeling = (Permanent)game.Place(you, "Universal Automaton");
        changeling.ClearSummoningSickness();
        var every = Put(game, you);
        game.Services.Effects.Register(TypeEffects.AnimationOfEveryCreatureType(every, null));
        var warrior = Put(game, you, CardSubtype.Warrior);
        var artifact = Put(game, you, CardSubtype.Treasure);
        var otherArtifact = Put(game, you, CardSubtype.Treasure);
        game.Services.Effects.Register(TypeEffects.AddType(artifact, CardType.Artifact));
        game.Services.Effects.Register(TypeEffects.AddType(otherArtifact, CardType.Artifact));
        var idle = Put(game, you, CardSubtype.Warrior);
        var script = game.Script(you);
        script.QueueAttackers(new CombatPlan([new(changeling, foe), new(every, foe), new(warrior, foe),
            new(artifact, foe), new(otherArtifact, foe)]));
        var seen = false;
        script.QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            seen = true;
            Assert.Equal(3, changeling.GetEffectivePower());
            Size(every, 2);
            Size(warrior, 2);
            Size(artifact, 0);
            Size(otherArtifact, 0);
            Size(idle, 0);
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(you);
        Assert.True(seen);
    }

    [Fact]
    public async Task TwoSourcesAndTwoCombatsCaptureEachBonusOnce()
    {
        using var game = Table(4);
        var (you, foe) = (game.Alice, game.Bob);
        PutSource(game, you, Shared);
        PutSource(game, you, Shared);
        var a = Put(game, you, CardSubtype.Warrior);
        var b = Put(game, you, CardSubtype.Warrior);
        game.Services.Registries.AdditionalCombats.EnqueueAdditional();
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType == StepStateType.EndOfCombat)
            {
                a.Untap();
                b.Untap();
            }
        });
        var script = game.Script(you);
        script.QueueAttackers(new CombatPlan([new(a, foe), new(b, foe)]));
        script.QueueAttackers(new CombatPlan([new(a, game.Carol), new(b, game.Carol)]));
        var powers = new List<int>();
        for (var i = 0; i < 2; i++)
            script.QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
            {
                powers.Add(a.GetEffectivePower());
                Assert.Equal(a.GetEffectivePower(), b.GetEffectivePower());
                return PriorityAction.Pass;
            });
        await game.RunTurnAsync(you);
        Assert.Equal([3, 5], powers);
        Size(a, 0);
    }

    [Fact]
    public async Task ASlatedFiringUsesTheForksCombatAndAnotherControllersAttackStillCounts()
    {
        using var game = Table(4);
        var (you, foe) = (game.Alice, game.Bob);
        PutSource(game, you, Shared);
        var a = Put(game, you, CardSubtype.Warrior);
        var b = Put(game, you, CardSubtype.Warrior);
        var teammate = Put(game, game.Carol, CardSubtype.Warrior);
        var script = game.Script(you);
        script.QueueAttackers(new CombatPlan([new(a, foe), new(b, foe)]));
        SandboxGame? fork = null;
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            // The shared combat record may include another attacking seat (CR 810.7, 508.4).
            game.Game.Combat!.PutAttacking(teammate, AttackTarget.Player(foe));
            Assert.Equal(2, game.Services.Stack.GetAll().Count());
            return PriorityAction.Pass;
        });
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.Single(game.Services.Stack.GetAll());
            fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
                game.Services.Stack, game.Services.TurnState, game.Services.Cards);
            game.Game.Leave(game.Carol, LeaveReason.Conceded);
            return PriorityAction.Pass;
        });
        var powers = new List<int>();
        script.QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            powers.AddRange([a.GetEffectivePower(), b.GetEffectivePower()]);
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(you);
        Assert.Equal([2, 3], powers.Order());
        Assert.NotNull(fork);
        Assert.Empty(fork.State.StackCopyIssues);
        using (fork.Driver.Open())
            await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
        var forked = fork.State.Players[0].Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(card => card.InstanceId == a.InstanceId || card.InstanceId == b.InstanceId).ToArray();
        Assert.Equal(2, forked.Length);
        Assert.All(forked, card => Size(card, 2));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsUseTheBonusToPickAGroupThatCanTrade(bool clientBot)
    {
        using var game = Table(2);
        var (you, foe) = (game.Alice, game.Bob);
        var first = Put(game, you, CardSubtype.Warrior);
        var second = Put(game, you, CardSubtype.Warrior);
        game.Place(foe, "Hill Giant");
        game.Services.Effects.Register(PtEffects.BecomesPt(first, 2, 3));
        game.Services.Effects.Register(PtEffects.BecomesPt(second, 2, 3));
        IPlayerAgent bot = clientBot ? BotSeat.Create(you, "Midrange", seed: 1) : new HeuristicBotAgent();
        game.SetTurn(you);
        var request = new AttackRequest(you, [first, second], game.Players, game.Services.Effects,
            game.Services.AttackRestrictions);
        var context = game.Context(you).Declaring(request);
        Assert.Empty((await bot.DeclareAttackersAsync(context, request.Eligible)).Attackers);
        PutSource(game, you, Shared);
        var before = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
        var plan = await bot.DeclareAttackersAsync(context, request.Eligible);
        Assert.Null(request.Check(plan));
        Assert.Equal(2, plan.Attackers.Count);
        Assert.Equal(before, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
    }

    [Fact]
    public async Task AFullBatchGivesOneFiringAndOneCountPerAttacker()
    {
        using var game = Table(2);
        var (you, foe) = (game.Alice, game.Bob);
        PutSource(game, you, Shared);
        var attackers = Enumerable.Range(0, 100).Select(_ => Put(game, you, CardSubtype.Warrior)).ToArray();
        var script = game.Script(you);
        script.QueueAttackers(new CombatPlan([.. attackers.Select(attacker => new AttackerDeclaration(attacker, foe))]));
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.Equal(100, game.Services.Stack.GetAll().Count());
            return PriorityAction.Pass;
        });
        var seen = false;
        script.QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            var bytes = 0L;
            Benchmark.Within(TimeSpan.MaxValue, () =>
            {
                var start = GC.GetAllocatedBytesForCurrentThread();
                foreach (var attacker in attackers)
                    Assert.Equal(99, game.Game.Combat!.CountOtherAttackersSharingType(attacker));
                bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            }, elapsed => output.WriteLine($"100 count evaluations: {elapsed.TotalMilliseconds:F2} ms, {bytes} bytes."));
            Assert.All(attackers, card => Size(card, 99));
            seen = true;
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(you);
        Assert.True(seen);
    }

    internal static TestGame Table(int seats)
    {
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 20)]);
        return new TestGame(deck, deck, seats >= 3 ? deck : null, dave: seats == 4 ? deck : null);
    }

    internal static Permanent Put(TestGame game, Player player, params CardSubtype[] types)
    {
        var creature = TurnChangeWords.Put(game, player, types);
        creature.ClearSummoningSickness();
        return creature;
    }

    internal static Permanent PutSource(TestGame game, Player player, string words)
    {
        var frame = TriggerProductGame.Frame(Head, words);
        Assert.Equal(Head + ", " + words + ".", Grammar.Engine.Start().Render(NodeKind.Ability, frame));
        return (Permanent)game.Place(player,
            DefinitionBuild.Build(CardDefinition.Enchantment("Fixture Banner", "").WithAbility(frame).Build(), player));
    }

    internal static void Size(Permanent card, int power, int toughness = 0) =>
        Assert.Equal((1 + power, 4 + toughness), (card.GetEffectivePower(), card.GetEffectiveToughness()));
}
