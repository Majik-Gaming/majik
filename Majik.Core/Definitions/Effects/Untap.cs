using Majik.Core.Cards;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 701.26b. Untap the object named by the instruction.</summary>
    internal sealed record Untap(Affected Who) : EffectDef
    {
        internal override ValueTask Resolve(EffectContext context)
        {
            Fx.UntapTogether(Who.Resolve(context).OfType<Permanent>().ToList(), effects: null);
            return ValueTask.CompletedTask;
        }
    }
}
