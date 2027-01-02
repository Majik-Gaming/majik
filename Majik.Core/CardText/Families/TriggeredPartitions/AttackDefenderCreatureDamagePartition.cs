using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 508.5, 603.3d, 608.2b. "Whenever this creature attacks, it deals N damage to target creature defending player
/// controls": the attacker is the dealer, and the creature is one of the player this attack is defended by.</summary>
internal sealed class AttackDefenderCreatureDamagePartition : TriggeredLinePartition
{
    internal const string Name = "attacks-defender-creature-damage";

    internal override string Id => Name;

    internal override bool RequiresCreature => true;

    // A change to the event, the instruction or the condition of this target is refused instead of passing for a broader proof.
    // Joined instructions and source-bound exile are played by their product rows.
    internal override bool Owns(TriggeredAbilityDef frame) => frame.When is not TriggerDef.ObjectAttacks
        && frame.Targets is [var target]
        && target == TargetSpec.CreatureDefendingPlayerControls
        && frame.Effect is not (EffectDef.Instructions or EffectDef.BecomeForm or EffectDef.Exile { UntilSourceLeaves: not null }
            or EffectDef.KeywordAction { Action: KeywordActionKind.Goad });

    internal override bool Accepts(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.AttacksSelf { While: null },
        Effect: EffectDef.DealDamage
        {
            Dealer: null, Recipient: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null },
            Amount: QuantityDef.Fixed { Value: > 0 }, Players: DamagedPlayers.None, PrintedSource: null,
            TrampleExcessToController: false,
        },
        Word: null, If: null, Optional: false, FunctionsIn: ZoneType.Battlefield, RequiredAnchor: null,
        EachModeOncePerTurn: false,
    };
}
