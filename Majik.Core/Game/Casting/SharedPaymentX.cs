using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Payments;
using Majik.Core.Players;

namespace Majik.Core.Game.Casting;

/// <summary>CR 107.3, 601.2b/f: size X using the same locked total and
/// resource conflicts that the cast offer and payment use.</summary>
internal static class SharedPaymentX
{
    internal static bool TryLargest(ICard card, Player caster, GameContext game, SpellDefinition definition,
        IAlternativeCost? alternative, IReadOnlyList<IAdditionalCost> additional, out int? largest,
        int maximum = int.MaxValue, bool allowAssist = true)
    {
        largest = null;
        var kinds = TotalCostPayments.KindsOn(card, caster);
        var assist = allowAssist && Assist.Has(card);
        // The existing convoke-only announcement and the bots' reserve policy
        // already handle their own X. Size casts that use the other payments here.
        if (!assist && kinds.All(kind => kind.PaysItsColours)) return false;

        var mana = new ManaAvailability(PaymentContext.For(caster));
        long capacity = (long)mana.Potential + kinds.Sum(kind => kind.Candidates(card, caster).Count);
        if (assist)
        {
            var mostHelp = 0;
            foreach (var helper in game.AllPlayers)
                if (helper != caster && helper.IsInGame)
                    mostHelp = Math.Max(mostHelp, new ManaAvailability(PaymentContext.For(helper)).Potential);
            capacity += mostHelp;
        }

        capacity += CostReduction.XTheDiscountsPay(x => Total(x).Mana);

        var context = new CastDryContext(game, mana, null);
        var trial = new CastProposal { Caster = caster, Card = card, Definition = definition, Alternative = alternative };
        for (var x = (int)Math.Min(maximum, capacity); x >= 0; x--)
        {
            if (!CostReduction.IsXAllowed(card, caster, x, alternative)) continue;
            var total = Total(x);
            if (ActivateManaAbilities.CanPay(trial, context, total, allowAssist))
            {
                if (!mana.StoppedAtSearchLimit) largest = x;
                break;
            }
            if (mana.StoppedAtSearchLimit) break;
        }
        return true;

        TotalCost Total(int x) =>
            TotalCost.ForCast(card, caster, game.AllPlayers, alternative, additional, x: x, activePlayer: game.ActivePlayer);
    }
}
