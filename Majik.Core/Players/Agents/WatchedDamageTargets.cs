using Majik.Core.Cards;
using Majik.Core.Definitions;

namespace Majik.Core.Players.Agents;

internal static class WatchedDamageTargets
{
    internal static bool HarmsHost(ICard card) =>
        card is Card { Definition.Faces: [var face, ..] } && face.Abilities.OfType<TriggeredAbilityDef>().Any(frame =>
            frame.When is TriggerDef.WatchedDamage damage && damage.NamedPermanent?.Host is not null
            && frame.Effect is EffectDef.Destroy { Who: Affected.TriggeringPermanent }
                or EffectDef.DealDamage { Recipient: Affected.TriggeringPermanent or Affected.TriggeringPermanentController }
                or EffectDef.LoseLife { Who: LifeLosers.ItsController or LifeLosers.ThatCreaturesController });
}
