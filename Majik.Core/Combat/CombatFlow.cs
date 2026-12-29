using System.Collections.Immutable;
using Majik.Core.Cards;
using Majik.Core.Combat.Declarations;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Zones;

namespace Majik.Core.Combat;

/// <summary>
/// Async combat orchestrator (CR 506-511) covering Phase 14 keyword set:
///
///   1. declare attackers, staged (<see cref="AttackDeclaring"/>, CR 508.1)
///   2. begin the declare blockers step; each attacked defending player
///      declares, staged (<see cref="BlockDeclaring"/>, CR 509.1, 802.4)
///   3. assign and deal combat damage, with a priority round before the second
///      damage step when first strike or double strike splits it (CR 510.1–4)
///
/// Keywords honored: First strike, Double strike, Deathtouch, Lifelink,
/// Trample, Indestructible, Vigilance. Deathtouch effect:
/// any non-zero damage dealt to a creature is lethal regardless of toughness.
/// Trample: after lethal-each on blockers, overflow goes to defender.
/// Indestructible: SBA does not destroy (handled in StateBasedActions).
/// </summary>
public sealed class CombatFlow
{
    private readonly IEventBus _bus;
    private readonly StateBasedActions _sba;
    private readonly Majik.Core.Effects.ReplacementBus _replacements;
    private readonly AttackRestrictionRegistry _attackRestrictions;
    private readonly Majik.Core.Effects.ContinuousEffectsService _effects;

    public CombatFlow(IEventBus bus, StateBasedActions sba,
        Majik.Core.Effects.ReplacementBus replacements,
        AttackRestrictionRegistry attackRestrictions,
        Majik.Core.Effects.ContinuousEffectsService effects)
    {
        _bus = bus ?? throw new ArgumentNullException(nameof(bus));
        _sba = sba ?? throw new ArgumentNullException(nameof(sba));
        _replacements = replacements ?? throw new ArgumentNullException(nameof(replacements));
        _attackRestrictions = attackRestrictions ?? throw new ArgumentNullException(nameof(attackRestrictions));
        _effects = effects ?? throw new ArgumentNullException(nameof(effects));
    }

    /// <summary>The costs to attack and to block this combat reads.</summary>
    public AttackRestrictionRegistry AttackRestrictions => _attackRestrictions;

    /// <summary>CR 511.3 — set by a turn that runs its own end of combat step:
    /// the creatures stay attacking and blocking through that step, and the
    /// turn removes them from combat as it ends. Unset, combat ends with the
    /// damage step.</summary>
    public bool TurnEndsCombat { get; set; }

    /// <summary>The game <paramref name="attacker"/> fights the combat in:
    /// its <see cref="Majik.Core.Game.Game.Combat"/> is the combat.</summary>
    private static Majik.Core.Game.Game GameOf(Player attacker) =>
        attacker.Game ?? throw new InvalidOperationException(
            $"{attacker.Name} is seated in no game, and a combat is a game's (Game.Combat): build the game with GameBuilder.");

