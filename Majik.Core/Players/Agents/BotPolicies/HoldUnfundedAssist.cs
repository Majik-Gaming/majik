using Majik.Core.CardData;
using Majik.Core.Game.Casting;
using Majik.Core.Payments;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>CR 702.132a: a player can ask for voluntary help, but a bot
/// does not repeatedly attempt a cast that only its opponents can fund.</summary>
internal sealed class HoldUnfundedAssist() : CastHold(88, 36)
{
    internal override bool Holds(ref CastHoldQuestion cast)
    {
        var player = cast.Self;
        // A creature with no spell definition of its own is a plain permanent spell (CR 608.3).
        if (!Assist.Has(cast.Card) || CastDefinitions.OrPermanent(cast.Card, cast.Definition) is not { } definition) return false;
        var extra = (cast.Additional ?? []).Concat(definition.AdditionalCostsOrEmpty).Distinct().ToArray();
        var proposal = new CastProposal { Caster = player, Card = cast.Card, Definition = definition, Alternative = cast.Alternative };
        var total = TotalCost.ForCast(cast.Card, player, cast.Game.AllPlayers, cast.Alternative, extra, activePlayer: cast.Game.ActivePlayer);
        var context = new CastDryContext(cast.Game, new ManaAvailability(PaymentContext.For(player)), null);
        return !ActivateManaAbilities.CanPay(proposal, context, total,
            useHelper: helper => !ContextOpponents.AreOpposed(player, helper));
    }
}
