using Majik.Core.Decisions;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game.Casting;
using Majik.Core.Game.Proposals;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;

namespace Majik.Core.Game.Activating;

/// <summary>One lettered step of CR 602.2.</summary>
internal interface IActivationStage
    : IStage<ActivationProposal, ActivationStageContext>, IDryStage<ActivationProposal, ActivationDryContext>;

/// <summary>What an activation's dry run reads: the game as the player with
/// priority sees it, and the mana they could make.</summary>
internal sealed record ActivationDryContext(GameContext Game, ManaAvailability Mana);

/// <summary>Why an ability can't be activated now: the engine's sentence, and
/// the few words the offer shows (Majik-Gaming-LLC/majik.client#114).</summary>
internal sealed record ActivationRefusal(string Brief, string Message);

/// <summary>
/// CR 601.2f, 602.2b — what an activation costs with the targets chosen for it:
/// the one pricing of an activated ability. The check that it can be paid
/// (602.2a, and so the offer) and the total locked in at 601.2f both read it.
/// </summary>
internal static class ActivationTotal
{
    public static TotalCost Of(
        Activatable what, IReadOnlyList<ICost> costs, Player activator, IReadOnlyList<IReadOnlyList<object>> targets) =>
        TotalCost.Of(costs, activator, ManaSpendContext.ForAbilityCost(what.Source as ICard), "this ability", targets)
            .ReduceGeneric(what.GenericDiscount(activator));

    public static bool IsPayable(
        TotalCost total, IReadOnlyList<ICost> costs, PaymentContext payer, ManaAvailability mana, ICard? source) =>
        mana.CanProceed(Affordability(total, costs, payer, mana, source));

    public static ManaAffordability Affordability(
        TotalCost total, IReadOnlyList<ICost> costs, PaymentContext payer, ManaAvailability mana, ICard? source) =>
        Majik.Core.Payments.Payment.Availability(
            total, payer with { Exclude = TotalCost.SourceSpentBy(costs, source) }, mana, source);

    /// <summary>Whether the total with a target as the first one chosen can be
    /// paid; null when no cost reads the targets.</summary>
    public static Func<object, bool>? PayableTargets(ActivationProposal proposal, ManaAvailability mana)
    {
        if (!ReadsTargets(proposal.Costs)) return null;
        var source = proposal.What.Source as ICard;
        return target => IsPayable(
            Of(proposal.What, proposal.Costs, proposal.Activator, [[target]]), proposal.Costs, proposal.Payer, mana, source);
    }

    internal static IReadOnlyList<TargetXOptions.Range>? TargetValues(ActivationProposal proposal, GameContext game)
    {
        var what = proposal.What;
        if (!VariableXCostExpansion.HasVariableX(what.Costs)
            || what.TargetRequests is not [var request] || request.XComparison is null && !ComparisonCastX.CountsX(request)) return null;
        return TargetXOptions.ForSlot(request, game, new TargetChooser(proposal.Activator, what.Source), what.MinimumX);
    }

    internal static System.Collections.Immutable.ImmutableArray<TargetXOptions.Range> PayableValues(
        ActivationProposal proposal, GameContext game, ManaAvailability mana, IReadOnlyList<TargetXOptions.Range> ranges)
    {
        var maximum = proposal.What.Costs.OfType<LoyaltyCost>().FirstOrDefault(c => c.Variable)?.MaximumX
            ?? int.MaxValue / Math.Max(1, proposal.What.Costs.OfType<ManaCostCost>().Sum(cost => cost.Cost.XSymbols) + 1);
        var result = System.Collections.Immutable.ImmutableArray.CreateBuilder<TargetXOptions.Range>();
        foreach (var range in ranges)
            if (range.Min <= maximum && TargetXOptions.PayablePrefix(range with { Max = Math.Min(range.Max, maximum) },
                x => mana.CanProceed(AffordabilityAtX(proposal, game, mana, x, checkTargets: false))) is { } payable)
                result.Add(payable);
        return result.ToImmutable();
    }

    public static ManaAffordability AffordabilityAtX(ActivationProposal proposal, GameContext game, ManaAvailability mana, int x)
        => AffordabilityAtX(proposal, game, mana, x, checkTargets: true);

