using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"tap enchanted creature", "tap enchanted permanent" (CR 701.26a): the permanent the Aura is attached to as the
/// ability resolves, or was attached to last when the Aura has left (CR 608.2h). Nothing is targeted, and a host that has
/// left is not tapped (CR 400.7).</summary>
internal sealed class TapHostRow : TriggerInstructionRow
{
    private const string Creature = "tap enchanted creature";
    private const string AnyPermanent = "tap enchanted permanent";

    internal const string Partition = "tap-host";
    internal override string Id => Partition;
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.Tap), InstructionHost.Activation,
        ["tap enchanted ", "tap equipped "]);
    internal override bool MatchesExposed(EffectDef effect) => Records(effect);

    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.Host;

    internal override bool Records(EffectDef effect) => effect is EffectDef.Tap { Who: Affected.AttachedHost };

    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.Tap { Who: Affected.AttachedHost { Attachment: Attachment.Enchanted } };

    internal override bool Joins(EffectDef effect) => true;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => SliceInfo.Lower(phrase.Text) switch
    {
        "tap it" when phrase.Referent == Referent.EnchantedCreature =>
            new EffectDef.Tap(new Affected.AttachedHost(Attachment.Enchanted)) { NamesHostAsIt = true },
        Creature => new EffectDef.Tap(new Affected.AttachedHost(Attachment.Enchanted)),
        AnyPermanent => new EffectDef.Tap(new Affected.AttachedHost(Attachment.Enchanted) { AnyPermanent = true }),
        _ => null,
    };

    internal override EffectDef? ReadExposed(Phrase phrase, Grammar.Session session) =>
        AffectedAttachedFamily.ReadForSource(session, phrase, phrase.Text["tap ".Length..]) is { } host
            ? new EffectDef.Tap(host) : null;

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.Tap { Who: Affected.AttachedHost host } tap
            ? tap.NamesHostAsIt ? "tap it" : "tap " + renderer.Render(NodeKind.Filter, host) : null;
}
