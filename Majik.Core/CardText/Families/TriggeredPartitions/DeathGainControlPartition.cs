using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 603.10a, 608.2b, 611.2a. Own death, one mandatory creature target, and an indefinite control grant.</summary>
internal sealed class DeathGainControlPartition : TriggeredLinePartition
{
    internal const string Name = "death-gain-control";
    internal const string Prefix = GainControlRow.Prefix;

    internal override string Id => Name;
    internal override bool RequiresCreature => true;
    internal override bool Owns(TriggeredAbilityDef frame) => Reserves(frame);

    internal static bool Reserves(TriggeredAbilityDef frame) =>
        frame is { When: TriggerDef.DiesSelf, Effect: EffectDef.GainControl { Duration: null, Who: not Affected.Each } };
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
        if (trigger is not TriggerDef.DiesSelf || effect != GainControlRow.Prefix + "target creature") return null;
        var grammar = Grammar.Engine.Start();
        if (GainControlRow.ReadControl(new Phrase(effect), grammar) is not { } gain) return null;
        var node = new TriggeredAbilityDef(trigger, gain, new Seq<TargetSpec>(grammar.Targets))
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
