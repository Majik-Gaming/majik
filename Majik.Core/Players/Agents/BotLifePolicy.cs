using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Game.Activating;

namespace Majik.Core.Players.Agents;

/// <summary>
/// #3925 — a bot's policy, not a rule. CR 119.4 lets a player pay life equal
/// to their life total (<see cref="Rules.LifePayment.CanPay"/> answers that for
/// every seat alike); the player then loses the game (CR 704.5a). A bot does
/// not choose such a payment: the agents filter the engine's offers through
/// <see cref="Refuses"/> where they choose an optional action, and decline a
/// "pay N life" offer through <see cref="RefusesOffer"/>. A payment the bot
/// is made to make (a mandatory cost) never passes through here.
/// </summary>
public static class BotLifePolicy
{
    private static readonly Regex PayLife = new(@"pay (\d+) life", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>The life an offered priority action pays as part of its costs.</summary>
    public static int LifePaidBy(PriorityAction action) => LifePaidBy(action, null);

    private static int LifePaidBy(PriorityAction action, Player? payer) => action switch
    {
        PriorityAction.ActivateAbility a => ActivationLifePaidBy(a.Ability,
            payer ?? (a.Ability.Source as Cards.ICard)?.Controller ?? a.Ability.Controller),
        PriorityAction.CastSpell c => c.PermissionLife + AlternativeLife(c) + (c.AdditionalCosts?.Sum(x => x is ICost cost ? LifeOf(cost, payer) : 0) ?? 0),
        _ => 0,
    };

    /// <summary>True when the bot declines <paramref name="action"/>: its life
    /// payment would take <paramref name="self"/> to 0 or less. The life
    /// counts mandatory damage from a known sacrifice and the Phyrexian pips the payment would pay with life
    /// (<see cref="PhyrexianLifeNeeded"/>, #3885), so a cast the payment
    /// would refuse is never chosen.</summary>
    public static bool Refuses(PriorityAction action, Player self, IEnumerable<Player>? allPlayers = null, Player? activePlayer = null)
    {
        var paid = LifePaidBy(action, self) + action switch
        {
            PriorityAction.CastSpell c => PhyrexianLifeNeeded(c, self, allPlayers, activePlayer),
            PriorityAction.ActivateAbility a => PhyrexianLifeNeeded(a, self),
            _ => 0,
        };
        return Rules.LifePayment.IsLethal(self, paid)
            || self.Game?.Services.Triggers is { HasWatchedDepartures: true } && LosesToFixedSacrifices(action, self, paid);
    }

    private static bool LosesToFixedSacrifices(PriorityAction action, Player self, int paid)
    {
        IEnumerable<object>? costs = action switch
        {
            PriorityAction.ActivateAbility a => a.Ability.Costs,
            PriorityAction.CastSpell c => c.AdditionalCosts,
            _ => null,
        };
        if (costs is null) return false;
        List<Permanent>? spent = null;
        foreach (var cost in costs)
        {
            var leaving = cost switch
            {
                SacrificeSelfCost when action is PriorityAction.ActivateAbility a => a.Ability.Source as Permanent,
                AdditionalCost { CostType: AdditionalCostType.Sacrifice } fixedCost => fixedCost.Permanent,
                SacrificeCreatureCost fixedCreature => fixedCreature.Target,
                _ => null,
            };
            if (leaving is not null) (spent ??= []).Add(leaving);
        }
        return spent is not null && DepartureWatchValue.SacrificeLoses(self, spent, paid);
    }

    /// <summary><see cref="PhyrexianLifeNeeded(PriorityAction.CastSpell, Player, IEnumerable{Player}?)"/>
    /// for an activation cost (CR 107.4f, 602.2b).</summary>
    public static int PhyrexianLifeNeeded(PriorityAction.ActivateAbility activation, Player self)
    {
        ArgumentNullException.ThrowIfNull(activation);
        ArgumentNullException.ThrowIfNull(self);
        var costs = activation.Ability.Costs;
        if (!costs.Any(c => c is ManaCostCost mana && mana.Cost.PhyrexianPips.Count > 0)) return 0;
        var source = activation.Ability.Source as Cards.ICard;
        var total = ActivationTotal.Of(Activatable.Of(activation.Ability), costs, self,
            activation.Targets.Count == 0 ? [] : [activation.Targets]);
        return LifeForPips(total.Mana, total.Spend, self, Payments.TotalCost.SourceSpentBy(costs, source));
    }

    /// <summary>
    /// CR 107.4f, 601.2f-h — the least life the payment of <paramref name="cast"/>'s
    /// total cost pays for its Phyrexian pips: the fewest pips paid with 2 life
    /// each such that the floating mana or the bot's sources pay the rest (the
    /// split auto-pay makes, lethal splits counted). 0 for a cost with no
    /// Phyrexian pip, or when no split can be paid (the offer is then not
    /// made).
    /// </summary>
    public static int PhyrexianLifeNeeded(PriorityAction.CastSpell cast, Player self, IEnumerable<Player>? allPlayers, Player? activePlayer = null)
    {
        ArgumentNullException.ThrowIfNull(cast);
        ArgumentNullException.ThrowIfNull(self);
        ValueObjects.ManaCost total;
        try
        {
            total = CostReduction.TotalCost(cast.Card, self, allPlayers, cast.AlternativeCost, cast.AdditionalCosts, activePlayer: activePlayer);
        }
        catch (InvalidOperationException)
        {
            return 0;
        }
        if (total.PhyrexianPips.Count == 0) return 0;
        return LifeForPips(total, Mana.ManaSpendContext.ForProspectiveCast(cast.Card, self), self, cast.Card);
    }

    private static int LifeForPips(ValueObjects.ManaCost total, Mana.ManaSpendContext spend, Player self, Cards.ICard? exclude)
    {
        var pool = self.SpendablePool(spend);
        var resolver = new Payments.PaymentContext(self, Effects.ContinuousEffectsServiceProvider.Get(self)).Search;
        foreach (var split in total.PhyrexianSplits().OrderBy(x => x.Count))
        {
            var rest = total.PayPhyrexian(split);
            if (pool.CanPay(rest) || resolver.TryAutoSelectSources(self, rest, out _, exclude, spend))
                return 2 * split.Count;
        }
        return 0;
    }

    /// <summary>True when the bot declines a yes/no offer to "pay N life" that
    /// would take <paramref name="self"/> to 0 or less (a shock land).</summary>
    public static bool RefusesOffer(Player self, string? question) =>
        PayLife.Match(question ?? string.Empty) is { Success: true } m
        && Rules.LifePayment.IsLethal(self, int.Parse(m.Groups[1].Value));

    internal static int ActivationLifePaidBy(IActivatedAbility ability, Player? payer)
    {
        var total = 0;
        foreach (var cost in ability.Costs) total += LifeOf(cost, payer);
        return total;
    }

    private static int LifeOf(ICost cost, Player? payer) => cost switch
    {
        AdditionalCost a => a.LifeAmount,
        PayLifeCost p => p.Amount,
        PayLifeForCommanderIdentityCost when payer is not null => PayLifeForCommanderIdentityCost.AmountFor(payer) ?? 0,
        _ => 0,
    };

    private static int AlternativeLife(PriorityAction.CastSpell c) => c.AlternativeCost?.PermissionCost switch
    {
        PrintedAlternativeCost printed => printed.Spec.Life,
        PayLifeEqualToManaValueAlternativeCost => LifeForManaValue(c),
        GraveyardCastAlternativeCost g => g.LifeCost,
        FlashbackAlternativeCost => Game.Casting.CastCosts.FlashbackParts(c.AlternativeCost, c.Card)
            .OfType<PayLifeAdditionalCost>().Sum(part => part.Amount),
        _ => 0,
    };

    // CR 118.9, 202.3 — the mana value is that of the spell being cast: a half, an inset or a back face.
    private static int LifeForManaValue(PriorityAction.CastSpell c)
    {
        var face = c.MdfcBackFace == true && c.Card.Owner is { } owner
            ? CastFaces.BackFace(c.Card, owner)
            : CastFaces.For(c.Card, c.AlternativeCost);
        using var asCast = face is not null && c.Card is Cards.Card card ? card.ReadAsFace(face) : null;
        return PayLifeEqualToManaValueAlternativeCost.LifeAmountFor(c.Card);
    }
}
