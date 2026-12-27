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
    private const string Prefix = DeathGainControlPartition.Prefix + "up to one target artifact ";
    private static readonly DurationCondition ControlSource = new(DurationObject.Source, DurationState.ControlledByYou);
    private static readonly TargetSpec Artifact = TargetPhraseFamily.Describe(
        new TargetSpec(Selector.Permanents(ObjectFilter.Is(CardType.Artifact)), 0, 1, new TargetRules()));

    internal override string Id => Name;
    internal override bool RequiresCreature => true;
    internal override bool Owns(TriggeredAbilityDef frame) => frame.Effect is EffectDef.GainControl { Duration: DurationDef.Conditional };
    internal override bool Accepts(TriggeredAbilityDef frame) => Matches(frame);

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
        if (!phrase.Text.StartsWith(Prefix, StringComparison.Ordinal)
            || grammar.Read<DurationDef.Conditional>(NodeKind.Duration, new Phrase(phrase.Text[Prefix.Length..], phrase.Card))
                is not { } duration)
            return null;

        var frame = new TriggeredAbilityDef(trigger, new EffectDef.GainControl(0) { Duration = duration }, Seq.Of(Artifact))
        {
            Word = word,
            If = condition,
        };
        return Matches(frame) ? (frame, [Artifact]) : null;
    }

    internal static string Render(TriggeredAbilityDef frame, IRenderer renderer) => Matches(frame)
        ? DeathGainControlPartition.Prefix + renderer.Render(NodeKind.Filter, renderer.Target(0))
            + " " + renderer.Render(NodeKind.Duration, ((EffectDef.GainControl)frame.Effect).Duration!)
        : throw new InvalidOperationException("Only a proved expend artifact control grant can be written.");
}
