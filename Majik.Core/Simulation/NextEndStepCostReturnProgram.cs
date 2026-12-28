using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Primitives;
using Majik.Core.Zones;

namespace Majik.Core.Simulation;

internal abstract partial record TriggerProgram
{
    // CR 400.7j, 603.7c: the cost's result and its destination are fixed before the activation resolves.
    internal sealed record NextEndStepCostReturnProgram(DateTime Created, ZoneType Expected, ReturnedUnder Under)
        : NextEndStepProgram(Created, "Return the sacrificed card to the battlefield")
    {
        protected override ValueTask Resolve(DelayedObjectOperands operands, ResolutionContext ctx) =>
            ExileAndReturn.ReturnTracked(operands.About, ctx, Expected, Under, false, null);
    }
}
