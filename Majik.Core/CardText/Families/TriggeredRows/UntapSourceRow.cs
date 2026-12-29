using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Untap the source permanent, even if it changed controllers. An object that left and returned is a
/// different permanent (CR 400.7). No target is announced (CR 115.1), and an optional trigger asks at resolution
/// (CR 603.5). A spell or a cost that removes the source cannot supply the named permanent.</summary>
internal sealed class UntapSourceRow : TriggerInstructionRow
{
    internal const string Partition = "untap-source";
    internal override string Id => Partition;
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.Untap),
        InstructionHost.Activation | InstructionHost.Trigger, ["untap this "]);

    internal override bool Records(EffectDef effect) => effect is EffectDef.Untap { Who: Affected.ThisObject };
    internal override bool Matches(EffectDef effect) => effect is EffectDef.Untap
        { Who: Affected.ThisObject { PrintedReference: not null and not SelfReference.Mark } };
    internal override TriggerOffer Needs(EffectDef effect) => Changes(((EffectDef.Untap)effect).Who);
    internal override bool Joins(EffectDef effect) => false;
    internal override bool MayBeOptional(EffectDef effect) => true;

    internal override EffectDef? ReadExposed(Phrase phrase, Grammar.Session session) =>
        session.Read<EffectDef.Untap>(NodeKind.Effect, phrase);
}
