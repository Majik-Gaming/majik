using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;

namespace Majik.Core.Players.Agents;

internal static class DepartureWatchValue
{
    internal static double Of(TriggerDef.ObjectLeaves departure, EffectDef effect, Permanent leaving, Player you, Player watcher)
    {
        if (effect is EffectDef.ReturnFromGraveyard
            { Who: Affected.ArrivedAfterDeparture, To: ReturnTo.Battlefield entry }
            && !leaving.IsToken && leaving.Owner is { HasLost: false } owner && !leaving.IsFaceDown)
            return (entry.UnderOwnersControl ? owner : watcher) == you ? 2 + leaving.GetEffectiveManaValue()
                : -2 - leaving.GetEffectiveManaValue();
        if (effect is EffectDef.DealDamage { Recipient: Affected.TriggeringPermanentController, Amount: var damage })
            return -Amount(damage, leaving);
        if (effect is EffectDef.LoseLife { Who: var loser, Amount: var loss }
            && (loser is LifeLosers.ItsController or LifeLosers.ThatCreaturesController
                || loser is LifeLosers.ThatPlayer && departure.NamesPlayer
                    && (departure.GraveyardOf != TriggerPlayer.APlayer || leaving.Owner == you)))
            return -Amount(loss, leaving);
        return 0;
    }

    private static int Amount(QuantityDef quantity, Permanent leaving) => quantity switch
    {
        QuantityDef.Fixed fixedAmount => fixedAmount.Value,
        QuantityDef.TriggeringCreaturePower => Math.Max(0, leaving.GetEffectivePower()),
        QuantityDef.TriggeringCreatureToughness => Math.Max(0, leaving.GetEffectiveToughness()),
        _ => 0,
    };
}
