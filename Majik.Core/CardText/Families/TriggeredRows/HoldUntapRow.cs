using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>"... doesn't untap during its controller's next untap step", with or without "tap it" first (CR 502.3, 701.26a):
/// of one target slot, of the source, or of the permanent the event is about.</summary>
internal sealed class HoldUntapRow : TriggerInstructionRow
{
    internal override string Id => "hold-untap";

    internal override bool Records(EffectDef effect) => effect is EffectDef.DoesNotUntapNextStep;

    internal override bool Matches(EffectDef effect) => effect is EffectDef.DoesNotUntapNextStep
    {
        Who: Affected.ThisObject or Affected.TriggeringPermanent or Affected.Target { Slot: 0, JoinedSource: null },
    };

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        ((EffectDef.DoesNotUntapNextStep)effect).Who is Affected.Target target
            ? targets is [var slot] && (slot == TargetSpec.LandThatPlayerControls
                || Several(targets, ZoneType.Battlefield) && target.Distributive == slot.Max > 1 && TapWords.Proved(slot))
            : targets.Count == 0;

    internal override TriggerOffer Needs(EffectDef effect)
    {
        var who = ((EffectDef.DoesNotUntapNextStep)effect).Who;
        if (who is Affected.ThisObject) return Changes(who);
        return who is Affected.TriggeringPermanent ? TriggerOffer.Object : TriggerOffer.None;
    }

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase.HasNamedPlayer && phrase.Text.StartsWith("tap target land that player controls. ", StringComparison.Ordinal)
            ? session.Read<EffectDef.DoesNotUntapNextStep>(NodeKind.Effect, phrase) : null;

    internal override bool Joins(EffectDef effect) => false;
}
