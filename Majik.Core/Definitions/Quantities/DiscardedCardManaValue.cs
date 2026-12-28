using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Cards;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>Read the discarded object's mana value where the action put it, or as it last existed there.
    /// Outside the stack X is zero and a split card has the mana costs of both halves (CR 202.3e, 608.2h, 709.4b).</summary>
    internal sealed record DiscardedCardManaValue : QuantityDef
    {
        internal override int Evaluate(EffectContext context) =>
            context.Resolution.TriggeringObject is TriggeringObject.Discarded named
                ? CurrentCharacteristics.ManaValue(named.Card, named.Object, named.ManaValueAtDiscard)
                : 0;

        internal override string SourceIn(DefinitionSourceWriter writer) => "new QuantityDef.DiscardedCardManaValue()";
    }
}
