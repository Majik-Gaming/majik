using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever another permanent you control enters, if it wasn't put onto the battlefield with this ability, you may
/// put a permanent card with equal or lesser mana value from your hand onto the battlefield." The "if it wasn't" words
/// qualify the entry; the rest is <see cref="HandEntryEffectFamily"/>'s.</summary>
internal sealed class NotPutWithHandEntryRow : TriggerOwnEventRow
{
    internal const string Name = "not-put-with-hand-entry";
    private const string NotPutWithIt = "if it wasn't put onto the battlefield with this ability, ";

    internal override string Id => Name;

    internal override bool Reserves(TriggeredAbilityDef frame) =>
        frame.When is TriggerDef.ObjectEnters { NotPutWithThisAbility: true }
        || frame.Effect is EffectDef.MayPutFromHand { StampsEntry: true }
        || frame.Effect is EffectDef.MayPutFromHand { MaximumManaValue: QuantityDef.TriggeringPermanentManaValue };

    internal override bool Accepts(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.ObjectEnters
        {
            Whose: TriggerPlayer.You, Another: true, OrSelf: false, OneOrMore: false, PrintedReference: null, Under: false,
            SaysWhen: false, NotPutWithThisAbility: true,
        } entry,
        Effect: EffectDef.MayPutFromHand
        {
            What: CostSpellFilter.PermanentCard, MaximumManaValue: QuantityDef.TriggeringPermanentManaValue, StampsEntry: true,
            AdditionalCounters.Count: 0,
        },
        Targets.Count: 0, Word: null, Optional: false, If: null,
        FunctionsIn: ZoneType.Battlefield, RequiredAnchor: null,
    } && entry.What.Equals(ObjectFilter.Any);

    internal override bool ReadsItsOwnIf(string effect) => effect.StartsWith(NotPutWithIt, StringComparison.Ordinal);

    internal override TriggeredAbilityDef? Read(TriggeredWordsAfter words)
    {
        if (words.Word is not null || words.Condition is not null || words.Trigger is not TriggerDef.ObjectEnters enters
            || !ReadsItsOwnIf(words.Effect)
            || HandEntryEffectFamily.Read(words.Effect[NotPutWithIt.Length..]) is not { } put) return null;
        var frame = new TriggeredAbilityDef(enters with { NotPutWithThisAbility = true }, put);
        return Accepts(frame) ? frame : null;
    }

    internal override string? Render(TriggeredAbilityDef frame) =>
        Accepts(frame) ? NotPutWithIt + HandEntryEffectFamily.Words((EffectDef.MayPutFromHand)frame.Effect) : null;
}
