using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 508.3a, 608.2h, 611.2d. The declared attacker receives one fixed bonus using current artifact mana values.</summary>
internal sealed class ArtifactManaValueAttackPartition : TriggeredLinePartition
{
    internal const string Name = "attack-artifact-mana-value";
    internal const string EffectText =
        "it gets +X/+0 until end of turn, where X is the greatest mana value among artifacts you control";

    private static readonly QuantityDef.InView Power = new(Quantity.GreatestManaValue(
        Selector.Permanents(ObjectFilter.Is(CardType.Artifact) & ObjectFilter.YouControl)));

    internal override string Id => Name;
    internal override bool RequiresCreature => true;
    internal override bool Owns(TriggeredAbilityDef frame) =>
        frame.Effect is EffectDef.ModifyPt { Power: QuantityDef.InView { Expression: Quantity.GreatestManaValueOf } };
    internal override bool Accepts(TriggeredAbilityDef frame) => Matches(frame);

    internal static bool Matches(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.AttacksSelf { PrintedReference: not null, While: null },
        Effect: EffectDef.ModifyPt
        {
            Who: Affected.ThisObject { PrintedReference: null }, Power: var power,
            Toughness: QuantityDef.Fixed { Value: 0 }, Duration: var duration,
        },
        Targets.Count: 0, Optional: false, If: null, Word: null, RequiredAnchor: null, FunctionsIn: ZoneType.Battlefield,
    } && power == Power && duration == DurationDef.UntilEndOfTurn;

    internal static (TriggeredAbilityDef Node, IReadOnlyList<TargetSpec> Targets)? Read(
        TriggerDef trigger, string? word, ConditionDef? condition)
    {
        var frame = new TriggeredAbilityDef(trigger,
            new EffectDef.ModifyPt(new Affected.ThisObject(), Power, QuantityDef.Of(0), DurationDef.UntilEndOfTurn))
        {
            Word = word,
            If = condition,
        };
        return Matches(frame) ? (frame, []) : null;
    }
}
