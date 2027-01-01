using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 700.14, 603.3d, 611.2b. An optional artifact target with control tied to the resolving source.</summary>
internal sealed class ExpendArtifactControlPartition : TriggeredLinePartition
{
    internal const string Name = "expend-artifact-control";
    private static readonly DurationCondition ControlSource = new(DurationObject.Source, DurationState.ControlledByYou);
    private static readonly TargetSpec Artifact = TargetPhraseFamily.Describe(
        new TargetSpec(Selector.Permanents(ObjectFilter.Is(CardType.Artifact)), 0, 1, new TargetRules()));

    internal override string Id => Name;
    internal override bool RequiresCreature => true;
    internal override bool Owns(TriggeredAbilityDef frame) =>
        frame is { When: TriggerDef.Expend, Effect: EffectDef.GainControl { Duration: DurationDef.Conditional } };
    internal override bool Accepts(TriggeredAbilityDef frame) => Matches(frame);

    internal static bool Reserves(TriggeredAbilityDef frame) =>
        frame is { When: TriggerDef.Expend, Effect: EffectDef.GainControl };

    private static bool Matches(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.Expend { Threshold: > 0 },
        Effect: EffectDef.GainControl
        {
            TargetSlot: 0, Duration: DurationDef.Conditional { Conditions: [var term], SourceWords: not null },
        },
        Targets: [var target],
        Optional: false, If: null, Word: null, RequiredAnchor: null, FunctionsIn: ZoneType.Battlefield,
    } && target == Artifact && term == ControlSource;

    internal static (TriggeredAbilityDef Node, IReadOnlyList<TargetSpec> Targets)? Read(
        Phrase phrase, Grammar.Session grammar, TriggerDef trigger, string? word, ConditionDef? condition)
    {
        if (trigger is not TriggerDef.Expend) return null;
        var trial = Grammar.Engine.Start(phrase.Card);
        if (GainControlRow.ReadControl(phrase, trial) is not { } gain)
            return null;

        var frame = new TriggeredAbilityDef(trigger, gain, new Seq<TargetSpec>(trial.Targets))
        {
            Word = word,
            If = condition,
        };
        return Matches(frame) ? (frame, [Artifact]) : null;
    }

    internal static string Render(TriggeredAbilityDef frame, IRenderer renderer) => Matches(frame)
        ? GainControlRow.Prefix + renderer.Render(NodeKind.Filter, renderer.Target(0))
            + " " + renderer.Render(NodeKind.Duration, ((EffectDef.GainControl)frame.Effect).Duration!)
        : throw new InvalidOperationException("Only a proved expend artifact control grant can be written.");
}
