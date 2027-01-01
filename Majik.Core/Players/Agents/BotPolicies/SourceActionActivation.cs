using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents;

/// <summary>Values a paid return or an ordered tap or untap with protection using the public threats to the source.</summary>
internal static class SourceActionActivation
{
    internal static bool ReturnsForLife(EffectDef effect, IActivatedAbility ability) =>
        effect is EffectDef.ReturnSelfToOwnersHand && BotLifePolicy.ActivationLifePaidBy(ability, null) > 0;

    internal static bool JudgesChange(EffectDef effect) => ProtectiveChange(effect, out _) is not null;

    private static TurnChange? ProtectiveChange(EffectDef effect, out bool tapping)
    {
        tapping = false;
        if (effect is not EffectDef.Instructions { Steps: [var first, var second] }) return null;
        tapping = second is EffectDef.Tap { Who: Affected.ThisObject };
        if (!tapping && first is not EffectDef.Untap { Who: Affected.ThisObject }) return null;
        return TurnChangeRows.Of(tapping ? first : second) is { Who: Affected.ThisObject } change
            && change.Keywords.Any(keyword => keyword is "Hexproof" or "Indestructible" or "Shroud") ? change : null;
    }

    internal static int? Value(ActivatedAbility ability, EffectDef effect, GameContext game, Permanent source,
        Func<Permanent, bool>? givesUp)
    {
        if (RoleAndIncubatorPolicy.Judges(effect, source))
            return RoleAndIncubatorPolicy.Value(ability, source, game);
        if (ReturnsForLife(effect, ability))
        {
            var price = BotLifePolicy.ActivationLifePaidBy(ability, game.Self);
            return source.IsPresentOnBattlefield && !source.IsToken && source.Owner == game.Self
                && !IsPending(ability, source, game)
                && LifePayment.CanPay(game.Self, price) && !LifePayment.IsLethal(game.Self, price)
                && ReturnToHandActivationPolicy.WorthActivating(ability, game.Self, game)
                && (SacrificeSituation.IsDoomed(source) || SacrificeSituation.IsAboutToBeStolen(source, game.Self))
                ? Math.Max(0, SacrificeTradePolicy.Value(source) - price) : 0;
        }

        if (ProtectiveChange(effect, out var tapping) is not { } change) return null;
        if (!source.IsPresentOnBattlefield || source.Controller != game.Self || givesUp?.Invoke(source) == true) return 0;
        if (IsPending(ability, source, game)) return 0;

        var saves = change.Keywords.Any(keyword => !source.HasEffectiveKeyword(keyword) && SacrificeSituation.SavedBy(source, keyword));
        var worth = saves ? SacrificeTradePolicy.Value(source) : 0;
        // One creature untapped is no gain when the price taps blockers the bot needs (CR 509.1a).
        if (!tapping && TapsOnlySpares(ability, game.Self)) worth += UntapWorth.For(game, source, ability.Costs, givesUp);
        if ((change.Power > 0 || change.Toughness > 0)
            && TurnChangePolicy.ServesNow(change, source, game, sorcery: false)
            && (source.IsTapped || game.Combat?.IsAttackingOrBlocking(source) == true))
            worth += change.Power + change.Toughness;
        if (!saves && tapping && !source.IsTapped && game.CurrentPhase == StepStateType.DeclareAttackers
            && UntapWorth.AttackersItCouldBlock(game, source).Any()) return 0;
        return worth;
    }

    // The same ability of the same object waits on the stack: a second price buys nothing.
    internal static bool IsPending(ActivatedAbility ability, Permanent source, GameContext game)
    {
        foreach (var item in game.Stack.ObjectsTopFirst)
            if (item is ActivatedAbility pending && pending.Source == source
                && pending.ActivatedFromId == ability.Id && pending.SourceObject == source.Ref) return true;
        return false;
    }

    private static bool TapsOnlySpares(ActivatedAbility ability, Player payer) =>
        ability.Costs.OfType<TapUntappedPermanentsCost>().All(tap =>
            TapCostPolicy.SpareForResolution(payer, tap.EligibleToTap(payer)).Count >= tap.Requirement.Count);
}
