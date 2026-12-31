using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Untap the host named by the attachment, with the ordinary stun replacement (CR 122.1d, 608.2h, 701.26b).</summary>
internal sealed class UntapHostRow : TriggerInstructionRow
{
    internal const string Partition = "untap-host";
    internal override string Id => Partition;
    internal override bool HasTriggerRoute => false;
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.Untap), InstructionHost.Activation,
        ["untap enchanted ", "untap equipped "]);
    internal override bool Records(EffectDef effect) => effect is EffectDef.Untap { Who: Affected.AttachedHost };
    internal override bool Matches(EffectDef effect) => Records(effect);
    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.Host;

    internal override EffectDef? ReadExposed(Phrase phrase, Grammar.Session session) =>
        session.Read<EffectDef.Untap>(NodeKind.Effect, phrase);
}