    internal static ManaAffordability AffordabilityAtX(
        ActivationProposal proposal, GameContext game, ManaAvailability mana, int x, bool checkTargets)
    {
        var what = proposal.What;
        if (x < what.MinimumX || checkTargets
            && !TargetFeasibility.HasLegalTargets(what.TargetRequests, game, what.Source, announcedX: x))
            return ManaAffordability.Impossible;

        var costs = VariableXCostExpansion.Expand(what.Costs, x);
        var source = what.Source as ICard;
        var stopped = false;
        foreach (var total in Possible(what, proposal.Activator, game, costs, x))
        {
            var result = Affordability(total, costs, proposal.Payer, mana, source);
            if (result == ManaAffordability.Payable) return result;
            stopped |= result == ManaAffordability.Stopped;
        }
        return stopped ? ManaAffordability.Stopped : ManaAffordability.Impossible;
    }

    public static int? SuggestedX(ActivationProposal proposal, GameContext game, ManaAvailability mana)
    {
        if (TargetValues(proposal, game) is { } values)
            return PayableValues(proposal, game, mana, values).Select(value => (int?)value.Max).LastOrDefault();

        return AffordableXCeiling(proposal, game, mana, checkTargets: true);
    }

    // An offer whose price is independent of its targets can find its mana ceiling before it scans the target zone.
    internal static int? AffordableXCeiling(
        ActivationProposal proposal, GameContext game, ManaAvailability mana, bool checkTargets)
    {
        var least = proposal.What.MinimumX;
        var most = proposal.What.Costs.OfType<LoyaltyCost>().FirstOrDefault(c => c.Variable)?.MaximumX ?? mana.Potential;
        if (most < least || AffordabilityAtX(proposal, game, mana, least, checkTargets) != ManaAffordability.Payable) return null;
        while (least < most)
        {
            var probe = least + (int)(((long)most - least + 1) / 2);
            var result = AffordabilityAtX(proposal, game, mana, probe, checkTargets);
            if (result == ManaAffordability.Stopped) break;
            if (result == ManaAffordability.Payable) least = probe;
            else most = probe - 1;
        }
        return least;
    }

    private static bool ReadsTargets(IReadOnlyList<ICost> costs) =>
        costs.OfType<ManaCostCost>().Any(c => c.ReadsTargets);

    /// <summary>The totals the legal choices of targets give, before one is
    /// made (CR 601.2c). One total when no cost reads the targets, or there is
    /// no target to try. A cost that does is read per target of the first
    /// request; no ability's cost reads more than that.</summary>
    public static IEnumerable<TotalCost> Possible(Activatable what, Player activator, GameContext game,
        IReadOnlyList<ICost>? costs = null, int? x = null)
    {
        costs ??= what.Costs;
        IReadOnlyList<object> legal =
            what.TargetRequests is [var first, ..] && ReadsTargets(costs)
                ? TargetEvaluator.Candidates(first.Spec, game, new TargetChooser(activator, what.Source, X: x))
                : [];
        return legal.Count == 0
            ? [Of(what, costs, activator, [])]
            : legal.Select(target => Of(what, costs, activator, [[target]]));
    }
}

/// <summary>
/// CR 602.2a — the player announces the activation. Whether they may begin to
/// (CR 602.5), and whether the cost can be paid at all (CR 602.2b), is asked
/// first, before any choice: for a cost that depends on the targets, whether
/// some legal choice of them makes it payable. A choice that does not is
/// reversed (CR 734.1).
/// </summary>
internal sealed class ProposeTheAbility : IActivationStage
{
    public string Rule => "602.2a";

    public Task<ActivationProposal> RunAsync(ActivationProposal proposal, ActivationStageContext context, CancellationToken ct)
    {
        if (WhyNotBegin(proposal, context.Game, new ManaAvailability(proposal.Payer)) is { } refused)
            throw new InvalidOperationException(refused.Message);

        proposal.What.KeepChoices(context.Journal);
        return Task.FromResult(Begun(proposal));
    }

    public DryStep<ActivationProposal> DryRun(ActivationProposal proposal, ActivationDryContext context) =>
        WhyNotBegin(proposal, context.Game, context.Mana) is { } refused
            ? new DryStep<ActivationProposal>(proposal, refused.Brief)
            : Begun(proposal);

