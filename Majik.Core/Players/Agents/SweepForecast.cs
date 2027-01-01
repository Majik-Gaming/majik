using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Rules;
using Majik.Core.Targeting;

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
    internal static Forecast? OfCast(SpellDefinition spell, GameContext game, ICard source, IAlternativeCost? alternative = null) =>
        spell.Effect is EffectDef.DealDamage { Recipient: Affected.ControlledByTarget { Slot: var slot } } damage
            && slot < spell.TargetRequests.Count
            ? OfPlayersGroup(damage, game, source, spell.TargetRequests[slot].Spec)
            : spell.Effect?.ForecastSweep(game, source, alternative);

    // The best opponent this may target with damage to a player's group (CR 115.1).
    private static Forecast OfPlayersGroup(EffectDef.DealDamage damage, GameContext game, ICard source, TargetSpec spec)
    {
        var best = int.MinValue;
        foreach (var named in TargetEvaluator.Candidates(spec, game, new TargetChooser(game.Self, source, SourceIsSpell: true)))
            if (ControllerOf(named) is { } player && ContextOpponents.AreOpposed(game.Self, player))
                best = Math.Max(best, OfNamed(damage, damage.DamageSentenceSlot!.Value, game, source, named));
        return new(best, 0);
    }

    /// <summary>Two groups hit at once, at the best X that can be paid (CR 107.3a).</summary>
    internal static Forecast? OfTwoAmounts(EffectDef.DealDamageTogether both, GameContext game, ICard source,
        IAlternativeCost? alternative)
    {
        // One source dealing one object damage twice is one hit of the sum (CR 120.4, 608.2f).
        var struck = new Dictionary<object, (int Times, int Plus)>(ReferenceEqualityComparer.Instance);
        if (!Gather(both.First) || !Gather(both.Second)) return null;
        var largest = both.ReadsAnnouncedX ? BotPolicies.EngineXChoice.LargestX(game, source, alternative) : 0;
        var best = new Forecast(int.MinValue, 0);
        foreach (var x in Turning(struck, largest, game, source))
            if (Weigh(struck, x, game, source) is var value && value > best.Value) best = new(value, x);
        return best;

        bool Gather(EffectDef.DealDamage part)
        {
            var announced = part.Amount == QuantityDef.AnnouncedX;
            if (!announced && part.Amount.Printed is null) return false;
            foreach (var (target, amount) in Struck(part, announced ? 1 : part.Amount.Printed!.Value, game, source))
            {
                var (times, plus) = struck.GetValueOrDefault(target);
                struck[target] = announced ? (times + amount, plus) : (times, plus + amount);
            }
            return true;
        }
    }

    private static int Weigh(Dictionary<object, (int Times, int Plus)> struck, int number, GameContext game, ICard source) =>
        GroupDamageWorth.Weigh(game, source, struck.Select(hit => (hit.Key, hit.Value.Times * number + hit.Value.Plus)));

    // The numbers up to the most at which another permanent falls, and 0: between two of them nothing changes. A player's
    // life, or something that changes the damage, asks for every number.
    private static SortedSet<int> Turning(Dictionary<object, (int Times, int Plus)> struck, int most, GameContext game, ICard source)
    {
        var numbers = new SortedSet<int> { 0 };
        var every = GroupDamageWorth.MayChange(game.Self.Game?.Services.Replacements, game.Self);
        var deathtouch = DamageSourceInfo.Of(source).Deathtouch;
        foreach (var (target, (times, plus)) in struck)
        {
            if (every) break;
            if (times == 0) continue;
            if (target is not Permanent permanent) every = true;
            else if (GroupDamageWorth.Needed(permanent, deathtouch) is { } needs
                && Math.Max(0, (needs - plus + times - 1) / times) is var number && number <= most) numbers.Add(number);
        }
        if (every) numbers.UnionWith(Enumerable.Range(0, most + 1));
        return numbers;
    }

    /// <summary>A group dealt an amount counted as the spell resolves (CR 608.2h).</summary>
    internal static Forecast? OfCounted(QuantityDef counted, EffectDef.DealDamage hit, GameContext game, ICard source,
        IAlternativeCost? alternative)
    {
        if (counted is QuantityDef.CastManaSpent.Colors) return ByColors(hit, game, source, alternative, onlyAGain: true);
        return AmountForecast.For(counted, game.Self, source as Card) is { } amount
            ? new(GroupDamageWorth.Weigh(game, source, Struck(hit, amount, game, source)), 0) : null;
    }

    /// <summary>The colors of mana to spend on a "converge" sweep, or null for any other spell (CR 601.2g-h).</summary>
    internal static int? ColorsWanted(SpellDefinition spell, GameContext game, Card source) =>
        spell.Effect is EffectDef.WhereX { Amount: QuantityDef.CastManaSpent.Colors, Then: EffectDef.DealDamage { Recipient: Affected.Each } hit }
            && ByColors(hit, game, source, null, onlyAGain: false) is { Choice: > 0 and var colors } ? colors : null;

    /// <summary>What the sentence takes if <paramref name="named"/>, a player or a planeswalker, is its target in this
    /// slot: that player's group, and the target itself where the other amount names it. The choice to cast and the choice
    /// of the target are this one number.</summary>
    internal static int OfNamed(EffectDef effect, int slot, GameContext game, ICard source, object named)
    {
        if (ControllerOf(named) is not { } player) return 0;
        if (effect is EffectDef.DealDamage { Recipient: Affected.ControlledByTarget alone, Amount.Printed: { } amount })
            return GroupDamageWorth.Weigh(game, source, Held(alone, player).Select(permanent => ((object)permanent, amount)));
        if (effect is not EffectDef.DealDamageTogether
            {
                First: { Recipient: Affected.Target { Slot: var aimed }, Amount.Printed: { } direct },
                Second: { Recipient: Affected.ControlledByTarget held, Amount.Printed: { } each },
            }) return 0;
        var struck = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        foreach (var permanent in Held(held, player)) struck[permanent] = each;
        if (aimed == slot) struck[named] = struck.GetValueOrDefault(named) + direct;
        return GroupDamageWorth.Weigh(game, source, struck.Select(static hit => (hit.Key, hit.Value)));
    }

    /// <summary>Whether the target in this slot names the player whose permanents are hit.</summary>
    internal static bool NamesTheGroup(EffectDef? effect, int slot) =>
        effect is EffectDef.DealDamage { Recipient: Affected.ControlledByTarget alone } && alone.Slot == slot
        || effect is EffectDef.DealDamageTogether
            { First.Recipient: Affected.Target, Second.Recipient: Affected.ControlledByTarget held } && held.Slot == slot;

    internal static Player? ControllerOf(object named) => named as Player ?? (named as Permanent)?.Controller;

    internal static IEnumerable<Permanent> Held(Affected.ControlledByTarget held, Player player) =>
        player.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(permanent => held.Group.Includes(permanent, player) && !SacrificeSituation.IsDoomed(permanent));

    // Each number of colors is weighed first, and payments are looked for from the best one down: a sweep that gains nothing
    // at any number asks for none.
    private static Forecast ByColors(EffectDef.DealDamage hit, GameContext game, ICard source, IAlternativeCost? alternative,
        bool onlyAGain)
    {
        var struck = new Dictionary<object, (int Times, int Plus)>(ReferenceEqualityComparer.Instance);
        foreach (var (target, amount) in Struck(hit, 1, game, source)) struck[target] = (amount, 0);
        var turning = Turning(struck, Colors, game, source);
        var values = new int[Colors + 1];
        for (var count = 0; count <= Colors; count++)
            values[count] = turning.Contains(count) ? Weigh(struck, count, game, source) : values[count - 1];
        if (onlyAGain && values.Max() <= 0) return new(values.Max(), 0);

        var caster = game.Self;
        var price = TotalCost.ForCast(source, caster, game.AllPlayers, alternative, activePlayer: game.ActivePlayer);
        var context = PaymentContext.For(caster);
        var wish = new PaymentPreference(PaymentMeasure.Colors);
        var best = new Forecast(int.MinValue, 0);
        foreach (var cap in Enumerable.Range(1, Colors).OrderByDescending(count => values[count]))
        {
            if (values[cap] <= best.Value) break;
            if (Payment.Propose(price, context, null, out _, wish, cap) is { } plan
                && Math.Min(wish.Count(plan), Colors) is var count && values[count] > best.Value) best = new(values[count], count);
        }
        return best;
    }

    // The permanents destroyed first are gone when the damage is counted and dealt (CR 608.2c, 702.12b).
    internal static Forecast? AfterDestroying(Affected.Each destroyed, QuantityDef counted, EffectDef.DealDamage hit,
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
