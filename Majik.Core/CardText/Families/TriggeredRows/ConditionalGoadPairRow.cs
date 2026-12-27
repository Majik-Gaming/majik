using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>One opponent's creature is targeted, and the entrant is a second recipient (CR 603.3d, 608.2b, 611.2b).</summary>
internal sealed class ConditionalGoadPairRow : TriggerInstructionRow
{
    private static readonly TargetSpec OpponentCreature = TargetPhraseFamily.Describe(new TargetSpec(
        Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.AnOpponentControls), 1, 1, TargetRules.None));

    internal override string Id => "conditional-goad-pair";

    internal override bool Records(EffectDef effect) => effect is EffectDef.Goad
        { Who: Affected.Target { JoinedSource: not null }, Duration: DurationDef.Conditional };

    internal override bool Matches(EffectDef effect) => effect is EffectDef.Goad { IsConditionalPair: true };

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        targets is [var target] && target == OpponentCreature;

    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.SelfCreatureEntry;

    internal override bool Joins(EffectDef effect) => false;
}
