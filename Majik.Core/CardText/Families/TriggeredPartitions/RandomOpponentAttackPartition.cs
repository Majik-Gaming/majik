using Majik.Core.Definitions;
using Majik.Core.StateMachine;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>"At the beginning of combat on your turn, choose an opponent at random. This creature attacks that player this
/// combat if able." (CR 507.2, 508.1d).</summary>
internal sealed class RandomOpponentAttackPartition : TriggeredLinePartition
{
    internal const string Name = "random-opponent-attack";
    internal override string Id => Name;
    internal override bool RequiresCreature => true;

    internal override bool Owns(TriggeredAbilityDef frame) => frame.Effect is EffectDef.ChooseRandomOpponent { Among: null, Otherwise: null };

    internal override bool Accepts(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.YourStep { Step: StepStateType.BeginningOfCombat },
        Effect: EffectDef.ChooseRandomOpponent
        {
            Among: null, Otherwise: null,
            Then: EffectDef.AttackChosenPlayerThisCombat { Who: Affected.ThisObject { PrintedReference: not null } },
        },
        FunctionsIn: ZoneType.Battlefield, If: null, Optional: false, Word: null, Targets.Count: 0,
    };
}
