using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>CR 608.2c, 614.6. The actual number of cards the enclosing search exiled from the hand.</summary>
    public sealed record ExiledFromHandThisWay : QuantityDef
    {
        internal override int Evaluate(EffectContext context) => context.ExiledFromHand;
        internal override string SourceIn(DefinitionSourceWriter writer) => "new QuantityDef.ExiledFromHandThisWay()";
    }
}
