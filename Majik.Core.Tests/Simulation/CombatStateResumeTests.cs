using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;
using Majik.Core.Payments;

namespace Majik.Core.Tests.Simulation;

/// <summary>
/// Combat-state resume seam (root block search): a sandbox copied from a
/// mid-combat live game has that game's combat (<see cref="CombatState"/>),
/// so it must reach the defender's block decision with the REAL declared
/// attackers (InstanceId match), each attacking what it attacks in the live
/// game, and must NOT re-run the declaration half (CR 508.1f events fired
/// live, before the copy).
/// </summary>
public sealed class CombatStateResumeTests
{
    private readonly TestGame _game = new();

    [Fact]
    public async Task ResumeIntoBlocksFinishesTheCurrentCombatBeforeTheClonedAdditionalPhases()
    {
        var (alice, bob) = (_game.Alice, _game.Bob);
        var bear = (Permanent)_game.Place(alice, "Grizzly Bears");
        LiveAttack.Declare(alice, bob, bear);
        _game.Services.Registries.AdditionalCombats.EnqueueAdditional(followedByMainPhase: true);
        _game.Services.Registries.AdditionalCombats.EnqueueAdditional();
        var sandbox = SandboxGame.From(_game.Players, new GameRandom(81357),
            _ => new ScriptedAgent { PlainAnswers = true }, _game.Services.Stack, _game.Services.TurnState);
        var copyAlice = sandbox.State.PlayerFor(alice);
        var copyBob = sandbox.State.PlayerFor(bob);
        var steps = new List<StepStateType>();
        sandbox.Bus.Subscribe<StepStartedEvent>(e =>
        {
            if (e.StepType is StepStateType.BeginningOfCombat or StepStateType.EndOfCombat or StepStateType.PostCombatMain)
                steps.Add(e.StepType);
        });

        await sandbox.ResumeAsync(PhaseStateType.Combat, copyAlice, turnNumber: 4, maxTurns: 4, within: StepStateType.DeclareBlockers, declaring: true);

        Assert.Equal([StepStateType.EndOfCombat, StepStateType.BeginningOfCombat, StepStateType.EndOfCombat,
            StepStateType.BeginningOfCombat, StepStateType.EndOfCombat, StepStateType.PostCombatMain,
            StepStateType.PostCombatMain], steps);
        Assert.Equal(18, copyBob.LifeTotal);
        Assert.Equal(20, bob.LifeTotal);
        Assert.Equal(2, _game.Services.Registries.AdditionalCombats.Pending);
        Assert.Equal(0, sandbox.Game.Services.Registries.AdditionalCombats.Pending);
    }

    [Fact]
    public async Task ResumeIntoBlocks_CanRespondInTheCopyBetweenTheDamageSteps()
    {
        var (alice, bob) = (_game.Alice, _game.Bob);
        var ace = (Permanent)_game.Place(alice, "Fencing Ace");
        _game.Place(alice, "Forest");
        var growth = _game.Place(alice, "Giant Growth", ZoneType.Hand);
        ace.Tap();
        LiveAttack.Declare(alice, bob, ace);
        var before = StateFingerprint.Of(_game.Players, _game.Services.Stack, _game.Services.Triggers.PendingCount);
        var liveHits = _game.Record<CombatDamageDealtEvent>();
        var script = new ScriptedAgent { PlainAnswers = true };
        var sandbox = SandboxGame.From(_game.Players, rng: new GameRandom(1),
            agentFactory: p => p.Id == alice.Id ? script : new ScriptedAgent { PlainAnswers = true },
            cardRepo: new EmbeddedCardRepository());
        var copyAlice = sandbox.State.PlayerFor(alice);
        var copyBob = sandbox.State.PlayerFor(bob);
        var copyAce = copyAlice.Zones.Battlefield.GetCards().Single(c => c.InstanceId == ace.InstanceId);
        var copyGrowth = copyAlice.Zones.Hand.GetCards().Single(c => c.InstanceId == growth.InstanceId);
        script.QueueTargets([copyAce]);
        var steps = new List<StepStateType>();
        var hits = new List<int>();
        var attacks = 0;
        sandbox.Bus.Subscribe<StepStartedEvent>(e => steps.Add(e.StepType));
        sandbox.Bus.Subscribe<CombatDamageDealtEvent>(e => hits.Add(e.Amount));
        sandbox.Bus.Subscribe<CreatureAttacksEvent>(_ => attacks++);
        script.QueuePriorityAt(StepStateType.CombatDamage, ctx =>
        {
            Assert.False(ctx.Combat!.CombatDamageDealt);
            Assert.Equal(19, copyBob.LifeTotal);
            return new PriorityAction.CastSpell(copyGrowth, []);
        });

        await sandbox.ResumeAsync(PhaseStateType.Combat, copyAlice, turnNumber: 4, maxTurns: 4, within: StepStateType.DeclareBlockers, declaring: true);

        Assert.Empty(script.ActionsReversed);
        Assert.Equal([StepStateType.CombatDamage, StepStateType.CombatDamage, StepStateType.EndOfCombat],
            steps.Where(s => s is >= StepStateType.BeginningOfCombat and <= StepStateType.EndOfCombat));
        Assert.Equal([1, 4], hits);
        Assert.Equal(15, copyBob.LifeTotal);
        Assert.Equal(0, attacks);
        Assert.Empty(liveHits);
        Assert.True(ace.IsAttacking());
        Assert.Equal(before, StateFingerprint.Of(_game.Players, _game.Services.Stack, _game.Services.Triggers.PendingCount));
    }

