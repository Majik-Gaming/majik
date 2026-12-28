using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Players;

namespace Majik.Core.Simulation;

internal abstract partial record TriggerProgram
{
    internal sealed record WatchedDeathsProgram(WatchDeathsThisTurn Watch, DateTime Created, int X)
        : RepeatingProgram(Created, X)
    {
        internal override int Targets => 0;

        internal override DelayedTriggeredAbility Build(DelayedObjectOperands operands, Player controller, TriggerIdentity? identity)
        {
            var source = operands.Source;
            var text = Watch.SaysWhenever ? "Whenever a watched object dies this turn" : "When the watched object dies this turn";
            return new RepeatingDelayedTriggeredAbility(identity, operands, controller,
                Triggers.OnWatchedDeath(operands.About),
                [new Effect($"{source.Name}: {text}", ctx => Watch.Instruction.Resolve(new EffectContext(ctx, source)))],
                [], prompt: null, interveningIf: null) { Program = this };
        }
    }
}
