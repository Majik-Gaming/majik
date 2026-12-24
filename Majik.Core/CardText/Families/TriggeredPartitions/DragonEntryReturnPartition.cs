using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

internal sealed class DragonEntryReturnPartition : TriggeredLinePartition
{
    internal const string Name = "dragon-entry-return";
    internal override string Id => Name;

    // Its entry is spelled "When", which no event row holds; every other self-return is the trigger product's.
    internal override bool Owns(TriggeredAbilityDef frame) => frame.Effect is EffectDef.ReturnSelfToOwnersHand
        && frame.When is TriggerDef.ObjectEnters { SaysWhen: true };

    internal override bool Accepts(TriggeredAbilityDef frame) => Matches(frame);

    // CR 400.3, 400.7, 603.2c. Each Dragon entry refers to the source incarnation and its owner's hand.
    internal static bool Matches(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.ObjectEnters
        {
            Whose: TriggerPlayer.You, What: ObjectFilter.HasCardSubtype { Subtype: CardSubtype.Dragon },
            SaysWhen: true, Another: false, OrSelf: false, OneOrMore: false, PrintedReference: null, Under: false,
        },
        Effect: EffectDef.ReturnSelfToOwnersHand { PrintedReference: "this enchantment" },
        Optional: false, If: null, Word: null, Targets.Count: 0,
    };
}
