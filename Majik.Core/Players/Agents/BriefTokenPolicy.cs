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
public static class BriefTokenPolicy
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
            StepStateType.End => !tokens.Keywords.Contains("Defender") && ApnapOrdering.Players(game).TakeWhile(player => player != game.Self).Count() == 1,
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

    /// <summary>Whether a delayed ability takes this token away before the turn ends (CR 511.2, 513.2): it neither blocks for
    /// its controller in the next turn nor is a loss to them in this one.</summary>
    public static bool LeavesThisTurn(Permanent permanent) =>
        permanent.IsToken && permanent.IsPresentOnBattlefield && permanent.Controller is { Game: { } game }
        && game.Services.Triggers.AnyDelayed((permanent, game), static (delayed, state, triggered) =>
            Takes(delayed, state.permanent) && (triggered || IsDueThisTurn(delayed, state.game)));

    /// <summary>Whether this token is leaving anyway and has no fight left before it goes: giving it up now costs nothing.</summary>
    internal static bool HasServed(Permanent permanent) =>
        LeavesThisTurn(permanent) && permanent.Controller!.Game is { } game && !MayStillFight(permanent, game);

    /// <summary>Whether <paramref name="delayed"/> exiles this token, or makes its controller sacrifice it (CR 701.21a).</summary>
    internal static bool Takes(DelayedTriggeredAbility delayed, Permanent permanent) =>
        permanent.IsToken && delayed.Program switch
        {
            TriggerProgram.DelayedActionProgram action => DelayedCombatValue.WillLeave(permanent, action.Action, delayed.Controller),
            TriggerProgram.NextEndStepExileProgram => true,
            TriggerProgram.NextEndStepSacrificeProgram =>
                delayed.Controller == permanent.Controller,
            _ => false,
        } && delayed.About.Names(permanent);

    // One made in the step it waits for, or after it, waits for the next such step (CR 603.7b).
    private static bool IsDueThisTurn(DelayedTriggeredAbility delayed, Game.Game game) => delayed.Program switch
    {
        TriggerProgram.DelayedActionProgram { Timing: TokenFateTiming.EndOfCombat } =>
            game.CurrentStep < StepStateType.EndOfCombat || AdditionalCombatQueue.CombatAhead(game, game.CurrentStep),
        TriggerProgram.NextEndStepExileProgram { YourStep: true } or TriggerProgram.NextEndStepSacrificeProgram { YourStep: true } =>
            game.CurrentStep < StepStateType.End && game.Services.Effects.ActivePlayer == delayed.Controller,
        _ => game.CurrentStep < StepStateType.End,
    };

    private static bool MayStillFight(Permanent permanent, Game.Game game) => game.Combat is { } combat
        ? !combat.CombatDamageDealt && (!combat.BlockersDeclared || combat.IsAttackingOrBlocking(permanent))
        : AdditionalCombatQueue.CombatAhead(game, game.CurrentStep);
}
