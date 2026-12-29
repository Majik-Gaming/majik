using Majik.Core.Abilities;
using Majik.Core.Players;

namespace Majik.Core.Simulation;

internal abstract partial record TriggerProgram
{
    /// <summary>Only the Aura incarnation the resolving ability named can cause this firing (CR 400.7, 603.7b–e).</summary>
    internal sealed record SacrificeReanimatedCreatureWhenSourceLeaves()
        : DelayedObjectProgram(default, "When this leaves the battlefield, that creature's controller sacrifices it")
    {
        protected override ITriggerCondition Waits(Player controller, DelayedObjectOperands operands) =>
            Triggers.OnLeavesBattlefield((move, _) => move.ObjectThatLeft == operands.CreationSource.Object);

        protected override async ValueTask Resolve(About about, ResolutionContext ctx)
        {
            if (about.StillThere.SingleOrDefault() is { IsPresentOnBattlefield: true, Controller: { } controller } creature)
                await Primitives.Fx.SacrificeIfYouControlAsync(creature, controller, ctx).ConfigureAwait(false);
        }
    }
}
