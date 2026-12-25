using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"tap enchanted creature", "tap enchanted permanent" (CR 701.26a): the permanent the Aura is attached to as the
/// ability resolves, or was attached to last when the Aura has left (CR 608.2h). Nothing is targeted, and a host that has
/// left is not tapped (CR 400.7).</summary>
internal sealed class TapHostRow : TriggerInstructionRow
{
    private const string Creature = "tap enchanted creature";
    private const string AnyPermanent = "tap enchanted permanent";

    internal override string Id => "tap-host";

    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.Host;

    internal override bool Records(EffectDef effect) => effect is EffectDef.Tap { Who: Affected.AttachedHost };

    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.Tap { Who: Affected.AttachedHost { Attachment: Attachment.Enchanted } };

    internal override bool Joins(EffectDef effect) => true;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => SliceInfo.Lower(phrase.Text) switch
    {
        Creature => new EffectDef.Tap(new Affected.AttachedHost(Attachment.Enchanted)),
        AnyPermanent => new EffectDef.Tap(new Affected.AttachedHost(Attachment.Enchanted) { AnyPermanent = true }),
        _ => null,
    };

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.Tap { Who: Affected.AttachedHost host } ? host.AnyPermanent ? AnyPermanent : Creature : null;
}
