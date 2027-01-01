using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Rules;

namespace Majik.Core.Players.Agents;

/// <summary>What a damage sentence takes when it is more than one fixed group: two amounts at once, a counted amount, or
/// the group of a player it targets (CR 608.2f, 608.2h). Each is one damage event, weighed by
/// <see cref="GroupDamageWorth.Weigh"/> with one walk of the board.</summary>
internal static class SweepForecast
{
    // CR 105.1: a color count is at most five.
    private const int Colors = 5;

    /// <summary>The value of a cast, with the choice that earns it: X, or the number of colors to spend.</summary>
    internal readonly record struct Forecast(int Value, int Choice);

    internal static bool NamesAPlayersGroup(EffectDef? effect) =>
        effect is EffectDef.DealDamage { Recipient: Affected.ControlledByTarget };

    /// <summary>The best cast of this spell now, or null for a spell this does not judge. A spell that also deals damage to
    /// a target it names is judged by the target, not held.</summary>
    internal static Forecast? OfCast(SpellDefinition spell, GameContext game, ICard source, IAlternativeCost? alternative = null)
    {
        switch (spell.Effect)
        {
            case EffectDef.DealDamage damage when NamesAPlayersGroup(damage):
            {
                var best = int.MinValue;
                foreach (var seat in game.AllPlayers)
                    if (!seat.HasLost && ContextOpponents.AreOpposed(game.Self, seat))
                        best = Math.Max(best, OfNamed(damage, game, source, seat));
                return new(best, 0);
            }
            case EffectDef.DealDamageTogether { First.Recipient: Affected.Each, Second.Recipient: Affected.Each } both:
            {
                var largest = both.ReadsAnnouncedX
                    ? BotPolicies.EngineXChoice.LargestX(game, source, alternative) : 0;
                var best = new Forecast(int.MinValue, 0);
                for (var x = 0; x <= largest; x++)
                {
                    if (Of(both.First, x) is not { } first || Of(both.Second, x) is not { } second) return null;
                    // One source dealing one object damage twice is one hit of the sum (CR 120.4, 608.2f).
                    var hits = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
                    foreach (var (target, amount) in Struck(both.First, first, game, source).Concat(Struck(both.Second, second, game, source)))
                        hits[target] = hits.GetValueOrDefault(target) + amount;
                    var value = GroupDamageWorth.Weigh(game, source, hits.Select(static hit => (hit.Key, hit.Value)));
                    if (value > best.Value) best = new(value, x);
                }
                return best;

                int? Of(EffectDef.DealDamage part, int x) =>
                    part.Amount == QuantityDef.AnnouncedX ? x : part.Amount.Printed;
            }
            case EffectDef.WhereX { Then: EffectDef.DealDamage { Recipient: Affected.Each } hit } counted:
            {
                if (counted.Amount is QuantityDef.CastManaSpent.Colors)
                    return ByColors(hit, game, source, alternative);
                return AmountForecast.For(counted.Amount, game.Self, source as Card) is { } amount
                    ? new(GroupDamageWorth.Weigh(game, source, Struck(hit, amount, game, source)), 0) : null;
            }
            case EffectDef.Instructions
                { Steps: [EffectDef.Destroy { Who: Affected.Each destroyed }, EffectDef.WhereX { Then: EffectDef.DealDamage { Recipient: Affected.Each } hit } after] }:
                return AfterDestroying(destroyed, after.Amount, hit, game, source);
            default:
                return null;
        }
    }

    /// <summary>The colors of mana to spend on a "converge" sweep, or null for any other spell (CR 601.2g-h).</summary>
    internal static int? ColorsWanted(SpellDefinition spell, GameContext game, Card source) =>
        spell.Effect is EffectDef.WhereX { Amount: QuantityDef.CastManaSpent.Colors, Then: EffectDef.DealDamage { Recipient: Affected.Each } hit }
            ? ByColors(hit, game, source, null).Choice : null;

