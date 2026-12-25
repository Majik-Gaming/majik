using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>CR 603.6a, 701.44. The entering permanent explores once or repeatedly.</summary>
internal static class ExploreEtb
{
    private static readonly TriggeredAbilityDef Once = new(new TriggerDef.EntersSelf(), new EffectDef.ExploreSelf(1));

    public static TriggeredAbility Attach(
        Permanent card, Player owner, TriggerManager? triggers, int exploreCount = 1)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(owner);
        if (exploreCount < 1) throw new ArgumentOutOfRangeException(nameof(exploreCount));

        var frame = exploreCount == 1 ? Once
            : new TriggeredAbilityDef(new TriggerDef.EntersSelf(), new EffectDef.ExploreSelf(exploreCount));
        var etbTrigger = frame.Build(card, owner);
        card.AddAbility(etbTrigger);
        triggers?.RegisterTriggeredAbility(etbTrigger);

        return etbTrigger;
    }
}
