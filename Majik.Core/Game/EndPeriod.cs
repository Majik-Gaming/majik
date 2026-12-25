using Majik.Core.Abilities;
using Majik.Core.Services;
using Majik.Core.Spells;
using Majik.Core.StateMachine;
using Majik.Core.Zones;

namespace Majik.Core.Game;

/// <summary>What an effect ends early (CR 725).</summary>
public enum EndedPeriod
{
    /// <summary>CR 725.1 — the turn.</summary>
    Turn,
    /// <summary>CR 725.2 — the combat phase.</summary>
    CombatPhase,
}

/// <summary>
/// CR 725 — the one operation for "end the turn" and "end the combat phase". Run from a resolving
/// effect: it drops the waiting triggers, exiles the stack with the resolving object and checks
/// state-based actions (steps a to c), then leaves <see cref="Game.PeriodEnding"/> set. The effect
/// finishes its instructions (CR 608.2c); the priority round then ends without offering priority and
/// the turn skips ahead (<see cref="TurnDriver"/>, steps d to f).
/// </summary>
internal static class EndPeriod
{
    internal static async ValueTask RunAsync(ResolutionContext ctx, EndedPeriod period)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (ctx.Controller?.Game is not { } game) return;

        // CR 725.2g — outside a combat phase, or once it was ended, there is no combat phase to end: nothing happens.
        if (period == EndedPeriod.CombatPhase && !IsCombatPhase(ctx)) return;

        var services = game.Services;
        // CR 725.1a, 725.2a — what triggered before this began and waits never goes on the stack.
        services.Triggers.ForgetWaitingTriggers();
        // CR 725.1b, 725.2b.
        ExileTheStack(services.Stack, services.Zones);
        game.PeriodEnding = period;
        // CR 725.1c, 725.2c — no priority and no triggers put on the stack.
        await services.StateBasedActions.CheckStateBasedActionsAsync(game.Players, ctx.Ct).ConfigureAwait(false);
    }

    /// <summary>Whether there is a combat phase to end: it is one, and neither it nor the turn was ended already.</summary>
    internal static bool IsCombatPhase(ResolutionContext ctx) =>
        ctx.Controller?.Game is { PeriodEnding: null } && ctx.Game?.CurrentPhase?.ToPhaseStateType() == PhaseStateType.Combat;

    // CR 725.1b — a copy of a spell and an ability are not cards: they cease to exist (CR 704.5e).
    private static void ExileTheStack(Stack.Stack stack, ZoneService zones)
    {
        var cards = stack.RemoveEverything();
        using var together = zones.Simultaneously();
        foreach (var spell in cards)
        {
            // CR 800.4a — a card that left the game with its owner goes nowhere.
            if (spell.Card is { Zone: ZoneType.Stack, Owner: { } owner } card)
                zones.MoveCard(card, ZoneType.Stack, ZoneType.Exile, owner);
        }
    }
}
