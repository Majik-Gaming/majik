using Majik.Core.Cards.Types;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

/// <summary>A mandatory turn change on the creature named by its own attack declaration (CR 508.3a, 611.2c).</summary>
internal static class AttackerPump
{
    private static readonly ObjectFilter Creature = ObjectFilter.Is(CardType.Creature);

    internal static bool Watches(TriggerDef trigger) => trigger is TriggerDef.ObjectAttacks
        { Host: null, Whose: TriggerPlayer.You, Goaded: false, Another: false, Against: TriggerDef.AttackedSide.Any } attack && attack.What == Creature;

    internal static EffectDef.ModifyPt? Of(TriggeredAbilityDef frame) =>
        Watches(frame.When) ? Projected(frame) : null;

    internal static EffectDef.ModifyPt? Projected(TriggeredAbilityDef frame) =>
        frame.When is TriggerDef.ObjectAttacks { Goaded: false, Against: TriggerDef.AttackedSide.Any } && frame is
        {
            Effect: EffectDef.ModifyPt
            {
                Who: Affected.TriggeringPermanent { PrintedReference: null },
                Power: QuantityDef.Fixed { Value: > 0 } or QuantityDef.OtherAttackingCreaturesSharingType,
                Toughness: QuantityDef.Fixed { Value: >= 0 },
                DurationFirst: false,
            } pump,
            Targets.Count: 0, Optional: false, If: null, Word: null, FunctionsIn: ZoneType.Battlefield,
            RequiredAnchor: null, EachModeOncePerTurn: false,
        } && pump.Duration == DurationDef.UntilEndOfTurn
            && (pump.Power is QuantityDef.Fixed || Watches(frame.When) && pump.Toughness.Printed == 0) ? pump : null;
}
