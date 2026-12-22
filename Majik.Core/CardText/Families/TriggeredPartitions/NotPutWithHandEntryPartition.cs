using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever another permanent you control enters, if it wasn't put onto the battlefield with this ability, you may
/// put a permanent card with equal or lesser mana value from your hand onto the battlefield."</summary>
internal sealed class NotPutWithHandEntryPartition : TriggeredLinePartition
{
    internal const string Name = "not-put-with-hand-entry";
    internal const string Instruction =
        "if it wasn't put onto the battlefield with this ability, you may put a permanent card with equal or lesser mana "
        + "value from your hand onto the battlefield";

    internal override string Id => Name;

    internal override bool Owns(TriggeredAbilityDef frame) =>
        frame.When is TriggerDef.ObjectEnters { NotPutWithThisAbility: true }
        || frame.Effect is EffectDef.MayPutFromHand { StampsEntry: true }
        || frame.Effect is EffectDef.MayPutFromHand { MaximumManaValue: QuantityDef.TriggeringPermanentManaValue };

    internal override bool Accepts(TriggeredAbilityDef frame) => Matches(frame);

    /// <summary>The line's frame for the trigger read before its comma, or null when that trigger is another one.</summary>
    internal static TriggeredAbilityDef? FrameOf(TriggerDef trigger)
    {
        if (trigger is not TriggerDef.ObjectEnters enters) return null;
        var frame = new TriggeredAbilityDef(enters with { NotPutWithThisAbility = true },
            new EffectDef.MayPutFromHand(new CostSpellFilter.PermanentCard(), new QuantityDef.TriggeringPermanentManaValue())
            {
                StampsEntry = true,
            });
        return Matches(frame) ? frame : null;
    }

    internal static bool Matches(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.ObjectEnters
        {
            Whose: TriggerPlayer.You, Another: true, OrSelf: false, OneOrMore: false, PrintedReference: null, Under: false,
            SaysWhen: false, NotPutWithThisAbility: true,
        } entry,
        Effect: EffectDef.MayPutFromHand
        {
            What: CostSpellFilter.PermanentCard, MaximumManaValue: QuantityDef.TriggeringPermanentManaValue, StampsEntry: true,
        },
        Targets.Count: 0, Word: null, Optional: false, If: null,
        FunctionsIn: ZoneType.Battlefield, RequiredAnchor: null,
    } && entry.What.Equals(ObjectFilter.Any);
}
