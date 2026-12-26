using Majik.Core.Abilities;
using Majik.Core.Game;
using Majik.Core.Game.Activating;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;

namespace Majik.Core.Rules;

/// <summary>
/// CR 602.2 / 602.5 — whether a player may begin to activate an ability now:
/// whether the source has the ability, where it works and who may activate it
/// (CR 113.6, 602.2), an effect that says it can't be
/// activated (CR 602.5c), its "activate only if" condition and "activate only
/// as a sorcery" (CR 602.5d, 307.1). One answer for the priority offer
/// (<c>PriorityLegalActions</c>, and through it the prompt, auto-pass and the
/// bot's list) and for the dispatch of an activation an agent sends
/// (<see cref="TurnDriver"/>, <c>GameFacade</c>): an activation that is not
/// offered for one of these reasons is refused before anything is chosen or
/// paid. Costs and targets are judged where they are paid and chosen.
/// </summary>
public static class ActivationLegality
{
    private static readonly ActionValidator Validator = new();

    /// <summary>CR 601.2f, 602.2b. The price of an activation with no announced targets or X, for decisions before activation.</summary>
    public static ManaCost PreviewManaCost(IActivatedAbility ability, Player activator) =>
        ActivationTotal.Of(Activatable.Of(ability), ability.Costs, activator, []).Mana;

    /// <summary>CR 307.1 / 117.1a — <paramref name="player"/> could cast a
    /// sorcery now: their own main phase, with the stack empty.</summary>
    public static bool SorceryWindow(GameContext ctx, Player player)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return ctx.CurrentPhase is { } phase
            && phase.IsMain()
            && ReferenceEquals(ctx.ActivePlayer, player)
            && ctx.Stack.Count == 0;
    }

    /// <summary>The verdict for <paramref name="player"/> activating
    /// <paramref name="ability"/> at this point of <paramref name="ctx"/>.</summary>
    public static ValidationResult Check(IActivatedAbility ability, Player player, GameContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ability);
        ArgumentNullException.ThrowIfNull(player);
        var verdict = Validator.ValidateAction(
            new ActivateAbilityAction(ability, player, SorceryWindow(ctx, player)) { Game = ctx });
        // CR 602.5b — "activate only once each turn".
        if (verdict.IsValid && ability is ActivatedAbility once && once.IsUsedUpOnTurn(ctx.TurnNumber))
        {
            return ValidationResult.Invalid(
                $"{(ability.Source as Cards.ICard)?.Name ?? "That"}'s ability: activate only once each turn",
                new RuleViolation("602.5b", "activate-only-once-each-turn"));
        }
        return verdict;
    }
}
