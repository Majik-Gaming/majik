using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;

namespace Majik.Core.Primitives;

internal static class NextEndStep
{
    /// <summary>
    /// CR 513.1–2, 603.7b–c: return the exact battlefield object at the next end step that begins.
    /// It may be on a later turn if this end step has begun or is skipped.
    /// </summary>
    internal static void ReturnToCommand(ResolutionContext ctx, ICard source, TriggeringObject permanent)
    {
        var triggers = ResolvingGame.Triggers(ctx, null)
            ?? throw new InvalidOperationException("Creating a delayed return requires a resolving game.");
        var program = new TriggerProgram.NextEndStepCommandReturnProgram(LogicalClockScope.Current.NextTimestamp(),
            "Return the permanent to its owner's command zone");
        var operands = DelayedObjectOperands.Capture(ctx, source, About.Objects(permanent));
        triggers.RegisterDelayed(program.Build(operands, ctx.Controller, identity: null));
    }

    // CR 603.7a–e. One registration for the instruction; use the identities from its committed entry batch.
    internal static void Exile(ResolutionContext ctx, ICard source, Player controller, TokenFactory.TokenBatchResult batch)
    {
        // CR 800.4a: a player may have left while the replacement order was being chosen.
        if (!controller.IsInGame) return;
        var triggers = ResolvingGame.Triggers(ctx, null)
            ?? throw new InvalidOperationException("Creating a delayed exile requires a resolving game.");
        var program = new TriggerProgram.NextEndStepExileProgram(LogicalClockScope.Current.NextTimestamp(),
            "Exile the tokens at the beginning of the next end step");
        var about = About.Objects(batch.Entrants.Select(entry => new TriggeringObject(entry.Card, entry.Object)));
        triggers.RegisterDelayed(program.Build(DelayedObjectOperands.Capture(ctx, source, about), controller, identity: null));
    }

    // CR 400.7, 603.7c. The move uses the owner's zone and the ordinary replacement pipeline.
    internal static async ValueTask ReturnTrackedToCommand(About about, ResolutionContext ctx)
    {
        if (about.StillThere.SingleOrDefault() is not { IsPresentOnBattlefield: true } card) return;
        var zones = ResolvingGame.Zones(ctx, null)
            ?? throw new InvalidOperationException("Resolving a delayed return requires a resolving game.");
        await zones.MoveCardAsync(card, ZoneType.Battlefield, ZoneType.Command, ctx).ConfigureAwait(false);
    }
}
