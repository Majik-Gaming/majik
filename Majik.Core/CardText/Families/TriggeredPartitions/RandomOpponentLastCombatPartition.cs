using Majik.Core.Definitions;
using Majik.Core.StateMachine;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>"At the beginning of combat on your turn, choose an opponent at random that this creature didn't attack during
/// your last combat. This creature attacks that player this combat if able. If you can't choose an opponent this way, tap
/// this creature." (CR 507.2, 508.1d).</summary>
internal sealed class RandomOpponentLastCombatPartition : TriggeredLinePartition
{
    internal const string Name = "random-opponent-last-combat";
    internal override string Id => Name;
    internal override bool RequiresCreature => true;

    internal override bool Owns(TriggeredAbilityDef frame) =>
        frame.Effect is EffectDef.ChooseRandomOpponent { Among: not null } or EffectDef.ChooseRandomOpponent { Otherwise: not null };

    internal override bool Accepts(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.YourStep { Step: StepStateType.BeginningOfCombat },
        Effect: EffectDef.ChooseRandomOpponent
        {
            Among: ThisCreatureDidNotAttackInYourLastCombat,
            Otherwise: EffectDef.Tap { Who: Affected.ThisObject { PrintedReference: not null } },
            Then: EffectDef.AttackChosenPlayerThisCombat { Who: Affected.ThisObject { PrintedReference: not null } },
        },
        FunctionsIn: ZoneType.Battlefield, If: null, Optional: false, Word: null, Targets.Count: 0,
    };
}
