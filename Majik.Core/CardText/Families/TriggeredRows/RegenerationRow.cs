using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>One regeneration shield on a battlefield object or each creature you control (CR 614.8, 701.19a).</summary>
internal sealed class RegenerationRow : TriggerInstructionRow
{
    private static readonly Selector ControlledCreatures =
        Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl);

    internal override string Id => "regenerate";
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.Regenerate),
        InstructionHost.Activation | InstructionHost.Spell | InstructionHost.Trigger, ["regenerate "]);

    internal override bool Records(EffectDef effect) => effect is EffectDef.Regenerate;

    internal override bool ReservesLegacyRecords => false;

    // This row has no legacy trigger route.
    internal override bool Matches(EffectDef effect) => false;

    internal override bool MatchesExposed(EffectDef effect) => effect is EffectDef.Regenerate { Who: var who }
        && (who is Affected.Target { Distributive: false, JoinedSource: null } or Affected.ThisObject or Affected.AttachedHost
            || who is Affected.Each { Distributive: true, SourceReference: null, ManaValue: null } each
                && each.Filter == ControlledCreatures);

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.Regenerate { Who: Affected.Target }
            ? One(targets, ZoneType.Battlefield) && targets[0] is
                { Min: 1, CountIsX: false, MaximumQuantity: null, EachOpponent: false }
            : targets.Count == 0;

    internal override bool AcceptsHost(InstructionHost host, IReadOnlyList<TargetSpec> targets) =>
        host != InstructionHost.Spell || targets.Count == 0 || targets[0].Description is "target creature" or "target permanent";

    internal override bool AcceptsHost(EffectDef effect, InstructionHost host, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.Regenerate { Who: Affected.AttachedHost } ? host == InstructionHost.Activation : AcceptsHost(host, targets);

    internal override int? TargetSlot(EffectDef effect) =>
        effect is EffectDef.Regenerate { Who: Affected.Target target } ? target.Slot : null;

    internal override TriggerOffer Needs(EffectDef effect) =>
        effect is EffectDef.Regenerate { Who: var who } ? who switch
        {
            Affected.ThisObject self => Changes(self),
            Affected.AttachedHost => TriggerOffer.Host,
            _ => TriggerOffer.None,
        } : TriggerOffer.None;

    internal override EffectDef? ReadExposed(Phrase phrase, Grammar.Session session)
    {
        var effect = session.Read<EffectDef.Regenerate>(NodeKind.Effect, phrase with { Text = SliceInfo.Sentence(phrase.Text) });
        return effect is { Who: Affected.AttachedHost attached } && !AffectedAttachedFamily.Offers(phrase.Card, attached.Attachment)
            ? null : effect;
    }
}
