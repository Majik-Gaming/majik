using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 120.7, 603.6a, 608.2h. A creature you control enters; on resolution the entrant itself deals damage equal
/// to its own power, as it stands or as it last stood on the battlefield, to the one target the ability's controller chose.</summary>
internal sealed class EntryPowerDamagePartition : TriggeredLinePartition
{
    internal const string Name = "entry-power-damage";

    internal override string Id => Name;

    // Grouped combat damage owns its trigger even on invalid frames. For other triggers, a change to the dealer, target,
    // the zone or the condition is refused instead of passing for a broader proof.
    internal override bool Owns(TriggeredAbilityDef frame) =>
        frame.When is not TriggerDef.YourCreatureSubtypeGroupHitsAPlayer
        && frame.Effect is EffectDef.DealDamage { Amount: QuantityDef.TriggeringCreaturePower };

    internal override bool Accepts(TriggeredAbilityDef frame) => Matches(frame);

    internal static bool Matches(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.ObjectEnters
        {
            Whose: TriggerPlayer.You, What: ObjectFilter.HasCardType { Type: CardType.Creature },
            Another: false, OrSelf: false, IsLandfall: false, OneOrMore: false, PrintedReference: null, Under: false, SaysWhen: false,
        },
        Effect: EffectDef.DealDamage
        {
            Dealer: Affected.TriggeringPermanent, Recipient: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null },
            Amount: QuantityDef.TriggeringCreaturePower, Players: DamagedPlayers.None, PrintedSource: null,
            TrampleExcessToController: false,
        },
        Targets: [var target], Word: null, If: null, Optional: false, FunctionsIn: ZoneType.Battlefield, RequiredAnchor: null,
    } && target == TargetSpec.AnyTarget();
}
