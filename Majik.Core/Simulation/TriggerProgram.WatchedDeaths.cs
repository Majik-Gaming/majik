using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Players;

namespace Majik.Core.Simulation;

internal abstract partial record TriggerProgram
{
    /// <param name="Watch">The instruction, and how the line prints it.</param>
    /// <param name="Created">When the watch began: it sees only what happens after that (CR 603.7b).</param>
    /// <param name="X">The X of the spell or ability that made it (CR 107.3).</param>
    /// <param name="Text">What the players read of a firing on the stack.</param>
    internal sealed record WatchedDeathsProgram(WatchDeathsThisTurn Watch, DateTime Created, int X, string Text)
        : RepeatingProgram(Created, X)
    {
        internal override int Targets => 0;

        internal override DelayedTriggeredAbility Build(DelayedObjectOperands operands, Player controller, TriggerIdentity? identity)
        {
            var source = operands.Source;
            return new RepeatingDelayedTriggeredAbility(identity, operands, controller,
                Triggers.OnWatchedDeath(operands.About),
                [new Effect(Text, ctx => Watch.Instruction.Resolve(new EffectContext(ctx, source)))],
                [], prompt: null, interveningIf: null) { Program = this };
        }
    }
}
