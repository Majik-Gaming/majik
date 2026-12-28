using Majik.Core.Abilities;

namespace Majik.Core.Simulation;

internal abstract partial record TriggerProgram
{
    internal sealed record NextEndStepSacrificeProgram(DateTime Created, string Text) : NextEndStepProgram(Created, Text)
    {
        protected override ValueTask Resolve(About about, ResolutionContext ctx) =>
            Primitives.NextEndStep.SacrificeTracked(about, ctx);
    }
}