    [Fact]
    public async Task ResumeIntoBlocks_ReachesDefenderWithRealAttack_NoRedeclaration()
    {
        var alice = _game.Alice;
        var bob = _game.Bob;

        // Live pre-state: attack already DECLARED (attacker tapped, CR 508.1f
        // events fired in the live game before the clone).
        var liveAttacker = new Creature("Grizzly Bears", "1G", 2, 2);
        liveAttacker.ChangeOwner(alice);
        _game.Place(alice, liveAttacker);
        liveAttacker.HasSummoningSickness = false;
        liveAttacker.Tap();
        LiveAttack.Declare(alice, bob, liveAttacker);

        // An untapped potential blocker on the defending side.
        var liveBlocker = new Creature("Eager First-Year", "1W", 1, 2);
        liveBlocker.ChangeOwner(bob);
        _game.Place(bob, liveBlocker);

        IReadOnlyList<Permanent>? capturedAttackers = null;
        var recordingAgent = new RecordingDefenderAgent(
            attackers => capturedAttackers = attackers);

        var sandbox = SandboxGame.From(
            new[] { alice, bob },
            rng: new GameRandom(1),
            agentFactory: p => p.Id == bob.Id
                ? recordingAgent
                : new DeterministicBotAgent());

        var attacksFired = 0;
        sandbox.Bus.Subscribe<Majik.Core.Domain.DomainEvents.CreatureAttacksEvent>(
            _ => attacksFired++);

        var clonedActive = sandbox.State.PlayerFor(alice);

        await sandbox.ResumeAsync(
            PhaseStateType.Combat, clonedActive, turnNumber: 4, maxTurns: 4,
            within: StepStateType.DeclareBlockers, declaring: true);

        capturedAttackers.Should().NotBeNull("the defender's block ask must be reached");
        capturedAttackers!.Select(a => a.InstanceId)
            .Should().Equal(liveAttacker.InstanceId);
        attacksFired.Should().Be(0,
            "the declaration half ran live before the clone (CR 508.1f must not double-fire)");
        sandbox.State.PlayerFor(bob).LifeTotal.Should().Be(18, "the unblocked Bears dealt its damage in the copy");
        bob.LifeTotal.Should().Be(20, "and not in the live game");
        liveAttacker.IsAttacking().Should().BeTrue("the live game is still in its combat");
    }

