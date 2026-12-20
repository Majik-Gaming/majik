using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 603.10a, 608.2b, 611.2a. Own death, one mandatory creature target, and an indefinite control grant.</summary>
internal sealed class DeathGainControlPartition : TriggeredLinePartition
{
    internal const string Name = "death-gain-control";
    internal const string Prefix = "gain control of ";

    internal override string Id => Name;
    internal override bool RequiresCreature => true;
    internal override bool Owns(TriggeredAbilityDef frame) => frame.Effect is EffectDef.GainControl { Duration: null };
    internal override bool Accepts(TriggeredAbilityDef frame) => Matches(frame);

    private static bool Matches(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.DiesSelf { PrintedReference: not null },
        Effect: EffectDef.GainControl { TargetSlot: 0, Duration: null },
        Targets: [var target],
        Optional: false, If: null, Word: null, RequiredAnchor: null, FunctionsIn: ZoneType.Battlefield,
    } && target == TargetSpec.CreaturePermanent;

    internal static (TriggeredAbilityDef Node, IReadOnlyList<TargetSpec> Targets)? Read(
        TriggerDef trigger, string effect, string? word, ConditionDef? condition)
    {
        if (effect != Prefix + "target creature") return null;
        var node = new TriggeredAbilityDef(trigger, new EffectDef.GainControl(0), Seq.Of(TargetSpec.CreaturePermanent))
        {
            Word = word,
            If = condition,
        };
        return Matches(node) ? (node, [TargetSpec.CreaturePermanent]) : null;
    }

    internal static string Render(TriggeredAbilityDef frame, IRenderer renderer) => Matches(frame)
        ? Prefix + renderer.Render(NodeKind.Filter, renderer.Target(0))
        : throw new InvalidOperationException("Only a proved, indefinite death-trigger control grant can be written.");
}
