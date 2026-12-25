using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Game.Proposals;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;

namespace Majik.Core.Combat.Declarations;

/// <summary>
/// What a stage of a declaration works with: the declaring player, who answers
/// for them, and what the declaration has done that a reversal takes back
/// (CR 734.1).
/// </summary>
internal sealed class DeclarationContext(
    Player player, IPlayerAgent agent, GameContext view, ContinuousEffectsService effects, IEventBus events)
{
    private List<HeldAttackTap>? _held;
    internal object? Retained { get; set; }
    internal ManaCost? LockedCost { get; set; }
    internal IReadOnlyList<(Permanent Creature, Keywords.ExertAsItAttacksAbility Cost)>? LockedOptionalCosts { get; set; }
    internal bool TollAgreed { get; set; }

    public Player Player { get; } = player;
    public IPlayerAgent Agent { get; } = agent;
    public GameContext View { get; } = view;
    public ContinuousEffectsService Effects { get; } = effects;
    public IEventBus Events { get; } = events;
    public bool RequiresReview =>
        (Player.Game?.Services.Decisions.Policy ?? DecisionPolicy.Default).For(Agent.Kind).RequiresCorrection;

    public Task<TAnswer> ChooseAsync<TAnswer>(Decision<TAnswer> decision, string? reviewReason, CancellationToken ct)
    {
        if (reviewReason is null) return AgentDecisions.Of(Agent).Ask(decision, ct);
        var channel = Player.Game?.Services.Decisions ?? DecisionChannel.OfNoGame();
        return channel.ReviewOf(Agent, decision, reviewReason, ct);
    }

    /// <summary>CR 508.1f, 702.20b — choose the whole tap set before
    /// any tap can change another attacker's vigilance.</summary>
    public void HoldAttackTaps(IReadOnlyList<AttackerDeclaration> attackers)
    {
        for (var i = 0; i < attackers.Count; i++)
        {
            var permanent = attackers[i].Attacker;
            if (!permanent.IsTapped && !CombatAbilities.HasVigilance(permanent))
                (_held ??= new(Math.Min(attackers.Count, 4))).Add(new HeldAttackTap(permanent, permanent.Ref));
        }
        if (_held is null) return;
        foreach (var tap in _held) tap.Permanent.HoldTapped();
    }

    /// <summary>CR 508.1f, 508.2b — announce the taps that stood together,
    /// before 508.1k records the new attackers.</summary>
    public void CommitHeldTaps()
    {
        if (_held is not { Count: > 0 } held) return;
        using (Effects.ChangeTogether())
        {
            foreach (var tap in held)
                if (tap.StillCurrent) tap.Permanent.AnnounceTapped(Player);
        }
        held.Clear();
    }

    /// <summary>Takes back every tap the declaration holds.</summary>
    public void ReleaseHeld()
    {
        if (_held is null) return;
        foreach (var tap in _held)
            if (tap.StillCurrent) tap.Permanent.ReverseTap();
        _held.Clear();
    }

    private readonly record struct HeldAttackTap(Permanent Permanent, ObjectRef Object)
    {
        public bool StillCurrent => TrackedObject.StillNames(Permanent, Object);
    }

    /// <summary>
    /// CR 508.1i-j, 509.1e-f — pays a declaration's total cost, once: the
    /// player agrees to it, activates mana abilities and pays all of it
    /// through <see cref="Payment"/>. A declined, cancelled or failed payment
    /// reverses the declaration.
    /// </summary>
    public async Task<PaymentReceipt> PayAsync(ManaCost cost, string question, string what, ICard source, string rule, CancellationToken ct)
    {
        // The cost is no spell's and no ability's, so mana with a spend
        // restriction does not pay it (CR 106.6).
        var total = TotalCost.OfMana(cost, ManaSpendContext.None, what: what);
        var payment = new PaymentContext(Player, Effects, Events);
        var unpaid = new DeclarationReversedException(rule, $"{cost.ToBraceString()} to {what} was not paid");
        if (!Payment.IsPayable(total, payment)) throw unpaid;
        if (!TollAgreed)
        {
            TollAgreed = await AgentDecisions.Of(Agent).Ask(new YesNo(
                Player,
                new DecisionContext(DecisionReason.DeclarationCost, question)
                {
                    // Keep the normal yes/no route so recordings and replays include this answer.
                    View = Agent.Kind == SeatKind.Bot ? View.ForDeclarationPayment() : View,
                    SourceName = source.Name,
                }) { RetryAction = true },
                ct).ConfigureAwait(false);
            if (!TollAgreed) throw unpaid;
        }

        var decisions = AgentDecisions.Of(Agent);
        PaymentPlan? plan;
        using (new ProposalPipeline.ChoiceScope(Player, DepartureBoundary.Action))
            plan = await Payment.ChooseAsync(total, payment, source, decisions, View, ct).ConfigureAwait(false);
        if (Player.Game is { Players.Count: > 2 } game
            && game.PendingCheckpoint(DepartureBoundary.Action, answered: true) is { } point)
            throw new DecisionInterrupted { Intake = point };
        if (plan is null) throw unpaid;
        var receipt = await Payment.ExecuteAsync(total, plan, payment, View, ct).ConfigureAwait(false);
        if (receipt.Paid) return receipt;
        // CR 734.1 — the mana abilities activated for it are reversed.
        if (receipt is { Reversed: false, Mana: { } mana }) mana.Reverse();
        throw unpaid;
    }
}

