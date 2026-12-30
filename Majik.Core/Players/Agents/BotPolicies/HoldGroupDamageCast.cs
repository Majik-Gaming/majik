using Majik.Core.Cards;
using Majik.Core.Definitions;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldGroupDamageCast() : CastHold(93, 93)
{
    internal override bool Holds(ref CastHoldQuestion cast)
    {
        if (GroupDamageWorth.ShapeOf(cast.Definition?.Effect) is { } damage)
            return GroupDamageWorth.ForCast(damage, cast.Game, cast.Card) <= 0;

        if (cast.Card is not Permanent { Definition: { } definition } entrant) return false;
        foreach (var ability in (definition.AnnouncedFace(entrant) ?? definition.Faces[0]).Abilities)
            if (ability is TriggeredAbilityDef { When: TriggerDef.EntersSelf, If: null, Optional: false } trigger
                && GroupDamageWorth.ShapeOf(trigger.Effect) is { } sweep
                && GroupDamageWorth.ForCast(sweep, cast.Game, entrant, enters: true) < 0) return true;
        return false;
    }
}