    /// <param name="grantStepPriority">
    /// CR 508.4, 509.4, 510.3–4 — <see cref="TurnDriver"/> runs a full priority
    /// round after attackers and blockers are declared and after the first
    /// damage batch in split combat. It settles state-based actions and pending
    /// triggers (CR 117.5, 704.3, 603.3) and lets players act before the next
    /// step. Direct callers may omit the callback.
    /// </param>
    /// <param name="enterStep">CR 509.1, 510.1 — begins a later combat step, before
    /// its turn-based action. Null (direct unit-test callers) has no steps.</param>
    /// <param name="agents">Who answers for each seat.</param>
    public async Task RunCombatAsync(
        Player attacker,
        IReadOnlyDictionary<Player, IPlayerAgent> agents,
        IReadOnlyList<Permanent> attackers,
        GameContext ctx,
        CancellationToken ct = default,
        Func<StepStateType, CancellationToken, Task>? grantStepPriority = null,
        Action<StepStateType>? enterStep = null)
    {
        ArgumentNullException.ThrowIfNull(agents);

        // CR 508.1 — the declaration, staged: nothing is attacking until it has
        // passed the check and its costs are paid.
        var game = attacker.Game;
        AttackProposal? proposal;
        DeclarationContext declaring;
        CombatPlan? retained = null;
        DeclarationContext? previous = null;
        while (true)
        {
            var request = new AttackRequest(attacker, attackers, ctx.AllPlayers, _effects, _attackRestrictions);
            declaring = new DeclarationContext(attacker, agents[attacker], ctx, _effects, _bus);
            if (retained is not null
                && (previous?.LockedOptionalCosts is null ? request.Check(retained) : request.CheckBoard(retained)) is null)
            {
                declaring.Retained = retained;
                declaring.LockedCost = previous?.LockedCost;
                declaring.LockedOptionalCosts = previous?.LockedOptionalCosts;
                declaring.TollAgreed = previous?.TollAgreed == true;
            }
            DeparturePoint? interrupted = null;
            try { proposal = await AttackDeclaring.RunAsync(request, declaring, ct); }
            catch (DecisionInterrupted retry)
            {
                proposal = null;
                interrupted = retry.Intake;
            }

            if (proposal is { Paid: true } || game is null
                || (interrupted ?? game.PendingCheckpoint(DepartureBoundary.Action, answered: proposal is not null)) is not { } point)
                break;
            declaring.ReleaseHeld();
            await game.DrainDeparturesAsync(point, ct);
            if (attacker.HasLost || game.PlayersInGame.Count < 2) return;
            attackers = CombatDeclarationRules.EligibleAttackers(attacker, ctx.AllPlayers, _effects);
            if (attackers.Count == 0) return;
            retained = declaring.Retained as CombatPlan;
            previous = declaring;
        }

        // CR 508.8 — no creature is declared: nothing attacks, and there are
        // no declare blockers and combat damage steps.
        if (proposal!.Declared!.Attackers.Count == 0)
        {
            attacker.Game?.EndCombat();
            return;
        }

        // CR 508.1k — from here the game's combat is the only record of who
        // attacks what.
        game ??= GameOf(attacker);
        var combat = game.BeginCombat(attacker);
        AttackDeclaring.Commit(proposal, combat, declaring);

        // CR 508.4 — the declare-attackers step grants priority AFTER attackers
        // are declared and their "whenever ~ attacks" triggers (CR 508.1f) have
        // fired. Run a full priority round here so those pending triggers are put
        // on the stack (CR 603.3), state-based actions are checked (CR 704), the
        // stack resolves, and both players may respond — all BEFORE blockers are
        // declared. Without this, attack triggers (Goblin Guide, etc.) sat
        // pending and only drained after combat damage, far too late.
        if (grantStepPriority != null)
        {
            await grantStepPriority(StepStateType.DeclareAttackers, ct);
            // CR 725 — the turn or combat phase was ended: no further step of it begins.
            if (attacker.Game?.PeriodEnding is not null) return;
        }

        // CR 508.8 — the declaration already happened. Even if every
        // attacker has left combat, the later steps still happen, and a
        // creature put attacking after blocks is unblocked (CR 508.4).
        // CR 800.4j — this turn can continue without the active player.
        if (game.Players.Count(static player => !player.HasLost) < 2) return; // CR 104.1

        await RunCombatFromBlocksAsync(attacker, agents, ctx, ct, grantStepPriority, enterStep);
    }