/// <summary>One step of CR 508.1 or 509.1.</summary>
internal interface IDeclarationStage<TProposal>
{
    /// <summary>The rule the stage is.</summary>
    string Rule { get; }

    /// <summary>Does the step. Returns the proposal with the step's part
    /// filled in; throws <see cref="DeclarationReversedException"/> when the
    /// step cannot be completed.</summary>
    Task<TProposal> RunAsync(TProposal proposal, DeclarationContext context, CancellationToken ct);

    /// <summary>Only choosing changes during review. The other stages still run normally.</summary>
    Task<TProposal> ReviewAsync(TProposal proposal, DeclarationContext context, string reason, CancellationToken ct) =>
        RunAsync(proposal, context, ct);
}

/// <summary>CR 734.1 — a declaration that cannot be completed.</summary>
internal sealed class DeclarationReversedException(string rule, string reason) : Exception(reason)
{
    public string Rule { get; } = rule;
}

/// <summary>
/// Runs a declaration's stages. One that cannot be completed is reversed (the
/// game is as it was before it, CR 734.1) and the player declares again.
/// </summary>
internal static class DeclarationPipeline
{
    /// <summary>After this many reversals, propose the cost-free declaration.
    /// Interactive seats must submit a declaration before it can stand.</summary>
    internal const int MaxReversals = 8;

    /// <param name="propose">A fresh proposal, or the cost-free declaration
    /// when a non-interactive seat reaches its last try.</param>
    public static async Task<TProposal> RunAsync<TProposal>(
        IReadOnlyList<IDeclarationStage<TProposal>> stages,
        Func<bool, TProposal> propose,
        DeclarationContext context,
        CancellationToken ct)
    {
        var reversals = 0;
        var takeRepair = false;
        string? reviewReason = null;
        while (true)
        {
            try
            {
                var proposal = propose(takeRepair);
                foreach (var stage in stages)
                    proposal = await (reviewReason is null ? stage.RunAsync(proposal, context, ct)
                        : stage.ReviewAsync(proposal, context, reviewReason, ct)).ConfigureAwait(false);
                return proposal;
            }
            catch (DeclarationReversedException reversed) when (!takeRepair)
            {
                context.ReleaseHeld();
                context.Retained = null;
                context.LockedCost = null;
                context.LockedOptionalCosts = null;
                context.TollAgreed = false;
                context.Events.Publish(new DeclarationReversedEvent(context.Player, reversed.Rule, reversed.Message));
                var reason = $"{reversed.Message} (CR {reversed.Rule}, 734.1).";
                reversals = Math.Min(reversals + 1, MaxReversals);
                if (reversals >= MaxReversals && context.RequiresReview)
                {
                    reviewReason = reason;
                }
                else
                {
                    context.Agent.NotifyActionReversed($"{reason} Declare again.");
                    takeRepair = reversals >= MaxReversals;
                }
            }
            catch
            {
                context.ReleaseHeld();
                throw;
            }
        }
    }

    /// <summary>A declaration the check stage received illegal. The channel
    /// judged the answer with the same function, so this is an engine defect:
    /// reported, and the nearest legal declaration stands.</summary>
    public static void ReportDefect(Player player, string reason) =>
        EngineDiagnostics.Report(
            new InvalidOperationException(reason),
            $"{player.Name}: an illegal combat declaration passed the decisions channel");
}
