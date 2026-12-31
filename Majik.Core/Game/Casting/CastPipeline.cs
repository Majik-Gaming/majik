using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Game.Proposals;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Stack;
using Majik.Core.Zones;

namespace Majik.Core.Game.Casting;

/// <summary>What a cast stage works with: the shared
/// <see cref="StageContext"/>, the zones a card moves through and the id the
/// spell is shown under.</summary>
/// <param name="NextId">The id the spell being cast is shown under and keeps once pushed.</param>
internal sealed record CastStageContext(
    Majik.Core.Stack.Stack Stack,
    ZoneService Zones,
    IEventBus Events,
    GameContext Game,
    IPlayerAgent Agent,
    ProposalJournal Journal,
    CastCheckpoint Checkpoint,
    Func<Guid> NextId) : StageContext(Stack, Events, Game, Agent, Journal);

/// <summary>One lettered step of CR 601.2.</summary>
internal interface ICastStage : IStage<CastProposal, CastStageContext>, IDryStage<CastProposal, CastDryContext>;

/// <summary>
/// CR 601.2 — casting a spell is these steps, in this order. A step that cannot
/// be completed reverses the whole proposal from the journal (CR 734.1). The
/// same steps run dry say whether a cast is offered (<see cref="DryRun"/>).
/// </summary>
internal static class CastPipeline
{
    public static IReadOnlyList<ICastStage> Stages { get; } =
    [
        new ProposeTheSpell(),        // 601.2a
        new AnnounceChoices(),        // 601.2b
        new ChooseTargets(),          // 601.2c
        new DivideAmongTargets(),     // 601.2d
        new CheckLegality(),          // 601.2e
        new DetermineTotalCost(),     // 601.2f
        new ActivateManaAbilities(),  // 601.2g
        new PayCosts(),               // 601.2h
        new BecomeCast(),             // 601.2i
    ];

    /// <summary>CR 601.2 — why this cast cannot be completed now, or null:
    /// every step's dry run, in order.</summary>
    public static string? DryRun(CastProposal proposal, CastDryContext context) =>
        Inspect(proposal, context).Refused;

    /// <summary>Keep the announced costs of a legal cast for the priority offer (CR 601.2b).</summary>
    public static DryStep<CastProposal> Inspect(CastProposal proposal, CastDryContext context,
        Rules.PermittedCast? forecastPermission = null)
    {
        // An "A or B" cost still holds the answer of an earlier cast; this one
        // has not been asked yet.
        using var unchosen = UnchosenCostOptions.Of(
            proposal.Definition.AdditionalCostsOrEmpty.Concat(proposal.Offered));
        var fromLibrary = proposal.Card.Zone == ZoneType.Library;
        if (!fromLibrary && forecastPermission is null) return ProposalPipeline.DryRun(Stages, proposal, context);

        var proposed = ((ProposeTheSpell)Stages[0]).DryRun(proposal, context, forecastPermission);
        if (proposed.Refused is not null) return proposed;
        if (!fromLibrary) return ProposalPipeline.DryRun(Stages, proposed.Proposal, context, firstStage: 1);
        if (proposal.Card is not Card { HeldBy: Zone { Type: ZoneType.Library } library })
            return new(proposal, "The proposed spell is no longer in its library (CR 601.2a).");
        using var projected = library.ReadWithout(proposal.Card);
        return ProposalPipeline.DryRun(Stages, proposed.Proposal,
            context with { Mana = context.Mana.ReadAgain() }, firstStage: 1);
    }

    public static async Task<Spells.Spell> RunAsync(CastProposal proposal, CastStageContext context, CancellationToken ct)
    {
        var card = proposal.Card;
        var privateLook = CastInProgress.IsPrivateLibraryProposal(card);
        try
        {
            proposal = await ProposalPipeline.RunAsync(
                Stages, proposal, context,
                // Once the spell is on the stack it has been cast.
                happened: () => context.Stack.GetAll().OfType<Spells.Spell>().Any(s => ReferenceEquals(s.Card, card)),
                reversed: (refused, rule, ex, kept) =>
                {
                    // A refusal at 601.3 can precede the journal's first entry.
                    context.Checkpoint.ReverseStandIn();
                    // CR 401.2, 701.20e. A reversed attempt leaves a privately looked-at card hidden.
                    if (!privateLook)
                        context.Events.Publish(new Domain.DomainEvents.CastReversedEvent(card, refused.Caster, rule, ex.Message, kept));
                },
                ct);
        }
        finally
        {
            // Pushed (the Spell is in GetAll now) or abandoned: either way the
            // in-progress entry is gone.
            context.Stack.EndCast(card);
            if (card is Card { PendingCastTargets: not null } abandoned) abandoned.ClearPendingCastTargets();
        }
        return proposal.Spell!;
    }

    internal sealed class UnchosenCostOptions : IDisposable
    {
        private readonly List<(IChooseCostOption Cost, int? Chosen)> _held = new();

        public static UnchosenCostOptions? Of(IEnumerable<IAdditionalCost> costs)
        {
            UnchosenCostOptions? held = null;
            foreach (var cost in costs.OfType<IChooseCostOption>())
            {
                Remember(cost);
                cost.ChooseOption(null);
            }
            return held;

            void Remember(IChooseCostOption cost)
            {
                if (cost.ChosenOption is int chosen)
                {
                    held ??= new UnchosenCostOptions();
                    held._held.Add((cost, chosen));
                }
                if (cost is OneOfAdditionalCost branches)
                    foreach (var nested in branches.Options.OfType<IChooseCostOption>()) Remember(nested);
            }
        }

        public void Dispose()
        {
            foreach (var (cost, chosen) in _held) cost.ChooseOption(chosen);
        }
    }
}