    [Fact]
    public async Task ResumeIntoBlocks_AnAttackOnAPlaneswalker_IsOneInTheCopy()
    {
        // CR 508.1b, 510.1b — the copy's combat records what each attacker
        // attacks, so the damage goes to the planeswalker, not its controller.
        var alice = _game.Alice;
        var bob = _game.Bob;
        var liveAttacker = new Creature("Grizzly Bears", "1G", 2, 2);
        liveAttacker.ChangeOwner(alice);
        _game.Place(alice, liveAttacker);
        liveAttacker.HasSummoningSickness = false;
        liveAttacker.Tap();
        var walker = _game.Place(bob, new Planeswalker("Walker", "{3}", 4) { Owner = bob, Controller = bob });
        LiveAttack.Declare(alice, walker, liveAttacker);

        var sandbox = SandboxGame.From(
            new[] { alice, bob },
            rng: new GameRandom(1),
            agentFactory: p => p.Id == bob.Id
                ? new RecordingDefenderAgent(_ => { })
                : new DeterministicBotAgent());

        await sandbox.ResumeAsync(
            PhaseStateType.Combat, sandbox.State.PlayerFor(alice), turnNumber: 4, maxTurns: 4,
            within: StepStateType.DeclareBlockers, declaring: true);

        var copyOfBob = sandbox.State.PlayerFor(bob);
        copyOfBob.LifeTotal.Should().Be(20, "the Bears attacked the planeswalker");
        copyOfBob.Zones.Battlefield.GetCards().OfType<Planeswalker>().Single().Loyalty.Should().Be(2);
    }

    [Fact]
    public async Task ResumedBeforeTheDeclaration_TheCopyDeclaresItsOwnAttack()
    {
        // A copy of a game in combat, resumed at the start of the combat phase:
        // no creature is attacking until the copy declares (CR 506.1, 508.1).
        var alice = _game.Alice;
        var bob = _game.Bob;
        var liveAttacker = new Creature("Grizzly Bears", "1G", 2, 2);
        liveAttacker.ChangeOwner(alice);
        _game.Place(alice, liveAttacker);
        liveAttacker.HasSummoningSickness = false;
        LiveAttack.Declare(alice, bob, liveAttacker);

        IReadOnlyList<Permanent>? shown = null;
        var sandbox = SandboxGame.From(
            new[] { alice, bob },
            rng: new GameRandom(1),
            agentFactory: p => p.Id == bob.Id
                ? new RecordingDefenderAgent(attackers => shown = attackers)
                : new DeterministicBotAgent());
        var attacksFired = 0;
        var attackingAtBeginningOfCombat = -1;
        sandbox.Bus.Subscribe<Majik.Core.Domain.DomainEvents.CreatureAttacksEvent>(_ => attacksFired++);
        sandbox.Bus.Subscribe<Majik.Core.Events.StepStartedEvent>(e =>
        {
            if (e.StepType == StepStateType.BeginningOfCombat)
                attackingAtBeginningOfCombat = CombatStatus.AttackingCreatures(sandbox.State.PlayerFor(alice)).Count;
        });

        await sandbox.ResumeAsync(
            PhaseStateType.Combat, sandbox.State.PlayerFor(alice), turnNumber: 4, maxTurns: 4);

        attackingAtBeginningOfCombat.Should().Be(0, "the copy's combat phase begins with no creature attacking");
        (shown?.Count ?? 0).Should().Be(attacksFired, "the defender is shown the attack the copy declared");
    }

    [Fact]
    public async Task ResumeIntoBlocks_NoSurvivingAttacker_ReachesDamageAndEndOfCombat()
    {
        using var game = new TestGame(carol: new());
        var (alice, bob) = (game.Alice, game.Bob);
        var bears = (Permanent)game.Place(alice, "Grizzly Bears");
        LiveAttack.Declare(alice, bob, bears);
        game.Services.Zones.MoveCard(bears, ZoneType.Battlefield, ZoneType.Graveyard);

        var sandbox = SandboxGame.From(game.Players, rng: new GameRandom(1),
            agentFactory: _ => new ScriptedAgent { PlainAnswers = true });
        sandbox.State.PlayerFor(alice).Game!.Combat.Should().NotBeNull();
        var steps = new List<StepStateType>();
        var endedAt = new List<StepStateType>();
        sandbox.Bus.Subscribe<StepStartedEvent>(e => steps.Add(e.StepType));
        sandbox.Bus.Subscribe<CombatEndedEvent>(_ => endedAt.Add(steps[^1]));

        await sandbox.ResumeAsync(
            PhaseStateType.Combat, sandbox.State.PlayerFor(alice),
            turnNumber: 4, maxTurns: 4, within: StepStateType.DeclareBlockers, declaring: true);

        steps.Where(s => s is >= StepStateType.BeginningOfCombat and <= StepStateType.EndOfCombat)
            .Should().Equal(StepStateType.CombatDamage, StepStateType.EndOfCombat);
        endedAt.Should().Equal(StepStateType.EndOfCombat);
        sandbox.State.PlayerFor(alice).Game!.Combat.Should().BeNull();
        sandbox.State.PlayerFor(bob).LifeTotal.Should().Be(20);
        game.Game.Combat.Should().NotBeNull("the copy ended its own combat");
    }