    /// <summary>
    /// CR 509+ — the post-declaration half of combat: blocker declaration,
    /// block triggers (CR 509.1h), the declare-blockers priority window
    /// (CR 509.4), and the damage steps (CR 510), for the attack the game's
    /// combat records (<see cref="Majik.Core.Game.Game.Combat"/>). Called by
    /// <see cref="RunCombatAsync"/> on the normal path and directly for a
    /// simulated copy made in the declare blockers step (root block search):
    /// the copy has the live game's combat, whose declaration ALREADY happened
    /// live (attackers tapped, attack triggers fired) — re-running the
    /// declaration half there would double-fire CR 508.1f triggers. With no
    /// combat, nothing happens.
    /// </summary>
    public async Task RunCombatFromBlocksAsync(
        Player attacker,
        IReadOnlyDictionary<Player, IPlayerAgent> agents,
        GameContext ctx,
        CancellationToken ct = default,
        Func<StepStateType, CancellationToken, Task>? grantStepPriority = null,
        Action<StepStateType>? enterStep = null)
    {
        ArgumentNullException.ThrowIfNull(agents);
        if (attacker.Game is not { Combat: { } combat } game) return;

        // CR 509.1 — declaring blockers is the first thing the declare blockers
        // step does, from the creatures as they are then: the candidates, and
        // with them every restriction and requirement.
        enterStep?.Invoke(StepStateType.DeclareBlockers);
        var step = ctx.AtStep(StepStateType.DeclareBlockers);

        // CR 802.4 — each attacked defending player declares, in APNAP order,
        // against the creatures attacking them or theirs. CR 800.4a — one who
        // has left the game has no creatures and declares nothing; the
        // creatures attacking them stay attacking, unblocked.
        var blocks = new List<BlockProposal>();
        Dictionary<Player, BlockProposal>? prior = null;
        while (true)
        {
            var interrupted = false;
            DeparturePoint? intake = null;
            foreach (var defender in Majik.Core.Services.ApnapOrdering.Players(combat.AttackedPlayers, attacker))
            {
                if (defender.HasLost) continue;
                var request = new BlockRequest(
                    defender, combat.AttackingCreatures(defender),
                    CombatDeclarationRules.EligibleBlockers(defender, _effects), _effects, _attackRestrictions);
                var held = prior?.GetValueOrDefault(defender);
                if (held is { Checked: true } && BlockDeclaring.StillLegal(held, request))
                {
                    blocks.Add(held);
                    continue;
                }
                if (held is { Paid: true })
                {
                    BlockDeclaring.ReversePayment(held, _bus);
                    prior!.Remove(defender);
                }
                var declaring = new DeclarationContext(defender, agents[defender], step.AsSeenBy(defender), _effects, _bus);
                if (held is { Checked: false }
                    && (held.Cost is null ? request.Check(held.Declared!) : request.Board.Check(held.Declared!)) is null)
                {
                    declaring.Retained = held.Declared;
                    declaring.LockedCost = held.Cost;
                    declaring.TollAgreed = held.TollAgreed;
                }
                try { blocks.Add(await BlockDeclaring.RunAsync(request, declaring, ct)); }
                catch (DecisionInterrupted retry)
                {
                    if (declaring.Retained is BlockPlan chosen)
                        blocks.Add(new BlockProposal(request)
                        {
                            Declared = chosen, Cost = declaring.LockedCost, TollAgreed = declaring.TollAgreed,
                        });
                    interrupted = true;
                    intake = retry.Intake;
                    break;
                }
            }

            if ((intake ?? game.PendingCheckpoint(DepartureBoundary.Action, answered: !interrupted)) is not { } point) break;
            await game.DrainDeparturesAsync(point, ct);
            prior = ApnapDecisions.Retain(blocks, prior, static p => p.Request.Defender);
            // CR 508.8, 800.4j — the attacking player leaving ends neither this
            // step nor the combat: their creatures are gone, so nobody is left to
            // declare blockers, and the steps go on without them.
            var abandon = game.PlayersInGame.Count < 2; // CR 104.1
            foreach (var defender in prior.Keys.ToArray())
            {
                if (!abandon && !defender.HasLost && combat.AttackedPlayers.Contains(defender)) continue;
                BlockDeclaring.ReversePayment(prior[defender], _bus);
                prior.Remove(defender);
            }
            if (abandon) return;
            blocks.Clear();
        }

        // CR 509.1g, 509.1h — committed BEFORE the declare-blockers priority
        // window runs: an ability used in this step reads who blocks what
        // (Eiganjo's "target attacking or blocking creature"; ninjutsu, CR
        // 702.49).
        BlockDeclaring.Commit(blocks, combat, _bus);

        // CR 509.4 — the declare-blockers step grants priority AFTER blockers
        // are declared and their "whenever ~ blocks / becomes blocked" triggers
        // (CR 509.1h) have fired. Same priority round as above: pending triggers
        // go on the stack, SBAs run, the stack resolves, players respond — all
        // BEFORE combat damage is dealt.
        if (grantStepPriority != null)
        {
            await grantStepPriority(StepStateType.DeclareBlockers, ct);
            // CR 725 — the turn or combat phase was ended: no further step of it begins.
            if (attacker.Game?.PeriodEnding is not null) return;
        }

        await RunCombatDamageAsync(attacker, agents, ctx, ct, grantStepPriority, enterStep);
    }

