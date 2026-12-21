using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

internal sealed class GroupedDamageHandEntryPartition : TriggeredLinePartition
{
    internal const string Name = "grouped-damage-hand-entry";
    internal const string Instruction =
        "you may put a permanent card with mana value less than or equal to that damage from your hand onto the battlefield";

    internal override string Id => Name;

    internal override bool Owns(TriggeredAbilityDef frame) =>
        frame.When is TriggerDef.YourCreatureSubtypeGroupHitsAPlayer { To: TriggerPlayer.APlayer }
        || frame.Effect is EffectDef.MayPutFromHand { MaximumManaValue: QuantityDef.TriggeringCombatDamage };

    internal override bool Accepts(TriggeredAbilityDef frame) => Matches(frame);

    internal static bool Matches(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.YourCreatureSubtypeGroupHitsAPlayer { To: TriggerPlayer.APlayer },
        Effect: EffectDef.MayPutFromHand { What: CostSpellFilter.PermanentCard, MaximumManaValue: QuantityDef.TriggeringCombatDamage },
        Targets.Count: 0, Word: null, Optional: false, If: null,
        FunctionsIn: ZoneType.Battlefield, RequiredAnchor: null,
    };
}
