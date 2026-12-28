using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents;

/// <summary>Both bots value a temporary token by the combat it can still serve before its delayed instruction.</summary>
internal static class BriefTokenPolicy
{
    internal static bool Judges(EffectDef? effect) => effect is EffectDef.CreateCreatureTokens { Fate: not null };

    internal static bool ServesNow(GameContext game, EffectDef? effect)
    {
        if (effect is not EffectDef.CreateCreatureTokens { Fate: { } fate } tokens || game.CurrentPhase is not { } step)
            return true;
        if (fate.Timing == TokenFateTiming.YourNextEndStep && game.Self != game.ActivePlayer) return true;
        if (fate.Timing == TokenFateTiming.EndOfCombat && tokens.TappedAndAttacking)
            return game.Combat is { CombatDamageDealt: false, AttackingPlayerId: var attacker } && attacker == game.Self.Id;
        if (game.Self == game.ActivePlayer)
            return game.CanPrepareForCombat && (tokens.TappedAndAttacking || !tokens.EntersTapped
                && !tokens.Keywords.Contains("Defender") && (tokens.GrantedHaste is not null || tokens.Keywords.Contains("Haste")));
        if (tokens.EntersTapped || tokens.TappedAndAttacking) return false;
        return step switch
        {
            StepStateType.DeclareAttackers => CombatStatus.Of(game.Self) is { } combat
                && CombatStatus.AttackingCreatures(game.Self).Any(attacker => combat.DefendingPlayerOf(attacker) == game.Self),
            // Only the active player comes before the bot: the next turn is its own.
            StepStateType.End => ApnapOrdering.Players(game).TakeWhile(player => player != game.Self).Count() == 1,
            _ => false,
        };
    }

    internal static double FiringWorth(EffectDef.CreateCreatureTokens tokens, Player controller, int count, int power, int toughness)
    {
        if (tokens.Fate is { Timing: TokenFateTiming.EndOfCombat } && tokens.TappedAndAttacking)
            return CombatStatus.Of(controller) is { CombatDamageDealt: false, AttackingPlayerId: var attacker } && attacker == controller.Id
                ? count * (double)Math.Max(0, power) : 0;
        return count * (1 + ((double)power + toughness) / 2) * 0.5;
    }

    internal static double? ResolutionWorth(EffectDef effect, EffectContext context) =>
        effect is EffectDef.CreateCreatureTokens { TappedAndAttacking: true, Fate.Timing: TokenFateTiming.EndOfCombat } tokens
            ? FiringWorth(tokens, context.Controller, tokens.Count.Evaluate(context), tokens.Power, tokens.Toughness)
            : null;

    internal static bool MustSacrifice(Permanent permanent, Player controller) =>
        permanent.IsToken && permanent.IsPresentOnBattlefield && controller.Game is { } game
        && game.Services.Triggers.AnyDelayed((permanent, controller),
            static (delayed, state) => Sacrifices(delayed, state.permanent, state.controller));

    internal static bool Sacrifices(DelayedTriggeredAbility delayed, Permanent permanent, Player controller) =>
        permanent.IsToken && delayed.Controller == controller
        && delayed.Program is TriggerProgram.EndOfCombatSacrificeProgram or TriggerProgram.NextEndStepSacrificeProgram
        && delayed.About.Names(permanent);
}
