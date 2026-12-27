using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Services;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents;

/// <summary>
/// When a bot makes creature tokens that are exiled at the beginning of the next end step (CR 513.1, 603.7b): in its own
/// turn while the attack is ahead, on an opponent's turn to block an attack on it, or in the end step before its own turn,
/// when they last until that turn's (CR 513.2). At any other time they are gone before they can fight.
/// Asked through <see cref="TurnChangePolicy"/>, which both bots use for what does not outlast the turn.
/// </summary>
internal static class BriefTokenPolicy
{
    internal static bool Judges(EffectDef? effect) => effect is EffectDef.CreateCreatureTokens { ExileAtNextEndStep: not null };

    internal static bool ServesNow(GameContext game)
    {
        if (game.CurrentPhase is not { } step) return true;
        if (game.Self == game.ActivePlayer) return step is StepStateType.PreCombatMain or StepStateType.BeginningOfCombat;
        return step switch
        {
            StepStateType.DeclareAttackers => CombatStatus.Of(game.Self) is { } combat
                && CombatStatus.AttackingCreatures(game.Self).Any(attacker => combat.DefendingPlayerOf(attacker) == game.Self),
            // Only the active player comes before the bot: the next turn is its own.
            StepStateType.End => ApnapOrdering.Players(game).TakeWhile(player => player != game.Self).Count() == 1,
            _ => false,
        };
    }
}
