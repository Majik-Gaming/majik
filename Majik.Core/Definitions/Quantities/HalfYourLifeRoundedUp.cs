using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>"Half your life, rounded up" (CR 107.1a, 608.2h): the controller's life as the instruction resolves, and
    /// nothing when it is 0 or less (CR 107.1b).</summary>
    public sealed record HalfYourLifeRoundedUp : QuantityDef
    {
        internal override int Evaluate(EffectContext context)
        {
            var life = context.Controller.LifeTotal;
            return life <= 0 ? 0 : life - life / 2;
        }

        internal override string SourceIn(DefinitionSourceWriter writer) => "new QuantityDef.HalfYourLifeRoundedUp()";
    }
}
