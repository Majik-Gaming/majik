using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "destroy target ...", "destroy up to one target ...", several targets, with or without "it can't be
/// regenerated" (CR 701.8a, 701.19c): chosen as the ability is put on the stack (CR 603.3d) and asked again as it resolves
/// (CR 608.2b); several permanents are destroyed together (CR 603.10a). What may be chosen is the words' own: a phrase that
/// names the event ("that player controls") is not read, and "another" and "blocking this creature" are measured from the
/// source.
/// </summary>
internal sealed class DestroyTargetRow : TriggerInstructionRow
{
    internal override string Id => "destroy-target";
    internal override InstructionHost JoinedHosts => InstructionHost.Activation;
    internal override IReadOnlyList<string> JoinedWords { get; } = ["destroy "];

    internal override bool Records(EffectDef effect) => effect is EffectDef.Destroy;

    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.Destroy { Who: Affected.Target { JoinedSource: null } };

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) => Several(targets, ZoneType.Battlefield);

    internal override bool Joins(EffectDef effect) => true;

    // CR 603.5: "you may" is chosen as the ability resolves; the target was chosen before.
    internal override bool MayBeOptional(EffectDef effect) => true;
}