    /// <summary>What the damage takes if <paramref name="named"/>, a player or a planeswalker, is its target.</summary>
    internal static int OfNamed(EffectDef.DealDamage damage, GameContext game, ICard source, object named) =>
        damage is { Recipient: Affected.ControlledByTarget held, Amount.Printed: { } amount } && ControllerOf(named) is { } player
            ? GroupDamageWorth.Weigh(game, source, Held(held, player).Select(permanent => ((object)permanent, amount)))
            : 0;

    internal static Player? ControllerOf(object named) => named as Player ?? (named as Permanent)?.Controller;

    internal static IEnumerable<Permanent> Held(Affected.ControlledByTarget held, Player player) =>
        player.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(permanent => held.Group.Includes(permanent, player) && !SacrificeSituation.IsDoomed(permanent));

    private static Forecast ByColors(EffectDef.DealDamage hit, GameContext game, ICard source, IAlternativeCost? alternative)
    {
        var caster = game.Self;
        var price = TotalCost.ForCast(source, caster, game.AllPlayers, alternative, activePlayer: game.ActivePlayer);
        var context = PaymentContext.For(caster);
        var wish = new PaymentPreference(PaymentMeasure.Colors);
        var best = new Forecast(int.MinValue, 0);
        var last = -1;
        for (var cap = 1; cap <= Colors; cap++)
        {
            var count = Payment.Propose(price, context, null, out _, wish, cap) is { } plan ? wish.Count(plan) : 0;
            if (count == last) continue;
            last = count;
            var value = GroupDamageWorth.Weigh(game, source, Struck(hit, count, game, source));
            if (value > best.Value) best = new(value, count);
        }
        return best;
    }

    // The permanents destroyed first are gone when the damage is counted and dealt (CR 608.2c, 702.12b).
    private static Forecast? AfterDestroying(Affected.Each destroyed, QuantityDef counted, EffectDef.DealDamage hit,
        GameContext game, ICard source)
    {
        if (AmountForecast.For(counted, game.Self, source as Card) is not { } already) return null;
        var gone = new HashSet<Permanent>(ReferenceEqualityComparer.Instance);
        var value = 0;
        var artifacts = 0;
        foreach (var permanent in Members(destroyed, game, source))
        {
            if (Combat.CombatAbilities.HasIndestructible(permanent) || SacrificeSituation.IsDoomed(permanent)) continue;
            gone.Add(permanent);
            if (CurrentCharacteristics.HasType(permanent, Cards.Types.CardType.Artifact)) artifacts++;
            var worth = GroupDamageWorth.Loss(permanent);
            value += permanent.Controller is { } controller && ContextOpponents.AreOpposed(game.Self, controller) ? worth : -worth;
        }
        var amount = counted is QuantityDef.TurnCount { Fact: QuantityDef.TurnFact.ArtifactsPutIntoGraveyards }
            ? already + artifacts : already;
        return new(GroupDamageWorth.Weigh(game, source,
            Struck(hit, amount, game, source).Where(struck => struck.Target is not Permanent permanent || !gone.Contains(permanent)),
            price: -value), 0);
    }

    private static IEnumerable<Permanent> Members(Affected.Each group, GameContext game, ICard source) =>
        game.AllPlayers.SelectMany(static player => player.Zones.Battlefield.CardsView.OfType<Permanent>())
            .Where(permanent => group.Includes(permanent, game.Self, source as Permanent));

    private static IEnumerable<(object Target, int Amount)> Struck(EffectDef.DealDamage part, int amount, GameContext game,
        ICard source)
    {
        foreach (var permanent in Members((Affected.Each)part.Recipient!, game, source))
            if (!SacrificeSituation.IsDoomed(permanent))
                yield return (permanent, part.AmountTo(permanent, amount));
        foreach (var seat in game.AllPlayers)
            if (!seat.HasLost && part.Players switch
            {
                DamagedPlayers.Each => true,
                DamagedPlayers.You => seat == game.Self,
                DamagedPlayers.Opponents => ContextOpponents.AreOpposed(game.Self, seat),
                _ => false,
            })
                yield return (seat, amount);
    }
}