    private static ActivationProposal Begun(ActivationProposal proposal) => proposal with
    {
        SourceObject = (proposal.What.Source as Card)?.Ref,
        Costs = proposal.What.Costs,
    };

    private static ActivationRefusal? WhyNotBegin(ActivationProposal proposal, GameContext game, ManaAvailability mana)
    {
        var (what, activator) = (proposal.What, proposal.Activator);
        if (what.WhyNot(activator, game) is { } why) return why;

        // The mana may come from the pool or untapped sources, one auto-pay
        // does not use among them, read under the ability's spend context
        // (CR 106.6).
        var source = what.Source as ICard;
        var targetValues = VariableXCostExpansion.HasVariableX(what.Costs) ? ActivationTotal.TargetValues(proposal, game) : null;
        if (targetValues is not null || what.MinimumX > 0)
        {
            var candidates = targetValues?.Select(range => range.Min) ?? [what.MinimumX];
            var interrupted = false;
            foreach (var x in candidates)
            {
                var result = ActivationTotal.AffordabilityAtX(proposal, game, mana, x);
                if (mana.CanProceed(result)) return null;
                interrupted |= result == ManaAffordability.Stopped;
            }
            return interrupted ? SearchStopped()
                : new("No legal payable X", $"Cannot activate {what.SourceName}: no value of X has legal targets and a payable cost.");
        }
        TotalCost? cheapest = null;
        var stopped = false;
        foreach (var priced in ActivationTotal.Possible(what, activator, game))
        {
            var result = ActivationTotal.Affordability(priced, what.Costs, proposal.Payer, mana, source);
            if (mana.CanProceed(result)) return null;
            stopped |= result == ManaAffordability.Stopped;
            if (cheapest is null || priced.Mana.CheapestTotal < cheapest.Mana.CheapestTotal) cheapest = priced;
        }
        if (stopped) return SearchStopped();
        var total = cheapest!;

        // CR 302.6 — a {T} cost: the source is tapped, or a creature with summoning sickness.
        var brief = what.Costs.Any(c => c is AdditionalCost { CostType: AdditionalCostType.Tap } tap && !tap.CanPay(activator))
            ? source is Permanent { IsTapped: true } ? "Tapped" : "Summoning sick"
            : total.Parts.All(part => part.CanPay(activator)) ? "Not enough mana" : "Can't pay the cost";
        return new(brief, $"Cannot activate {what.SourceName}: " +
            (total.ManaToPay.TotalValue == 0
                ? "its cost cannot be paid now (CR 602.2b)."
                : $"its cost {total.ManaToPay.ToBraceString()} cannot be paid with the mana available (CR 602.2b, 107.4e)."));

        ActivationRefusal SearchStopped() =>
            new("Mana search stopped", $"The automatic payment search for {what.SourceName} reached its limit.");
    }
}

/// <summary>CR 601.2b — the value of X in the activation cost (CR 107.3).</summary>
internal sealed class AnnounceActivationChoices : IActivationStage, IAnnouncesProposal
{
    public string Rule => "601.2b";

    public async Task<ActivationProposal> RunAsync(ActivationProposal proposal, ActivationStageContext context, CancellationToken ct)
    {
        if (!VariableXCostExpansion.HasVariableX(proposal.Costs) || proposal.What.Source is not ICard source)
            return proposal;
        var game = context.Game;
        var mana = new ManaAvailability(proposal.Payer);
        var number = new ChooseNumber(proposal.Activator, new DecisionContext(DecisionReason.X)
        {
            View = game.WithSuggestedX(() => ActivationTotal.SuggestedX(proposal, game, mana)),
            Source = source,
        });
        if (ActivationTotal.TargetValues(proposal, game) is { } values)
        {
            var payable = ActivationTotal.PayableValues(proposal, game, mana, values);
            number = TargetXOptions.Bound(number, payable);
            if (AssistPolicy.IsBot(context.Agent) && proposal.What.TargetRequests is [var request] && ComparisonCastX.CountsX(request))
            {
                var chooser = new TargetChooser(proposal.Activator, source);
                var effect = TargetEffect.OfSlot(request.Effect, 0) ?? TargetEffect.Unknown;
                var worthwhile = TargetXOptions.ForSlot(request, game, chooser,
                    use: target => AimedByXPolicy.Worthwhile(target, request, effect, request.Effect, game));
                var ceiling = worthwhile.Count > 0 ? worthwhile[^1].Max : 0;
                number = number with { Suggested = payable.Where(range => range.Min <= ceiling)
                    .Select(range => (int?)Math.Min(range.Max, ceiling)).LastOrDefault() ?? number.Min };
            }
        }
        var x = await AgentDecisions.Of(context.Agent).Ask(number, ct).ConfigureAwait(false);
        if (x < proposal.What.MinimumX)
            throw new InvalidOperationException($"Cannot activate {proposal.What.SourceName}: X must be at least {proposal.What.MinimumX}.");
        return proposal with { Costs = VariableXCostExpansion.Expand(proposal.Costs, x), X = x };
    }

