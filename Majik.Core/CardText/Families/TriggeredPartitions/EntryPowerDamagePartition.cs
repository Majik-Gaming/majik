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

    // Any damage that reads an entrant's power belongs here, so a frame that changes the trigger, the dealer, the target,
    // the zone or the condition is refused instead of passing for a broader proof.
    internal override bool Owns(TriggeredAbilityDef frame) =>
        frame.Effect is EffectDef.DealDamage { Amount: QuantityDef.TriggeringCreaturePower };

    internal override bool Accepts(TriggeredAbilityDef frame) => Matches(frame);

    internal static bool Matches(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.ObjectEnters
        {
            Whose: TriggerPlayer.You, What: ObjectFilter.HasCardType { Type: CardType.Creature },
            Another: false, OrSelf: false, IsLandfall: false, OneOrMore: false, PrintedReference: null, Under: false,
        },
        Effect: EffectDef.DealDamage
        {
            Dealer: Affected.TriggeringPermanent, Recipient: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null },
            Amount: QuantityDef.TriggeringCreaturePower, Players: DamagedPlayers.None, PrintedSource: null,
            TrampleExcessToController: false,
        },
        Targets: [var target], Word: null, If: null, Optional: false, FunctionsIn: ZoneType.Battlefield,
    } && target == TargetSpec.AnyTarget();
}