    [Fact]
    public async Task ResumeIntoBlocks_WithNoCombat_GameContinues()
    {
        var alice = _game.Alice;
        var bob = _game.Bob;
        var sandbox = SandboxGame.From(
            new[] { alice, bob },
            rng: new GameRandom(1),
            agentFactory: _ => new DeterministicBotAgent());

        var result = await sandbox.ResumeAsync(
            PhaseStateType.Combat, sandbox.State.PlayerFor(alice),
            turnNumber: 4, maxTurns: 4, within: StepStateType.DeclareBlockers, declaring: true);

        result.Should().NotBeNull();
        sandbox.State.PlayerFor(bob).LifeTotal.Should().Be(20);
    }

    /// <summary>
    /// Pass-everything agent whose <see cref="DeclareBlockersAsync"/> records
    /// the attackers it was shown and blocks nothing.
    /// </summary>
    private sealed class RecordingDefenderAgent : Majik.TestSupport.StubAgent, IPlayerAgent
    {
        private readonly Action<IReadOnlyList<Permanent>> _onBlockAsk;

        public RecordingDefenderAgent(Action<IReadOnlyList<Permanent>> onBlockAsk)
            => _onBlockAsk = onBlockAsk;

        public Task<BlockPlan> DeclareBlockersAsync(GameContext ctx, IReadOnlyList<Permanent> attackers, IReadOnlyList<Permanent> eligibleBlockers, CancellationToken ct = default)
        {
            _onBlockAsk(attackers);
            return Task.FromResult(BlockPlan.None);
        }

        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext ctx, CancellationToken ct = default)
            => Task.FromResult(PriorityAction.Pass);

        public Task<MulliganDecision> ChooseMulliganAsync(GameContext ctx, IReadOnlyList<ICard> hand, int mulligansTaken, CancellationToken ct = default)
            => Task.FromResult(MulliganDecision.Keep);

        public Task<IReadOnlyList<ICard>> ChooseCardsToBottomAsync(GameContext ctx, IReadOnlyList<ICard> hand, int countToBottom, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<ICard>>(hand.Take(countToBottom).ToList());

        public Task<IReadOnlyList<object>> ChooseTargetsAsync(GameContext ctx, TargetRequest request, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<object>>(request.LegalCandidates.Take(request.MinTargets).ToList());

        public Task<int> ChooseXAsync(GameContext ctx, ICard source, CancellationToken ct = default)
            => Task.FromResult(0);

        public Task<int> ChooseModeAsync(GameContext ctx, IReadOnlyList<string> modes, IReadOnlyList<BotIntent>? modeIntents = null, CancellationToken ct = default)
            => Task.FromResult(0);

        public Task<IReadOnlyList<ITriggeredAbility>> OrderTriggersAsync(GameContext ctx, IReadOnlyList<ITriggeredAbility> mine, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<ITriggeredAbility>>(mine.ToList());

        public Task<PaymentAnswer> ChoosePaymentAsync(GameContext ctx, PaymentRequest request, CancellationToken ct = default)
            => Task.FromResult(PaymentAnswer.Proposed);

        public Task<CombatPlan> DeclareAttackersAsync(GameContext ctx, IReadOnlyList<Permanent> eligibleAttackers, CancellationToken ct = default)
            => Task.FromResult(CombatPlan.None);

        public Task<ScryAction.ScryDecision> ChooseScryDecisionAsync(GameContext? ctx, IReadOnlyList<ICard> peeked, CancellationToken ct = default)
            => Task.FromResult(new ScryAction.ScryDecision(ToBottom: peeked.ToList(), TopOrder: Array.Empty<ICard>()));

        public Task<SurveilAction.SurveilDecision> ChooseSurveilDecisionAsync(GameContext? ctx, IReadOnlyList<ICard> peeked, CancellationToken ct = default)
            => Task.FromResult(new SurveilAction.SurveilDecision(ToGraveyard: peeked.ToList(), TopOrder: Array.Empty<ICard>()));
    }
}
