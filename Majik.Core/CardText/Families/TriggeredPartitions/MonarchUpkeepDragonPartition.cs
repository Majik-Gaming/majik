using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

internal sealed class MonarchUpkeepDragonPartition : TriggeredLinePartition
{
    internal const string Name = "monarch-upkeep-dragon";
    internal override string Id => Name;

    internal override bool Owns(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.YourStep { Step: StepStateType.Upkeep },
        If: ConditionDef.YouAreTheMonarch,
        Effect: EffectDef.CreateCreatureTokens,
    };

    // CR 603.4, 724.1. The firing's controller holds the crown at upkeep and when the ability resolves.
    internal override bool Accepts(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.YourStep { Step: StepStateType.Upkeep },
        If: ConditionDef.YouAreTheMonarch,
        Effect: EffectDef.CreateCreatureTokens
        {
            Count: QuantityDef.Fixed { Value: 1 }, Power: 5, Toughness: 5, Colors: [ManaColor.Red], ExtraTypes.Count: 0,
            Subtypes: [CardSubtype.Dragon], Keywords: ["Flying"], Abilities.Count: 0,
        },
        FunctionsIn: ZoneType.Battlefield, Optional: false, Word: null, Targets.Count: 0,
    };
}
