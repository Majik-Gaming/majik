using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

internal sealed class DragonEntryReturnPartition : TriggeredLinePartition
{
    internal const string Name = "dragon-entry-return";
    internal override string Id => Name;

    internal override bool Owns(TriggeredAbilityDef frame) => frame.Effect is EffectDef.ReturnSelfToOwnersHand
        || frame is { When: TriggerDef.ObjectEnters { SaysWhen: true }, Effect: not EffectDef.SearchForLands };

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
