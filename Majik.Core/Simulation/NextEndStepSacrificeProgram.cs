using Majik.Core.Abilities;

namespace Majik.Core.Simulation;

internal abstract partial record TriggerProgram
{
    internal sealed record NextEndStepSacrificeProgram(DateTime Created)
        : NextEndStepProgram(Created, "Sacrifice those permanents at the beginning of the next end step")
    {
        protected override ValueTask Resolve(About about, ResolutionContext ctx) =>
            Primitives.NextEndStep.SacrificeTracked(about, ctx);
    }
}
