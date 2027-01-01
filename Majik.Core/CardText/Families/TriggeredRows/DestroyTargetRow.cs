using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "destroy target ...", "destroy up to one target ...", several targets, with or without "it can't be
/// regenerated" (CR 701.8a, 701.19c): chosen as the ability is put on the stack (CR 603.3d) and asked again as it resolves
/// (CR 608.2b); several permanents are destroyed together (CR 603.10a). "That player" names the damaged player
/// when an equipped or enchanted creature deals combat damage.
/// </summary>
internal sealed class DestroyTargetRow : TriggerInstructionRow
{
    internal override string Id => "destroy-target";
    internal override InstructionHost JoinedHosts => InstructionHost.Activation;
    internal override IReadOnlyList<string> JoinedWords { get; } = ["destroy "];

    internal override bool Records(EffectDef effect) => effect is EffectDef.Destroy;

    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.Destroy { Who: Affected.Target { JoinedSource: null } };

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        targets is [var target] && NamesDamagedPlayer(target) || Several(targets, ZoneType.Battlefield);

    private static bool NamesDamagedPlayer(TargetSpec target) =>
        target == TargetSpec.ArtifactThatPlayerControls || target == TargetSpec.EquipmentThatPlayerControls
            || target == TargetSpec.EnchantmentThatPlayerControls;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var target = phrase.Text switch
        {
            "destroy target artifact that player controls" => TargetSpec.ArtifactThatPlayerControls,
            "destroy target enchantment that player controls" => TargetSpec.EnchantmentThatPlayerControls,
            "destroy target Equipment that player controls" => TargetSpec.EquipmentThatPlayerControls,
            _ => null,
        };
        return target is null ? null : new EffectDef.Destroy(new Affected.Target(session.DeclareTarget(target)));
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.Destroy { Who: Affected.Target target }
        && NamesDamagedPlayer(renderer.Target(target.Slot))
            ? "destroy " + renderer.Target(target.Slot).Description : null;

    internal override bool Joins(EffectDef effect) => true;

    // CR 603.5: "you may" is chosen as the ability resolves; the target was chosen before.
    internal override bool MayBeOptional(EffectDef effect) => true;
}
