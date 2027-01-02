using Majik.Core.CardText;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>The controller's total life gained this turn (CR 119.3, 608.2h).</summary>
    internal sealed record LifeGainedThisTurn : QuantityDef
    {
        internal const string Words = "the amount of life you gained this turn";

        internal override string SourceCountWords => Words;

        internal override string CountValueWords => Words;

        internal override int Evaluate(EffectContext context) => For(context.Controller);

        internal override bool CanReadForPlayer => true;

        internal override ObjectFilter AtLeastForPlayer(int minimum) => new ObjectFilter.LiveLifeGainedAtLeast(minimum);

        internal override int For(Players.Player you) => you.LifeGainedThisTurn;

        internal override string SourceIn(DefinitionSourceWriter writer) => "new QuantityDef.LifeGainedThisTurn()";
    }
}
