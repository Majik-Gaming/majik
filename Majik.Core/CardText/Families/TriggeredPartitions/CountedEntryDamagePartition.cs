using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 109.5, 603.6a, 608.2h. One entry deals damage from the entrant using its firing controller's live subtype count.</summary>
internal sealed class CountedEntryDamagePartition : TriggeredLinePartition
{
    internal const string Name = "counted-entry-damage";

    internal override string Id => Name;

    internal override bool Owns(TriggeredAbilityDef frame) =>
        frame.Effect is EffectDef.DealDamage { Dealer: not null, Amount: QuantityDef.CountOf };

    internal override bool Accepts(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.ObjectEnters
        {
            Whose: TriggerPlayer.You, What: ObjectFilter.HasCardSubtype(var subtype), IsLandfall: false, OneOrMore: false,
        } entry,
        Effect: EffectDef.DealDamage
        {
            Dealer: Affected.TriggeringPermanent, Recipient: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null },
            Amount: QuantityDef.CountOf { Group: { Distributive: false, ManaValue: null, SourceReference: null } group },
            Players: DamagedPlayers.None, PrintedSource: null, TrampleExcessToController: false,
        },
        Targets: [var target], Word: null, If: null, Optional: false, FunctionsIn: ZoneType.Battlefield,
    } && entry.Another == entry.OrSelf && CreatureTypes.IsCreatureType(subtype) && target == TargetSpec.AnyTarget()
        && group.Filter == Selector.Permanents(ObjectFilter.Is(subtype) & ObjectFilter.YouControl);
}
