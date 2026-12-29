using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Each other controlled creature that already has a counter of the stated kind receives counters (CR 122.6, 608.2c).</summary>
internal sealed class CounteredCreatureGroupCountersRow : TriggerInstructionRow
{
    internal const string Name = "countered-creature-group-counters";

    private static readonly Selector OtherCounteredCreatures = Selector.Permanents(ObjectFilter.Is(CardType.Creature)
        & ObjectFilter.YouControl & ObjectFilter.Other & ObjectFilter.HasCounters(CounterType.PlusOnePlusOne));

    internal override string Id => Name;
    internal override bool Records(EffectDef effect) => Matches(effect);
    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.Source;
    internal override bool UsesOnlyController => true;
    internal override bool Joins(EffectDef effect) => false;

    internal override bool Matches(EffectDef effect) => Owns(effect);

    internal static bool Owns(EffectDef effect) => effect is EffectDef.PutCounters
    {
        Who: Affected.Each { Distributive: true, ManaValue: null, SourceReference: null } group,
        Count: 1,
    } put && group.Filter == OtherCounteredCreatures && put.Counter == CounterType.PlusOnePlusOne;
}
