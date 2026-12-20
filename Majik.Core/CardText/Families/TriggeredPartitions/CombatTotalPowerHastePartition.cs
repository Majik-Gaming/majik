using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

internal sealed class CombatTotalPowerHastePartition : TriggeredLinePartition
{
    internal const string Name = "combat-total-power-haste";
    internal const string OwnCombatWording = "combat on your turn";

    private static readonly TargetSpec ControlledCreature = TargetPhraseFamily.Describe(
        new TargetSpec(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl), 1, 1, new TargetRules()));

    internal override string Id => Name;
    internal override IReadOnlyList<string> Wordings { get; } = [OwnCombatWording];

    internal override bool Owns(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.YourStep { Step: StepStateType.BeginningOfCombat },
        If: ConditionDef.CreaturesYouControlTotalPower,
        Effect: EffectDef.GrantKeywords,
    };

    // CR 507.2, 603.4, 702.10. The step and the intervening check belong to the firing's controller.
    internal override bool Accepts(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.YourStep { Step: StepStateType.BeginningOfCombat },
        If: ConditionDef.CreaturesYouControlTotalPower,
        Effect: EffectDef.GrantKeywords
        {
            Who: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null },
            Keywords: [{ Name: "Haste", Value: null }],
        } grant,
        Targets: [var target], Word: null or "Formidable", Optional: false, FunctionsIn: ZoneType.Battlefield,
    } && target == ControlledCreature && grant.Duration == DurationDef.UntilEndOfTurn;
}
