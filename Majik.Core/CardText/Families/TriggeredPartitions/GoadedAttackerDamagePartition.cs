using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 508.3a, 603.2c, 608.2h, 701.15. One firing for each goaded creature declared as an attacker, whoever controls
/// it; that creature deals the damage to whoever controls it as the ability resolves, or controlled it last.</summary>
internal sealed class GoadedAttackerDamagePartition : TriggeredLinePartition
{
    internal const string Name = "goaded-attacker-controller-damage";

    internal override string Id => Name;

    // A change to the attacker, the dealer, the recipient or the condition is refused instead of passing for a broader proof.
    internal override bool Owns(TriggeredAbilityDef frame) => frame.When is TriggerDef.ObjectAttacks { Goaded: true }
        || frame.When is not TriggerDef.WatchedDamage
            && frame.Effect is EffectDef.DealDamage { Recipient: Affected.TriggeringPermanentController { SaysThatCreature: false } };

    internal override bool Accepts(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.ObjectAttacks
        {
            What: ObjectFilter.HasCardType { Type: CardType.Creature }, Whose: TriggerPlayer.APlayer, Goaded: true, Host: null,
        },
        Effect: EffectDef.DealDamage
        {
            Dealer: Affected.TriggeringPermanent, Recipient: Affected.TriggeringPermanentController { SaysThatCreature: false },
            Amount: QuantityDef.Fixed { Value: 1 }, Players: DamagedPlayers.None, PrintedSource: null,
            TrampleExcessToController: false,
        },
        Targets.Count: 0, Word: null, If: null, Optional: false, FunctionsIn: ZoneType.Battlefield, RequiredAnchor: null,
        EachModeOncePerTurn: false,
    };
}