    /// <summary>The dry run: X may be 0, which 602.2a's check priced.</summary>
    public DryStep<ActivationProposal> DryRun(ActivationProposal proposal, ActivationDryContext context) => proposal;
}

/// <summary>CR 601.2c — the targets, through the pipeline a spell's go through:
/// the legal pool for every seat, each choice checked against it, and an
/// activation without its required targets refused. For a cost that depends on
/// the target, the pool is the targets whose total can be paid, as a cast's is
/// (<see cref="Casting.TargetPricedCost"/>), so an offered activation can be
/// completed.</summary>
internal sealed class ChooseActivationTargets : IActivationStage
{
    public string Rule => "601.2c";

    public Task<ActivationProposal> RunAsync(ActivationProposal proposal, ActivationStageContext context, CancellationToken ct) =>
        AnnounceAsync(proposal, context, ct);

    internal static async Task<ActivationProposal> AnnounceAsync(
        ActivationProposal proposal, ActivationStageContext context, CancellationToken ct, bool divide = false)
    {
        var pricing = new ManaAvailability(proposal.Payer);
        var earlier = divide ? proposal.Targets.ToArray() : null;
        var announced = await TargetCollection.AnnounceAsync(
            proposal.What.TargetRequests, card: null, context.Game, context.Agent, proposal.Activator, ct,
            action: "activate", source: proposal.What.Source, x: proposal.X ?? 0,
            payable: ActivationTotal.PayableTargets(proposal, pricing),
            division: divide ? proposal.What.DamageDivision : null, pricing: pricing,
            prior: divide ? proposal.Targets : null, ceilings: proposal.TargetCeilings).ConfigureAwait(false);
        proposal.What.Chose(announced.Targets);
        if (announced.Division is { } division) proposal.What.Divided(division);
        var chosen = earlier is not null && earlier.SequenceEqual(announced.Targets, ReferenceEqualityComparer.Instance)
            ? proposal.Targeting
            : Stack.OntoTheStack.CaptureTargets(proposal.Activator, spell: null, announced.Targets);
        return proposal with
        {
            Targets = announced.Targets, Division = announced.Division, Targeting = chosen, TargetCeilings = announced.Ceilings,
        };
    }

    public DryStep<ActivationProposal> DryRun(ActivationProposal proposal, ActivationDryContext context) =>
        (ActivationTotal.TargetValues(proposal, context.Game) is not null
            || TargetFeasibility.HasLegalTargets(proposal.What.TargetRequests, context.Game, proposal.What.Source))
            ? proposal
            : new DryStep<ActivationProposal>(proposal, "No legal targets");
}

/// <summary>CR 601.2d — the division of damage among the targets.</summary>
internal sealed class DivideActivationAmongTargets : IActivationStage
{
    public string Rule => "601.2d";

