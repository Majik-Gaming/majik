using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents;

/// <summary>
/// When a bot activates "[this] becomes a copy of target X until end of turn", shared by every bot. The copy ends at
/// cleanup, so it is made only where it fights better: before the source can attack or block, of a creature of the bot's
/// own that is bigger than the source now is, and not again while one is on the stack. A second legendary permanent of a
/// name is not made (CR 704.5j).
/// </summary>
public static class CopyActivationPolicy
{
    /// <summary>Whether this policy judges <paramref name="ability"/>.</summary>
    public static bool Judges(IActivatedAbility ability) =>
        ability is ActivatedAbility { Definition: ActivatedAbilityDef { Effect: EffectDef.BecomeCopy }, Source: Permanent };

    /// <summary>False when <paramref name="ability"/> is judged here and is not worth activating now.</summary>
    public static bool WorthActivating(IActivatedAbility ability, GameContext game)
    {
        ArgumentNullException.ThrowIfNull(ability);
        ArgumentNullException.ThrowIfNull(game);
        if (!Judges(ability)) return true;
        var source = (Permanent)ability.Source;
        if (source.IsTapped || game.Stack.GetAll().Any(o => o is ActivatedAbility pending && ReferenceEquals(pending.Source, source)))
            return false;
        var mine = game.Self == game.ActivePlayer;
        var attacks = mine && game.CurrentPhase is StepStateType.PreCombatMain or StepStateType.BeginningOfCombat
            && !source.HasSummoningSickness;
        if (!attacks && (mine || game.CurrentPhase != StepStateType.DeclareAttackers)) return false;
        var except = ((EffectDef.BecomeCopy)((ActivatedAbilityDef)((ActivatedAbility)ability).Definition!).Effect).Except;
        var keepsOwnName = except is { Name: not null } || except?.RemoveSupertypes.Any(s => s == CardSupertype.Legendary) == true;
        var now = Fighting(source);
        return game.Self.Zones.Battlefield.GetCards().OfType<Permanent>().Any(other => !ReferenceEquals(other, source)
            && Fighting(other) > now && (keepsOwnName || !other.HasSupertype(CardSupertype.Legendary)));
    }

    /// <summary>What a target is worth to <paramref name="self"/> as the object to copy, or null for any other effect.</summary>
    public static double? WorthOfACopy(EffectDef? effect, object candidate, Player self)
    {
        if (effect is not EffectDef.BecomeCopy || candidate is not Permanent permanent) return null;
        return ReferenceEquals(permanent.Controller, self) ? Fighting(permanent) : -1;
    }

    private static int Fighting(Permanent permanent) => permanent.IsEffectivelyCreature()
        ? 2 * Math.Max(0, permanent.GetEffectivePower()) + permanent.GetEffectiveToughness()
        : 0;
}
