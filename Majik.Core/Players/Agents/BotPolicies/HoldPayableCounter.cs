using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Rules;
using Majik.Core.Spells;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Save a pure tax when no opponent's spell would be countered or worth making them spend mana on
/// (CR 118.12a, 701.6a). An independent rider has its own value.</summary>
internal sealed class HoldPayableCounter() : CastHold(51, 36)
{
    internal override bool Holds(ref CastHoldQuestion cast)
    {
        if (TargetEffect.PrintedEffect(cast.Card) is not EffectDef.MayPay) return false;
        if (cast.Definition is not { Effect: EffectDef.MayPay
            {
                Form: EffectDef.PaymentForm.Unless, Then: null, Price: var price,
                Who: Affected.StackTargetController payer, Otherwise: EffectDef.CounterSpell counter,
            } } definition
            || counter.Slot != payer.Slot || (uint)counter.Slot >= definition.TargetRequests.Count)
            return false;

        var game = cast.Game;
        var caster = cast.Self;
        int? x = null;
        if (price is CostDef.CountedMana { Amount: QuantityDef.X })
        {
            x = AimedByXPolicy.FindX(game, cast.Card, definition, cast.Alternative, cast.Additional, null, _ => true);
            if (x is null) return true;
        }
        var chooser = new TargetChooser(caster, cast.Card, SourceIsSpell: true);
        var candidates = TargetEvaluator.Candidates(definition.TargetRequests[counter.Slot].Spec, game, chooser);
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
}