    /// <summary>
    /// CR 510 — the combat damage steps of the game's combat, after the declare blockers step: called at the
    /// end of <see cref="RunCombatFromBlocksAsync"/>, and directly for a copy made in the declare blockers
    /// step after its blocks, which are not declared again.
    /// </summary>
    internal async Task RunCombatDamageAsync(
        Player attacker,
        IReadOnlyDictionary<Player, IPlayerAgent> agents,
        GameContext ctx,
        CancellationToken ct,
        Func<StepStateType, CancellationToken, Task>? grantStepPriority,
        Action<StepStateType>? enterStep,
        bool resumingDamage = false)
    {
        if (attacker.Game is not { Combat: { } combat } game) return;

        // CR 104.1 — a game that ended during blockers has no damage step.
        if (game.Players.Count(static player => !player.HasLost) < 2) return;

        // CR 510.1 — the combat damage step begins; its first action is to
        // assign and deal the damage. Who deals and receives it is read from
        // the combat as it is now: a creature put onto the battlefield
        // attacking or blocking since is in (CR 508.4, 509.4; one that arrived
        // attacking after blockers were declared is unblocked), one that left
        // is out (CR 506.4).
        if (!resumingDamage) enterStep?.Invoke(StepStateType.CombatDamage);

        // CR 510.4 — save the first step's eligibility for the regular step and for a fork at any of its questions.
        if (combat.DamageStep == CombatState.DamageProgress.Starting)
        {
            ImmutableHashSet<ObjectRef>.Builder? first = null;
            foreach (var creature in combat.AttackingOrBlocking())
                if (CombatAbilities.HasFirstOrDoubleStrike(creature))
                    (first ??= ImmutableHashSet.CreateBuilder<ObjectRef>()).Add(creature.Ref);
            if (first is not null) combat.StartFirstStrike(first.ToImmutable());
        }

        if (combat.FirstStrikers is { } firstStrikers)
        {
            if (combat.DamageStep == CombatState.DamageProgress.FirstStrike)
            {
                await AssignAndDealDamage(combat, c => firstStrikers.Contains(c.Ref), agents, ctx, ct, firstStrike: true);
                combat.MarkFirstStrikeDamageDealt();
                await CleanupAfterDamageAsync(game, ct);
            }

            if (combat.DamageStep == CombatState.DamageProgress.BetweenStrikes)
            {
                // CR 510.3–4, 104.1, 800.4j — finish this priority round even if the active player has left.
                if (game.Players.Count(static p => !p.HasLost) < 2) return;
                if (grantStepPriority is not null) await grantStepPriority(StepStateType.CombatDamage, ct);
                ct.ThrowIfCancellationRequested();
                if (game.Players.Count(static p => !p.HasLost) < 2 || game.Combat != combat || game.PeriodEnding is not null) return;
                combat.StartRegularDamage();
                enterStep?.Invoke(StepStateType.CombatDamage);
            }

            // CR 510.4 — check first-step eligibility as that step began, and double strike now.
            await AssignAndDealDamage(combat, c => !firstStrikers.Contains(c.Ref) || CombatAbilities.HasDoubleStrike(c), agents, ctx, ct);
        }
        else
        {
            await AssignAndDealDamage(combat, static _ => true, agents, ctx, ct);
        }

        combat.MarkCombatDamageDealt();
        await CleanupAfterDamageAsync(game, ct);

        // CR 511.3 — combat is over: every creature is removed from combat, so
        // one that was attacking or blocking is no longer reported as such in
        // the post-combat main phase (or a later combat). A turn with its own
        // end of combat step does it as that step ends.
        if (!TurnEndsCombat) EndCombat(game, _bus);
    }

    /// <summary>
    /// CR 511.3 — the game's combat ends: <see cref="Majik.Core.Domain.DomainEvents.CombatEndedEvent"/>
    /// while it is still as it was, then every creature is removed from
    /// combat. Nothing happens in a game that is in no combat.
    /// </summary>
    internal static void EndCombat(Majik.Core.Game.Game game, IEventBus? events)
    {
        if (game.Combat is not { } combat) return;
        events?.Publish(new Majik.Core.Domain.DomainEvents.CombatEndedEvent(combat));
        game.EndCombat();
    }

