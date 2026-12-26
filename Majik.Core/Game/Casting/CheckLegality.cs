using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

using Majik.Core.Game.Proposals;

namespace Majik.Core.Game.Casting;

/// <summary>
/// CR 601.2e — "The game checks to see if the proposed spell can legally be
/// cast." A "can't cast" effect that reads the mana value judges the spell with
/// the X announced for it (Void Winnower, Sanctum Prelate).
/// </summary>
internal sealed class CheckLegality : ICastStage
{
    public string Rule => "601.2e";

    public DryStep<CastProposal> DryRun(CastProposal proposal, CastDryContext context) =>
        new(proposal, WhyCantCast(proposal));

    public Task<CastProposal> RunAsync(CastProposal proposal, CastStageContext context, CancellationToken ct)
    {
        context.Checkpoint.RequireOfferedExile();
        if (WhyCantCast(proposal) is { } why) throw new InvalidOperationException(why);
        return Task.FromResult(proposal);
    }

    internal static string? WhyCantCast(CastProposal proposal) =>
        proposal.GraveyardTerms?.AllowsAnnouncement(proposal.Card, proposal.Caster, proposal.X ?? 0) == false
            ? $"Cannot cast {proposal.Card.Name}: its graveyard permission does not allow this spell (CR 601.2e)."
            : Majik.Core.Rules.ActionValidator.WhyCantCast(
                proposal.Card, proposal.Caster, face: null, proposal.X ?? 0, proposal.Alternative);
}
