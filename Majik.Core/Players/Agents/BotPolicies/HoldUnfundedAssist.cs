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
        var game = cast.Game;
        var extra = (cast.Additional ?? []).Concat(definition.AdditionalCostsOrEmpty).Distinct().ToArray();
        var total = TotalCost.ForCast(cast.Card, player, game.AllPlayers, cast.Alternative, extra, activePlayer: game.ActivePlayer);
        if (total.Mana.HasX && definition.XInManaCost)
        {
            SharedPaymentX.TryLargest(cast.Card, player, game, definition, cast.Alternative, extra,
                out var largest, forBot: true);
            return largest is null;
        }
        var proposal = new CastProposal { Caster = player, Card = cast.Card, Definition = definition, Alternative = cast.Alternative };
        var context = new CastDryContext(game, new ManaAvailability(PaymentContext.For(player), BotManaPolicy.MayTapOrSpend), null);
        return !ActivateManaAbilities.CanPay(proposal, context, total,
            useHelper: helper => AssistPolicy.CanCountOn(helper, proposal, game));
    }
}