    /// <summary>
    /// #4125 — CR 510.1, 510.2: every attacking and blocking creature's
    /// combat damage for the step is assigned first, from the creatures as
    /// they are now (<see cref="CombatDamageAssignment"/>), then all of it is
    /// dealt as one event through the damage funnel.
    /// </summary>
    private async Task AssignAndDealDamage(
        CombatState combat,
        Func<Permanent, bool> dealsDamage,
        IReadOnlyDictionary<Player, IPlayerAgent> agents,
        GameContext ctx,
        CancellationToken ct,
        bool firstStrike = false)
    {
        var game = GameOf(combat.AttackingPlayer);
        var choices = new DamageDecisions(agents, ctx);
        IReadOnlyList<AssignedCombatDamage>? assigned;
        while (true)
        {
            // CR 506.4 — only the creatures in combat now deal and receive combat
            // damage. An attacker that became blocked stays blocked when every
            // creature blocking it has left combat (CR 509.1h), and one attacking
            // a planeswalker that has left attacks nothing (CR 506.4c).
            var attackers = combat.AttackingCreatures()
                .Select(attacker => new CombatDamageAssignment.AttackingCreature(attacker,
                    combat.DefenderOf(attacker), combat.BlockersOf(attacker), combat.IsBlocked(attacker)))
                // CR 800.4e — combat damage that would be assigned to a player who
                // has left the game is not assigned. The creature attacking them is
                // still an attacking creature; it deals no combat damage.
                .Where(attack => attack.Defending is not Player { HasLost: true })
                .ToList();

            try
            {
                assigned = await CombatDamageAssignment.AssignAsync(
                    attackers, dealsDamage, choices.Ask, choices.Ask, ct,
                    combat.DefendingPlayers, combat: combat).ConfigureAwait(false);
            }
            catch (DecisionInterrupted) { assigned = null; }

            if (game.PendingCheckpoint(DepartureBoundary.Action, answered: assigned is not null) is not { } point)
                break;
            await game.DrainDeparturesAsync(point, ct);
            if (game.PlayersInGame.Count < 2 || combat.AttackingPlayer.HasLost) return;
            choices.Rebuild();
        }

        await DamageFunnel.DealTogetherAsync(assigned!, ctx, agents.GetValueOrDefault(combat.AttackingPlayer),
            _bus, _replacements, firstStrike, ct).ConfigureAwait(false);
    }

    // CR 510.1c-e. Keep a completed division only for the same source
    // and recipients, in order, and only if the shared judge still accepts it.
    private sealed class DamageDecisions(IReadOnlyDictionary<Player, IPlayerAgent> agents, GameContext view)
    {
        private readonly record struct Split(CombatDamageChoice Choice, IReadOnlyList<int> Amounts, int Generation);
        private Dictionary<ObjectRef, Split>? _answers;
        private int _generation;

        public void Rebuild() => _generation++;

        public async Task<IReadOnlyList<int>> Ask(CombatDamageChoice choice, CancellationToken ct)
        {
            var source = choice.Source.Ref;
            if (_answers?.TryGetValue(source, out var saved) == true && saved.Generation != _generation
                && SameRecipients(saved.Choice, choice)
                && CombatDamageAssignment.IsLegal(choice, saved.Amounts))
            {
                _answers[source] = saved with { Generation = _generation };
                return saved.Amounts;
            }
            var player = choice.Source.Controller!;
            var answer = await AgentDecisions.Of(agents[player]).Ask(
                CombatDamageAssignment.Question(player, choice, view.AtStep(StepStateType.CombatDamage), retryAction: true), ct);
            if (view.AllPlayers.Count > 2) (_answers ??= [])[source] = new(choice, answer, _generation);
            return answer;
        }

        private static bool SameRecipients(CombatDamageChoice old, CombatDamageChoice current)
        {
            if (old.Recipients.Count != current.Recipients.Count) return false;
            for (var i = 0; i < current.Recipients.Count; i++)
                if (!ReferenceEquals(old.Recipients[i].Target, current.Recipients[i].Target)) return false;
            return true;
        }
    }

    private async Task CleanupAfterDamageAsync(Majik.Core.Game.Game game, CancellationToken ct)
    {
        await game.Services.Triggers.DrainReturnsAsync(ct: ct).ConfigureAwait(false);
        await _sba.CheckStateBasedActionsAsync(game.Players, ct).ConfigureAwait(false);
    }
}
