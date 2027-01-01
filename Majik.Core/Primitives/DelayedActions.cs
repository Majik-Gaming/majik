using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Simulation;

namespace Majik.Core.Primitives;

/// <summary>Registers one delayed ability for one instruction, regardless of the number of objects (CR 603.7).</summary>
internal static class DelayedActions
{
    internal static void Schedule(ResolutionContext ctx, ICard source, Player controller, About about,
        TokenFateAction action, TokenFateTiming timing, string text, TriggerManager? triggers = null)
    {
        if (!controller.IsInGame) return;
        triggers = ResolvingGame.Triggers(ctx, triggers)
            ?? throw new InvalidOperationException("A delayed object instruction requires a resolving game.");
        var created = LogicalClockScope.Current.NextTimestamp();
        TriggerProgram.DelayedObjectProgram program = (timing, action) switch
        {
            (TokenFateTiming.EndOfCombat, TokenFateAction.Exile) => new TriggerProgram.EndOfCombatExileProgram(created, text),
            (TokenFateTiming.EndOfCombat, TokenFateAction.Sacrifice) => new TriggerProgram.EndOfCombatSacrificeProgram(created, text),
            (_, TokenFateAction.Exile) => new TriggerProgram.NextEndStepExileProgram(created, text, timing == TokenFateTiming.YourNextEndStep),
            (_, TokenFateAction.Sacrifice) => new TriggerProgram.NextEndStepSacrificeProgram(created, text, timing == TokenFateTiming.YourNextEndStep),
            _ => new TriggerProgram.DelayedActionProgram(created, text, action, timing),
        };
        triggers.RegisterDelayed(program.Build(DelayedObjectOperands.Capture(ctx, source, about), controller, identity: null));
    }
}