    public async Task<ActivationProposal> RunAsync(ActivationProposal proposal, ActivationStageContext context, CancellationToken ct)
    {
        if (proposal.What.DamageDivision is not { } spec || proposal.What.Source is not ICard source) return proposal;
        if (proposal.Activator.Game is { Players.Count: > 2 })
            return await ChooseActivationTargets.AnnounceAsync(proposal, context, ct, divide: true).ConfigureAwait(false);
        var slot = spec.TargetSlotIndex;
        var among = slot >= 0 && slot < proposal.Targets.Count ? proposal.Targets[slot] : Array.Empty<object>();
        var division = await DamageDivisionDefaults
            .PromptAsync(context.Agent, context.Game, source, spec.TotalFor(proposal.Activator), among, ct).ConfigureAwait(false);
        if (division is not null) proposal.What.Divided(division);
        return proposal with { Division = division };
    }

    /// <summary>The dry run: any targets can be given a share.</summary>
    public DryStep<ActivationProposal> DryRun(ActivationProposal proposal, ActivationDryContext context) => proposal;
}

/// <summary>CR 601.2e — the game checks that the proposed ability can legally
/// be activated.</summary>
internal sealed class CheckActivationLegality : IActivationStage
{
    public string Rule => "601.2e";

    public Task<ActivationProposal> RunAsync(ActivationProposal proposal, ActivationStageContext context, CancellationToken ct) =>
        proposal.What.WhyNot(proposal.Activator, context.Game) is { } why
            ? throw new InvalidOperationException(why.Message)
            : Task.FromResult(proposal);

    /// <summary>The dry run: nothing has been chosen that changes what 602.2a
    /// asked.</summary>
    public DryStep<ActivationProposal> DryRun(ActivationProposal proposal, ActivationDryContext context) => proposal;
}

/// <summary>CR 601.2f — the total cost, locked in: the one type a spell's total
/// is (<see cref="TotalCost"/>).</summary>
internal sealed class DetermineActivationCost : IActivationStage
{
    public string Rule => "601.2f";

    public Task<ActivationProposal> RunAsync(ActivationProposal proposal, ActivationStageContext context, CancellationToken ct)
    {
        return Task.FromResult(proposal with
        {
            ToPay = ActivationTotal.Of(proposal.What, proposal.Costs, proposal.Activator, proposal.Targets),
        });
    }

    /// <summary>The dry run: 602.2a priced every total the legal targets give.</summary>
    public DryStep<ActivationProposal> DryRun(ActivationProposal proposal, ActivationDryContext context) => proposal;
}

/// <summary>
/// CR 601.2g for an ability (<see cref="ManaAbilitiesStage{TProposal,TContext}"/>):
/// what is asked before the mana abilities are activated is which permanents
/// and cards the other costs take, and how the mana is paid.
/// </summary>
internal sealed class ActivationManaAbilities : ManaAbilitiesStage<ActivationProposal, ActivationStageContext>, IActivationStage
{
    protected override ActivationProposal Activated(ActivationProposal proposal, ProducedMana mana) =>
        proposal with { Mana = mana };

    /// <summary>The dry run: 602.2a showed the mana can be made.</summary>
    public DryStep<ActivationProposal> DryRun(ActivationProposal proposal, ActivationDryContext context) => proposal;

    protected override void Recheck(ActivationProposal proposal, ActivationStageContext context)
    {
        // CR 601.6 and 602.2b — the permission to begin was checked as the
        // activation began. Only the locked costs must still be payable.
        if (ActivationTotal.Affordability(proposal.ToPay!, proposal.Costs, proposal.Payer,
                new ManaAvailability(proposal.Payer), proposal.What.Source as ICard) == ManaAffordability.Impossible)
            throw new InvalidOperationException("The locked activation cost cannot be paid (CR 601.2g).");
    }

    protected override async Task<PaymentChoice<ActivationProposal>> ChooseHowToPayAsync(
        ActivationProposal proposal, ActivationStageContext context, CancellationToken ct)
    {
        var source = proposal.What.Source as ICard;
        var decisions = Majik.Core.Decisions.AgentDecisions.Of(context.Agent);
        var paying = proposal.Payer with { Exclude = TotalCost.SourceSpentBy(proposal.Costs, source), Decisions = decisions };
        var cost = proposal.ToPay!;

        var plan = await Majik.Core.Payments.Payment.ChooseAsync(
                cost, paying, source, decisions, context.Game, ct).ConfigureAwait(false)
            ?? throw new CastCancelledException();
        return new(proposal with { Context = paying, Plan = plan, ToPay = cost }, cost);
    }
}
