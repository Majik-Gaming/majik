using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>One +1/+1 counter for each creature the ability's controller controls as it resolves (CR 109.5, 608.2h,
/// 122.6), after a qualifying entry or a targeted cast (CR 601.2i). The group is read once and
/// gets its counters together (<see cref="Services.CountersService.AddTogether"/>).</summary>
internal sealed class ControlledCreatureGroupCountersRow : TriggerInstructionRow
{
    private static readonly Selector CreaturesYouControl =
        Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl);

    internal override string Id => "controlled-creature-group-counters";

    internal override bool Records(EffectDef effect) => Matches(effect);

    internal override bool Matches(EffectDef effect) => effect is EffectDef.PutCounters
    {
        Who: Affected.Each { Distributive: true, ManaValue: null, SourceReference: null } each,
        Count: 1,
    } counters && each.Filter == CreaturesYouControl && counters.Counter == CounterType.PlusOnePlusOne;

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        condition is null && trigger is (TriggerDef.ObjectEnters { OrSelf: true, Whose: TriggerPlayer.You }
            or TriggerDef.SpellCast { TargetsAtCast: TriggerDef.SpellCast.AnnouncedTargetTest.Matching });

    internal override bool Joins(EffectDef effect) => false;
}
