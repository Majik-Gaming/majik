using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>CR 700.8. The current size of the controller's party, fixed at resolution.</summary>
    internal sealed record PartySize : QuantityDef
    {
        internal override bool CanReadForPlayer => true;
        internal override int Evaluate(EffectContext context) => For(context.Controller);
        internal override string CountedNoun(bool plural) => CountNoun.PartyWords(plural);
        internal override string SourceIn(DefinitionSourceWriter writer) => "new QuantityDef.PartySize()";

        internal override int For(Player you) =>
            LiveDefinition.Evaluate(Quantity.YourParty, new LiveScope(null, you, you.Game?.Services.Effects));
    }
}
