using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;

namespace Majik.Core.Game.Casting;

/// <summary>CR 107.3, 601.2b/f: size X using the same locked total and
/// resource conflicts that the cast offer and payment use.</summary>
internal static class SharedPaymentX
{
    internal static bool TryLargest(ICard card, Player caster, GameContext game, SpellDefinition definition,
        IAlternativeCost? alternative, IReadOnlyList<IAdditionalCost> additional, out int? largest,
        int maximum = int.MaxValue, bool forBot = false, Func<int, bool>? fits = null)
    {
        largest = null;
        var kinds = TotalCostPayments.KindsOn(card, caster);
        var assist = Assist.Has(card);
        // The existing convoke-only announcement and the bots' reserve policy
        // already handle their own X. Size casts that use the other payments here.
        if (!assist && kinds.All(kind => kind.PaysItsColours)) return false;

        var mana = new ManaAvailability(PaymentContext.For(caster), forBot && assist ? BotManaPolicy.MayTapOrSpend : null);
        var trial = new CastProposal { Caster = caster, Card = card, Definition = definition, Alternative = alternative };
        Func<Player, bool>? useHelper = forBot && assist ? helper => AssistPolicy.CanCountOn(helper, trial, game) : null;
        long capacity = (long)mana.Potential + kinds.Sum(kind => kind.Candidates(card, caster).Count);
        if (assist)
        {
            var mostHelp = 0;
            foreach (var helper in game.AllPlayers)
                if (helper != caster && helper.IsInGame && useHelper?.Invoke(helper) != false)
                    mostHelp = Math.Max(mostHelp,
                        new ManaAvailability(PaymentContext.For(helper), forBot ? BotManaPolicy.MayTapOrSpend : null).Potential);
            capacity += mostHelp;
        }

        capacity += CostReduction.XTheDiscountsPay(x => Total(x).Mana);

        var context = new CastDryContext(game, mana, null);
        for (var x = (int)Math.Min(maximum, capacity); x >= 0; x--)
        {
            if (fits?.Invoke(x) == false || !CostReduction.IsXAllowed(card, caster, x, alternative)) continue;
            var total = Total(x);
            if (ActivateManaAbilities.CanPay(trial, context, total, useHelper: useHelper))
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
