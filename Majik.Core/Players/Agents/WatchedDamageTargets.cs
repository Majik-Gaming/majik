using Majik.Core.Cards;
using Majik.Core.Definitions;

namespace Majik.Core.Players.Agents;

internal static class WatchedDamageTargets
{
    internal static bool HarmsHost(ICard card)
    {
        if (card is not Card { Definition.Faces: [var face, ..] }) return false;
        foreach (var ability in face.Abilities)
            if (ability is TriggeredAbilityDef { When: TriggerDef.WatchedDamage { NamedPermanent.Host: not null }, Effect:
                EffectDef.Destroy { Who: Affected.TriggeringPermanent }
                or EffectDef.DealDamage { Recipient: Affected.TriggeringPermanent or Affected.TriggeringPermanentController }
                or EffectDef.LoseLife { Who: LifeLosers.ItsController or LifeLosers.ThatCreaturesController } })
                return true;
        return false;
    }
}
