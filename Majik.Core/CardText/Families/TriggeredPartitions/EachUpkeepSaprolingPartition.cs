using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

internal sealed class EachUpkeepSaprolingPartition : TriggeredLinePartition
{
    internal const string Name = "each-upkeep-saproling";
    internal override string Id => Name;
    internal override bool RequiresCreature => true;
    internal override bool Owns(TriggeredAbilityDef frame) => frame.When is TriggerDef.EachUpkeep
        && TriggerProduct.EventOf(frame.When)?.AcceptsInstruction(frame.Effect) != true
        && TriggerProduct.InstructionFor(frame)?.UsesControllerAlone(frame.Effect) != true;

    internal override bool Accepts(TriggeredAbilityDef frame) => Matches(frame);

    internal static bool Matches(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.EachUpkeep,
        Effect: EffectDef.CreateCreatureTokens
        {
            Count: QuantityDef.Fixed { Value: 1 }, Power: 1, Toughness: 1, Colors: [ManaColor.Green], ExtraTypes.Count: 0,
            Subtypes: [CardSubtype.Saproling], Keywords: [], Abilities.Count: 0,
        },
        FunctionsIn: ZoneType.Battlefield, If: null, Optional: false, Word: null, Targets.Count: 0,
    };
}
