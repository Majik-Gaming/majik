using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>A turn change on the individual creature declared as an attacker (CR 508.3a, 400.7).
/// The count is an instruction of this event, proved on the current attack (CR 508.4, 608.2h).</summary>
internal sealed class AttackerPumpRow : TriggerOwnEventRow
{
    internal const string Name = "attacker-pump";
    private const string SharedPrefix = "it gets +1/+0 until end of turn for each ";

    internal override string Id => Name;

    internal override bool Reserves(TriggeredAbilityDef frame) => AttackerPump.Watches(frame.When)
        && frame.Effect is EffectDef.ModifyPt { Who: Affected.TriggeringPermanent { PrintedReference: null } };

    internal override bool Accepts(TriggeredAbilityDef frame) => AttackerPump.Of(frame) is not null;

    internal override TriggeredAbilityDef? Read(TriggeredWordsAfter words)
    {
        if (!AttackerPump.Watches(words.Trigger) || words.Word is not null || words.Condition is not null
            || !words.Effect.StartsWith("it gets +", StringComparison.Ordinal)) return null;
        var pump = words.Effect == SharedPrefix + QuantityDef.OtherAttackingCreaturesSharingType.Noun
            ? new EffectDef.ModifyPt(new Affected.TriggeringPermanent(), new QuantityDef.OtherAttackingCreaturesSharingType(),
                QuantityDef.Of(0), DurationDef.UntilEndOfTurn)
            : Grammar.Engine.Start(words.Phrase.Card).Read<EffectDef.ModifyPt>(NodeKind.Effect,
                new Phrase(words.Effect, words.Phrase.Card, Referent.TriggeringPermanent));
        if (pump is null) return null;
        var frame = new TriggeredAbilityDef(words.Trigger, pump);
        return Accepts(frame) ? frame : null;
    }

    internal override string? Render(TriggeredAbilityDef frame) =>
        AttackerPump.Of(frame)?.Power is QuantityDef.OtherAttackingCreaturesSharingType
            ? SharedPrefix + QuantityDef.OtherAttackingCreaturesSharingType.Noun : null;
}
