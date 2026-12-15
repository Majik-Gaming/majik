using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Tests.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Combat;

public sealed class BushidoCombatTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnEnteringBlockerOnlyTriggersThePreviouslyUnblockedAttacker(bool alreadyBlocked)
    {
        using var game = Table();
        var attacker = Give(game, game.Alice, "Attacker", 2);
        var entrant = Give(game, game.Bob, "Entering blocker", 5, ZoneType.Hand);
        var another = Give(game, game.Bob, "Another entering blocker", 5, ZoneType.Hand);
        var declared = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        Attack(game, attacker);
        if (alreadyBlocked) Block(game, declared, attacker);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            game.Enter(game.Bob, entrant);
            EntersAttacking.Block(entrant, attacker);
            game.Enter(game.Bob, another);
            EntersAttacking.Block(another, attacker);
            return PriorityAction.Pass;
        });
        var resolved = game.Record<StackObjectResolvedEvent>();

        await game.RunTurnAsync(game.Alice);

        var firing = Assert.Single(resolved.Select(e => e.StackObject).OfType<TriggeredAbility>(), IsBushido);
        Assert.Same(attacker, firing.Source);
        Assert.Equal(2, firing.KeywordValue);
    }

    // CR 509.3c — no attacker is an unblocked creature before blockers are declared (CR 509.1h), so
    // the creature put onto the battlefield blocking then gives nothing and the declared blocker does.
    [Fact]
    public async Task ADeclaredBlockerTriggersAnAttackerThatAnEffectHadAlreadyGivenABlocker()
    {
        using var game = Table();
        var attacker = Give(game, game.Alice, "Attacker", 2);
        var entrant = Give(game, game.Bob, "Entering blocker", 5, ZoneType.Hand);
        var declared = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        Attack(game, attacker);
        Block(game, declared, attacker);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.Enter(game.Bob, entrant);
            EntersAttacking.Block(entrant, attacker);
            Assert.True(entrant.IsBlocking());
            Assert.Empty(OnStack(game));
            return PriorityAction.Pass;
        });
        var resolved = Record(game);

        await game.RunTurnAsync(game.Alice);

        Assert.Equal((attacker.Name, 2, 22), Assert.Single(resolved));
    }

    [Fact]
    public async Task ABlockerAssignedToTwoAttackersTriggersOnceAndEachAttackerTriggersOnce()
    {
        using var game = Table();
        var left = Give(game, game.Alice, "Left", 2);
        var right = Give(game, game.Alice, "Right", 5);
        var blocker = Give(game, game.Bob, "Blocks two", 1);
        var bystander = Give(game, game.Bob, "Does not block", 5);
        game.Services.Effects.Register(RuleEffects.AdditionalBlocksThisTurn(blocker, 1));
        Attack(game, left, right);
        Block(game, blocker, left, right);
        var resolved = Record(game);

        await game.RunTurnAsync(game.Alice);

        Assert.Equal([(blocker.Name, 1, 21), (right.Name, 5, 25), (left.Name, 2, 22)],
            resolved.ToArray());
        Assert.Equal((0, 20), Pt(bystander));
        Assert.Equal((0, 20), Pt(left));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RemovingAGrantKeepsItsFiringAndCounteringOneKeepsTheOther(bool counterPrinted)
    {
        using var game = Table();
        var bearer = (Permanent)game.Place(game.Alice, "Devoted Retainer");
        var blocker = (Permanent)game.Place(game.Bob, "Ornithopter");
        var grant = AbilityEffects.Gains(bearer, GrantedAbility.Keyword("Bushido", 2));
        game.Services.Effects.Register(grant);
        Attack(game, bearer);
        Block(game, blocker, bearer);
        var counter = game.Place(game.Alice, "Tale's End", ZoneType.Hand);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            var pending = OnStack(game);
            Assert.Equal(new int?[] { 1, 2 }, pending.Select(t => t.KeywordValue).Order());
            game.Services.Effects.Unregister(grant);
            if (!counterPrinted) return PriorityAction.Pass;
            game.Script(game.Alice).QueueTargets([pending.Single(t => t.KeywordValue == 1)]);
            game.AddMana(game.Alice, "CU");
            return new PriorityAction.CastSpell(counter, []);
        });
        var resolved = Record(game);

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(counterPrinted ? [(bearer.Name, 3, 3)] : new[] { (bearer.Name, 3, 3), (bearer.Name, 4, 4) },
            resolved.ToArray());
        Assert.Equal((1, 1), Pt(bearer));
    }

    [Theory]
    [InlineData("blink")]
    [InlineData("exile")]
    [InlineData("opponent")]
    [InlineData("regenerate")]
    public async Task PendingFiringOnlyNeedsTheOriginalBattlefieldObject(string response)
    {
        using var game = Table();
        var bearer = (Permanent)game.Place(game.Alice, "Devoted Retainer");
        var blocker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var original = bearer.Ref;
        Attack(game, bearer);
        Block(game, blocker, bearer);
        var spellName = response switch { "blink" => "Cloudshift", "regenerate" => "Murder", _ => "Path to Exile" };
        var spell = game.Place(game.Alice, spellName, ZoneType.Hand);
        var target = response == "opponent" ? blocker : bearer;
        game.Script(game.Alice).QueueTargets([target]);
        if (spellName == "Path to Exile") game.Script(target.Controller!).QueueYesNo(false);
        if (response == "regenerate")
        {
            var second = game.Place(game.Alice, "Murder", ZoneType.Hand);
            game.Script(game.Alice).QueueTargets([bearer]);
            game.Script(game.Alice).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
            {
                game.AddMana(game.Alice, "CBB");
                return new PriorityAction.CastSpell(second, []);
            });
        }
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            Assert.Single(OnStack(game));
            if (response == "regenerate") bearer.AddRegenerationShield();
            game.AddMana(game.Alice, spellName == "Murder" ? "CBB" : "W");
            return new PriorityAction.CastSpell(spell, []);
        });
        var notes = new List<(ObjectRef Ref, ZoneType Zone, bool InCombat)>();
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(e =>
        {
            if (e.StackObject is TriggeredAbility t && IsBushido(t))
                notes.Add((bearer.Ref, bearer.Zone, bearer.IsAttacking()));
        });
        var resolved = Record(game);

        await game.RunTurnAsync(game.Alice);

        var note = Assert.Single(notes);
        Assert.Equal(response == "opponent", note.InCombat);
        Assert.Equal(response == "exile" ? ZoneType.Exile : ZoneType.Battlefield, note.Zone);
        Assert.Equal(response is "opponent" or "regenerate", original == note.Ref);
        Assert.Equal((bearer.Name, response is "opponent" or "regenerate" ? 2 : 1,
            response is "opponent" or "regenerate" ? 2 : 1), Assert.Single(resolved));
        if (response == "regenerate")
        {
            Assert.Equal(0, bearer.RegenerationShieldCount);
            Assert.Equal(ZoneType.Graveyard, bearer.Zone);
        }
    }

    [Fact]
    public async Task ANewCombatAddsAnotherBonusAndBothExpireAtCleanup()
    {
        using var game = Table();
        var bearer = Give(game, game.Alice, "Attacks twice", 2);
        game.Services.Effects.Register(AbilityEffects.Gains(bearer, GrantedAbility.Keyword("Vigilance")));
        var blocker = (Permanent)game.Place(game.Bob, "Wall of Runes");
        Attack(game, bearer);
        Attack(game, bearer);
        Block(game, blocker, bearer);
        Block(game, blocker, bearer);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            AdditionalCombatRegistryProvider.Current.EnqueueAdditional();
            return PriorityAction.Pass;
        });
        var resolved = Record(game);

        await game.RunTurnAsync(game.Alice);

        Assert.Equal([(bearer.Name, 2, 22), (bearer.Name, 4, 24)], resolved.ToArray());
        Assert.Equal((0, 20), Pt(bearer));
    }

    [Fact]
    public async Task ChoosingBetweenTwoDeathReplacementsStillLeavesNoBearerToPump()
    {
        using var game = Table();
        var bearer = (Permanent)game.Place(game.Alice, "Devoted Retainer");
        game.Place(game.Bob, "Dauthi Voidwalker");
        game.Place(game.Carol, "Rest in Peace");
        Attack(game, bearer);
        Block(game, (Permanent)game.Place(game.Bob, "Grizzly Bears"), bearer);
        var murder = game.Place(game.Alice, "Murder", ZoneType.Hand);
        game.Script(game.Alice).QueueTargets([bearer]);
        game.Script(game.Alice).QueueReplacementOrder(1);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            Assert.Single(OnStack(game));
            game.AddMana(game.Alice, "CBB");
            return new PriorityAction.CastSpell(murder, []);
        });
        var resolved = Record(game);

        await game.RunTurnAsync(game.Alice);

        var choice = Assert.Single(game.Script(game.Alice).ReplacementOrdersAsked,
            options => options.All(option => option.Contains(bearer.Name, StringComparison.Ordinal)));
        Assert.Equal(2, choice.Count);
        Assert.Equal(ZoneType.Exile, bearer.Zone);
        Assert.Equal((bearer.Name, 1, 1), Assert.Single(resolved));
    }

    [Fact]
    public async Task ThreeSeatsStackInApnapOrderAndAControllerChangeKeepsTheSameBearer()
    {
        using var game = Table();
        var left = Give(game, game.Alice, "Alice's attacker", 2);
        var right = (Permanent)game.Place(game.Alice, "Ornithopter");
        game.Services.Effects.Register(AbilityEffects.RemoveUntilEndOfTurn(right, "Flying"));
        var stolen = Give(game, game.Alice, "Bob's blocker", 5);
        var last = Give(game, game.Carol, "Carol's blocker", 1);
        game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Bob));
        var original = stolen.Ref;
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(left, game.Bob), new(right, game.Carol)]));
        Block(game, stolen, left);
        Block(game, last, right);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            var firing = Assert.Single(OnStack(game), t => ReferenceEquals(t.Source, stolen));
            Assert.Same(game.Bob, firing.Controller);
            game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Carol));
            Assert.Same(game.Bob, firing.Controller);
            Assert.Equal(original, stolen.Ref);
            Assert.False(stolen.IsBlocking());
            return PriorityAction.Pass;
        });
        var resolved = Record(game);

        await game.RunTurnAsync(game.Alice);

        Assert.Equal([(last.Name, 1, 21), (stolen.Name, 5, 25), (left.Name, 2, 22)], resolved.ToArray());
        Assert.Same(game.Carol, stolen.Controller);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABranchOfAWaitingOrStackedFiringResolvesInTheBranchOnly(bool waiting)
    {
        using var game = Table();
        var bearer = Give(game, game.Alice, "Forked attacker", 5);
        Attack(game, bearer);
        Block(game, (Permanent)game.Place(game.Bob, "Grizzly Bears"), bearer);
        Task? checkedFork = null;
        if (waiting)
            game.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
            {
                if (e.Ability is TriggeredAbility t && IsBushido(t)) Fork();
            });
        else
            game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
            {
                Fork();
                return PriorityAction.Pass;
            });

        await game.RunTurnAsync(game.Alice);

        Assert.NotNull(checkedFork);
        await checkedFork;

        void Fork()
        {
            var liveStack = OnStack(game);
            var livePending = game.Services.Triggers.PendingCount;
            var liveEffects = game.Services.Effects.EffectCount;
            checkedFork = Task.Run(async () =>
            {
                Assert.Equal(waiting ? 1 : 0, livePending);
                Assert.Equal(waiting ? 0 : 1, liveStack.Length);
                using var copy = new GameCopy(game, step: StepStateType.DeclareBlockers);
                await copy.ResolveAsync();
                Assert.Empty(copy.Services.Stack.GetAll());
                Assert.Equal((5, 25), Pt(copy.Of(bearer)));
                Assert.Equal(liveStack, OnStack(game));
                Assert.Equal(livePending, game.Services.Triggers.PendingCount);
                Assert.Equal(liveEffects, game.Services.Effects.EffectCount);
                Assert.Equal((0, 20), Pt(bearer));
            });
            // Both games must be inspected before the live declaration can continue.
            try { checkedFork.GetAwaiter().GetResult(); }
            catch { /* Await again in the test so event dispatch cannot hide a failure. */ }
        }
    }

    [Fact]
    public async Task CopiesKeepBothEqualIntrinsicInstancesAndBaseStats()
    {
        using var game = Table();
        var definition = CardDefinition.Creature("Two instances", "", 0, 20)
            .WithAbility(new AbilityDef.Keyword("Bushido") { Value = 2 })
            .WithAbility(new AbilityDef.Keyword("Bushido") { Value = 2 });
        var source = game.Place(game.Alice, (Creature)DefinitionBuild.Build(definition, game.Alice));
        game.Services.Effects.Register(AbilityEffects.Gains(source, GrantedAbility.Keyword("Bushido", 5)));
        var layerCopy = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        CopyEffects.RegisterCopy(game.Services.Effects, layerCopy, source);
        game.Services.Effects.Register(AbilityEffects.Gains(layerCopy, GrantedAbility.Keyword("Bushido", 2)));
        Assert.Equal(new[] { 2, 2, 2 }, game.Services.Effects.Compute(layerCopy).ValuesOf("Bushido"));
        var token = TokenFactory.CreateOnBattlefield(TokenFactory.CopiableValuesOf(layerCopy), game.Bob, game.Services.Zones);
        var copyAfterPumping = (Permanent?)null;
        Attack(game, source);
        Block(game, token, source);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            var original = Assert.Single(OnStack(game), t => ReferenceEquals(t.Source, source) && t.KeywordValue == 5);
            OntoTheStack.Put(game.Services.Stack, original.NewFiring(), game.Services.EventBus);
            return PriorityAction.Pass;
        });
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            Assert.Equal((14, 34), Pt(source));
            copyAfterPumping = Assert.Single(TokenFactory.CreateCopies(source, game.Bob));
            Assert.Equal((0, 20), Pt(copyAfterPumping));
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.NotNull(copyAfterPumping);
        foreach (var copy in new[] { layerCopy, token, copyAfterPumping })
            Assert.Equal(new int?[] { 2, 2 }, copy.Abilities.OfType<TriggeredAbility>().Where(IsBushido).Select(t => t.KeywordValue));
        Assert.Equal((0, 20), Pt(source));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(10, 1)]
    [InlineData(100, 1)]
    [InlineData(1, 2)]
    [InlineData(10, 2)]
    [InlineData(100, 2)]
    public async Task DeclarationMembershipScalesWithZeroAllocationOnMisses(int blockers, int instances)
    {
        using var game = Table();
        var attacker = Give(game, game.Alice, "Attack", 1);
        var bystander = Give(game, game.Bob, "Unassigned", 1);
        var condition = Assert.Single(bystander.Abilities.OfType<TriggeredAbility>()).Condition;
        var definition = CardDefinition.Creature("Block", "", 0, 20)
            .WithAbility(new AbilityDef.Keyword("Bushido") { Value = 1 });
        if (instances == 2) definition.WithAbility(new AbilityDef.Keyword("Bushido") { Value = 1 });
        var defenders = Enumerable.Range(0, blockers)
            .Select(_ => game.Place(game.Bob, (Creature)DefinitionBuild.Build(definition, game.Bob))).ToArray();
        Attack(game, attacker);
        game.Script(game.Bob).QueueBlockers(new BlockPlan(defenders.Select(d => new BlockerDeclaration(d, attacker)).ToArray()));
        var allocated = -1L;
        var misses = 0;
        game.Services.EventBus.Subscribe<BlockersDeclaredEvent>(e =>
        {
            var listener = Assert.Single(bystander.Abilities.OfType<TriggeredAbility>());
            condition.Matches(e, listener);
            var start = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 1000; i++)
                if (condition.Matches(e, listener)) misses++;
            allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        });
        var effectsBefore = game.Services.Effects.EffectCount;
        var effectsOnLastResolution = 0;
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(e =>
        {
            if (e.StackObject is TriggeredAbility t && IsBushido(t))
                effectsOnLastResolution = game.Services.Effects.EffectCount;
        });
        var resolved = Record(game);

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(0, allocated);
        Assert.Equal(0, misses);
        Assert.Equal(blockers * instances + 1, resolved.Count);
        Assert.Equal(blockers * instances + 1, effectsOnLastResolution - effectsBefore);
        Assert.DoesNotContain(resolved, firing => firing.Item1 == bystander.Name);
        Assert.Equal(effectsBefore, game.Services.Effects.EffectCount);
    }

    private static TestGame Table()
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Island", 12).ToArray());
        return new TestGame(seat, seat, seat);
    }

    private static Creature Give(TestGame game, Player player, string name, int value, ZoneType zone = ZoneType.Battlefield) =>
        game.Place(player, (Creature)DefinitionBuild.Build(CardDefinition.Creature(name, "", 0, 20)
            .WithAbility(new AbilityDef.Keyword("Bushido") { Value = value }), player), zone);

    private static void Attack(TestGame game, params Permanent[] attackers) =>
        game.Script(game.Alice).QueueAttackers(new CombatPlan(attackers.Select(a => new AttackerDeclaration(a, game.Bob)).ToArray()));

    private static void Block(TestGame game, Permanent blocker, params Permanent[] attackers) =>
        game.Script(blocker.Controller!).QueueBlockers(new BlockPlan(attackers.Select(a => new BlockerDeclaration(blocker, a)).ToArray()));

    private static bool IsBushido(TriggeredAbility t) => t.KeywordName == "Bushido";

    private static TriggeredAbility[] OnStack(TestGame game) =>
        game.Services.Stack.GetAll().OfType<TriggeredAbility>().Where(IsBushido).ToArray();

    private static (int, int) Pt(Permanent p) => (p.GetEffectivePower(), p.GetEffectiveToughness());

    private static List<(string, int, int)> Record(TestGame game)
    {
        var resolved = new List<(string, int, int)>();
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(e =>
        {
            if (e.StackObject is not TriggeredAbility { Source: Permanent bearer } t || !IsBushido(t)) return;
            resolved.Add((bearer.Name, bearer.GetEffectivePower(), bearer.GetEffectiveToughness()));
        });
        return resolved;
    }
}
