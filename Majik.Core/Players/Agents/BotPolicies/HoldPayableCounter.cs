using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Rules;
using Majik.Core.Spells;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Save a tax when no opponent's spell would be countered or worth making them spend mana on
/// (CR 118.12a, 701.6a). A rider that is worth a card by itself, such as a draw, lets it be cast anyway. Scry and life
/// are not: a payable tax with one of those waits too.</summary>
internal sealed class HoldPayableCounter() : CastHold(51, 36)
{
    internal override bool Holds(ref CastHoldQuestion cast) =>
        PaymentOf(TargetEffect.PrintedEffect(cast.Card)) is not null
        && cast.Definition is { } definition && Holds(cast, definition);

    // CR 700.2c — a mode's spell definition has its own target slots. Reuse the mode's public target pools.
    internal static bool Holds(CastHoldQuestion cast, SpellDefinition definition, int? x = null,
        IReadOnlyList<IReadOnlyList<object>>? pools = null)
    {
        if (PaymentOf(definition.Effect) is not
            {
                Price: var price, Who: Affected.StackTargetController payer, Otherwise: EffectDef.CounterSpell counter,
            }
            || counter.Slot != payer.Slot || (uint)counter.Slot >= definition.TargetRequests.Count
            || HasRiderWorthACard(definition.Effect, cast.Self, cast.Card))
            return false;

        var game = cast.Game;
        var caster = cast.Self;
        if (x is null && price is CostDef.CountedMana { Amount: QuantityDef.X })
        {
            x = AimedByXPolicy.FindX(game, cast.Card, definition, cast.Alternative, cast.Additional, null, _ => true);
            if (x is null) return true;
        }
        var candidates = pools is null
            ? TargetEvaluator.Candidates(definition.TargetRequests[counter.Slot].Spec, game,
                new TargetChooser(caster, cast.Card, SourceIsSpell: true))
            : pools[counter.Slot];
        foreach (var candidate in candidates)
        {
            if (candidate is not ISpell spell || spell.Controller == caster || caster.Game?.AreOpponents(caster.Id, spell.Controller.Id) == false
                || !CounterRules.CanBeCountered(spell)) continue;
            var mana = price.ForecastResolutionMana(caster, cast.Card, spell, x);
            if (mana is null) return false;
            if (!CounterPaymentPolicy.KeepsFromCounter(spell, mana.CheapestTotal)) return false;
            if (mana.CheapestTotal == 0) continue;
            var available = new ManaAvailability(PaymentContext.For(spell.Controller), static ability =>
                ability.Source is Permanent { IsPresentOnBattlefield: true }
                && (!ability.CostSacrificesOrDiscards || ability.CostSacrificesOnlyItsSource));
            if (available.CanPayWithAnySource(mana, ManaSpendContext.None) == ManaAffordability.Impossible)
                return false;
            // Trading one card for a substantial spend can deny the opponent the rest of this turn's mana.
            if (mana.CheapestTotal >= 3 && mana.CheapestTotal >= available.Potential
                && mana.CheapestTotal > SpellManaValue.Of(cast.Card)) return false;
        }
        return true;
    }

    /// <summary>The payment of a counter that asks for one, first or alone among the spell's instructions.</summary>
    internal static EffectDef.MayPay? PaymentOf(EffectDef? effect) =>
        (effect is EffectDef.Sequence { Steps: [var first, ..] } ? first : effect) is EffectDef.MayPay
        {
            Form: EffectDef.PaymentForm.Unless, Then: null, Otherwise: EffectDef.CounterSpell,
        } payment ? payment : null;

    // The rider resolves whether or not the price is paid (CR 608.2c).
    private static bool HasRiderWorthACard(EffectDef? effect, Player caster, ICard card)
    {
        if (effect is not EffectDef.Sequence { Steps: var steps }) return false;
        for (var i = 1; i < steps.Count; i++)
        {
            var step = steps[i];
            if (step is EffectDef.Conditional { Condition: { AsksOnlyPlayers: true } condition } conditional)
            {
                if (card is not Card spell || !condition.HoldsFor(caster, spell)) continue;
                step = conditional.Then;
            }
            if (step is not (EffectDef.LibraryLook or EffectDef.GainLife)) return true;
        }
        return false;
    }
}
