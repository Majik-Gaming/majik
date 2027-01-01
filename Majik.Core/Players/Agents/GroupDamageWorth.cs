using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.ValueObjects;
using Majik.Core.Rules;

namespace Majik.Core.Players.Agents;

/// <summary>Public board value of fixed group damage (CR 120.4, 704.5a, 704.5g). Every member is tested once.
/// If one profitable activation is waiting, recheck the actual board after it resolves before paying again.
/// An ability that costs only mana may need several activations, such as three to finish a player at 3 life.</summary>
internal static class GroupDamageWorth
{
    private const int MostActivations = 20;

    internal static EffectDef.DealDamage? ShapeOf(EffectDef? effect) => effect is EffectDef.DealDamage
    {
        Amount: QuantityDef.Fixed { Value: > 0 }, Dealer: null, TrampleExcessToController: false,
        Recipient: Affected.Each, Players: DamagedPlayers.Each or DamagedPlayers.Opponents or DamagedPlayers.None,
    } damage ? damage : null;

    /// <summary>The group damage of an effect, alone or as one of its sentences (CR 608.2c), and the slot of a
    /// permanent an earlier sentence destroys, which the group no longer holds.</summary>
    internal static (EffectDef.DealDamage Damage, int? DestroyedSlot)? SweepIn(EffectDef? effect)
    {
        if (ShapeOf(effect) is { } alone) return (alone, null);
        if (effect is not EffectDef.Instructions { Steps: var steps }) return null;
        int? destroyed = null;
        for (var i = 0; i < steps.Count; i++)
        {
            if (ShapeOf(steps[i]) is { } damage) return (damage, destroyed);
            if (steps[i] is EffectDef.Destroy { Who: Affected.Target target }) destroyed = target.Slot;
        }

        return null;
    }

    /// <summary>A group dealt the X announced for an activation, or null.</summary>
    internal static EffectDef.DealDamage? AnnouncedShapeOf(EffectDef? effect) => effect is EffectDef.DealDamage
    {
        Dealer: null, TrampleExcessToController: false, Recipient: Affected.Each, Players: DamagedPlayers.None,
    } damage && damage.Amount == QuantityDef.AnnouncedX ? damage : null;

    /// <summary>The smallest X up to <paramref name="largest"/> that trades best (CR 107.3a), and what it gains; both 0
    /// when none gains. One walk: what each member needs to be destroyed is read once (CR 704.5g, 704.5i), with what
    /// prevents or changes its damage now (CR 615.1, 616.1).</summary>
    internal static (int X, int Value) BestX(ActivatedAbility ability, GameContext game, EffectDef.DealDamage damage,
        int largest)
    {
        if (ability is not { Source: Permanent source, Definition: ActivatedAbilityDef frame }
            || IsWaiting(game, source, frame)) return default;
        var info = DamageSourceInfo.Of(source);
        var replacements = game.Self.Game?.Services.Replacements;
        var changed = MayChange(replacements, game.Self);
        var lost = new List<(int Needs, int Value)>();
        foreach (var permanent in ((Affected.Each)damage.Recipient!).Foreseen(ability, game))
        {
            if (SacrificeSituation.IsDoomed(permanent) || Needed(permanent, info.Deathtouch) is not { } needs
                || !changed && Protection.IsProtectedFrom(permanent, source)
                    && (DamageFunnel.IntentFor(permanent, needs, source, combat: false, info) is not { } hit
                        || replacements?.CantBePrevented(hit) != true)) continue;
            if (changed) needs = Announced(permanent, needs);
            if (needs > largest) continue;
            var worth = Loss(permanent);
            lost.Add((needs, permanent.Controller is { } controller
                && ContextOpponents.AreOpposed(game.Self, controller) ? worth : -worth));
        }

        lost.Sort(static (left, right) => left.Needs.CompareTo(right.Needs));
        var best = (X: 0, Value: 0);
        var gained = 0;
        for (var i = 0; i < lost.Count; i++)
        {
            gained += lost[i].Value;
            if ((i + 1 == lost.Count || lost[i + 1].Needs != lost[i].Needs) && gained > best.Value)
                best = (lost[i].Needs, gained);
        }

        return best;

        // The least X that arrives as enough; past the largest when none does.
        int Announced(Permanent permanent, int needs)
        {
            if (!Arrives(largest)) return int.MaxValue;
            var x = 1;
            while (!Arrives(x)) x++;
            return x;

            bool Arrives(int x) => x > 0 && DamageFunnel.IntentFor(permanent, x, source, combat: false, info) is { } hit
                && replacements!.PreviewDamageSequence(greatest: false)(hit) is { } dealt
                && dealt.Target == permanent && dealt.Amount >= needs;
        }
    }

    // What its controller gives up with a permanent the damage destroys. A visible regeneration shield leaves it on the
    // board, but using it up makes progress (CR 701.19a).
    internal static int Loss(Permanent permanent) => permanent.HasRegenerationShield && permanent.IsEffectivelyCreature()
        ? 1 : SacrificeTradePolicy.Value(permanent);

    // An activation of this one is still to resolve: what it takes is judged on the board after it.
    private static bool IsWaiting(GameContext game, Permanent source, ActivatedAbilityDef frame) =>
        game.Stack.GetAll().OfType<ActivatedAbility>().Any(waiting =>
            waiting.SourceObject == source.Ref && waiting.Definition == frame);

    // The least damage that takes the permanent, or null when none does (CR 702.12b). Damage of 0 is none (CR 120.8).
    internal static int? Needed(Permanent permanent, bool deathtouch)
    {
        int? needs = permanent.IsEffectivelyCreature() && !Combat.CombatAbilities.HasIndestructible(permanent)
            ? deathtouch ? 1 : Math.Max(1, permanent.GetEffectiveToughness() - permanent.MarkedDamage)
            : null;
        if (permanent.GetEffectiveLoyalty() is not { } loyalty) return needs;
        return Math.Min(needs ?? int.MaxValue, Math.Max(1, loyalty));
    }

    internal static int ForActivation(ActivatedAbility ability, GameContext game, EffectDef.DealDamage damage,
        Func<Permanent, bool>? choosesSacrifice = null)
    {
        if (ability is not { Source: Permanent source, Definition: ActivatedAbilityDef frame }) return 0;
        if (IsWaiting(game, source, frame)) return 0;

        var sacrificesSource = frame.Costs.Any(cost => cost is CostDef.SacrificeSelf or CostDef.ExileSelf);
        var price = frame.Costs.Sum(cost => cost.PointsGivenUp(source));
        var group = (Affected.Each)damage.Recipient!;
        var board = group.Foreseen(ability, game);
        var repeatPrice = !ability.OnceEachTurn && frame.Costs is [CostDef.Mana mana] ? mana.Cost : null;
        return For(damage, game, source, board, price, repeatPrice,
            permanent => permanent == source && sacrificesSource || choosesSacrifice?.Invoke(permanent) == true);
    }

    /// <summary>The damage a permanent deals now as part of a resolving ability, for a payment offered for it.</summary>
    internal static int ForResolution(EffectDef.DealDamage damage, GameContext game, ICard source, Player? defender = null)
    {
        var group = (Affected.Each)damage.Recipient!;
        return For(damage, game, source, game.AllPlayers.SelectMany(player => player.Zones.Battlefield.CardsView.OfType<Permanent>())
            .Where(permanent => group.Includes(permanent, game.Self, source as Permanent, defender)),
            price: 0, repeatPrice: null);
    }

    /// <param name="destroyable">What a sentence before the damage may destroy: the best of them is counted as gone.</param>
    internal static int ForCast(EffectDef.DealDamage damage, GameContext game, ICard source, bool enters = false,
        IReadOnlyList<object>? destroyable = null)
    {
        var group = (Affected.Each)damage.Recipient!;
        var entrant = enters ? source as Permanent : null;
        IEnumerable<Permanent> board = game.AllPlayers.SelectMany(player => player.Zones.Battlefield.CardsView.OfType<Permanent>())
            .Where(permanent => group.Includes(permanent, game.Self, entrant));
        if (entrant is not null && group.IncludesItsSource(entrant, game.Self))
            board = board.Append(entrant);
        var entryValue = entrant is null ? 0 : SacrificeTradePolicy.Value(entrant);
        return For(damage, game, source, board, price: -entryValue, repeatPrice: null, entrant: entrant,
            destroyable: destroyable);
    }

    /// <summary>A fixed damage to the creatures of the player the dealer attacks, or null (CR 508.5).</summary>
    internal static EffectDef.DealDamage? DefendingShapeOf(EffectDef effect) => effect is EffectDef.DealDamage
    {
        Amount: QuantityDef.Fixed { Value: > 0 }, Dealer: null, TrampleExcessToController: false,
        Recipient: Affected.Each { OfDefendingPlayer: true }, Players: DamagedPlayers.None,
    } damage ? damage : null;

    /// <summary>What that damage takes from <paramref name="defender"/> if <paramref name="source"/> attacks them now.</summary>
    internal static int ForAttack(EffectDef.DealDamage damage, Player actor, Permanent source, Player defender)
    {
        var group = (Affected.Each)damage.Recipient!;
        var amount = ((QuantityDef.Fixed)damage.Amount).Value;
        var deathtouch = Combat.CombatAbilities.HasDeathtouch(source);
        var replacements = actor.Game?.Services.Replacements;
        var preview = MayChange(replacements, actor) ? replacements!.PreviewDamageSequence(greatest: false) : null;
        var value = 0;
        foreach (var card in defender.Zones.Battlefield.CardsView)
            if (card is Permanent permanent && !SacrificeSituation.IsDoomed(permanent)
                && group.Includes(permanent, source.Controller!, source, defender)
                && DamageFunnel.IntentFor(permanent, amount, source, combat: false) is { } hit
                && (preview is not null || !ProtectionStops(hit, permanent, source, replacements))
                && (preview is null ? hit : preview(hit)) is { Amount: > 0 } dealt
                && Fells(permanent, dealt.Amount, deathtouch))
                value += Loss(permanent);
        return ContextOpponents.AreOpposed(actor, defender) ? value : -value;
    }

    private static int For(EffectDef.DealDamage damage, GameContext game, ICard source, IEnumerable<Permanent> board,
        int price, string? repeatPrice, Func<Permanent, bool>? givesUp = null, Permanent? entrant = null,
        IReadOnlyList<object>? destroyable = null)
    {
        var amount = ((QuantityDef.Fixed)damage.Amount).Value;
        return Weigh(game, source, Struck(), price, repeatPrice, entrant, destroyable);

        IEnumerable<(object, int)> Struck()
        {
            foreach (var permanent in board)
                if (givesUp?.Invoke(permanent) != true && !SacrificeSituation.IsDoomed(permanent))
                    yield return (permanent, damage.AmountTo(permanent, amount));
            foreach (var seat in game.AllPlayers)
                if (!seat.HasLost && (damage.Players == DamagedPlayers.Each
                    || damage.Players == DamagedPlayers.Opponents && ContextOpponents.AreOpposed(game.Self, seat)))
                    yield return (seat, amount);
        }
    }

    /// <summary>What one damage event takes: each of <paramref name="struck"/> is dealt its own amount, once. The value is
    /// what the other side loses less what this side loses, less <paramref name="price"/>.</summary>
    internal static int Weigh(GameContext game, ICard source, IEnumerable<(object Target, int Amount)> struck, int price = 0,
        string? repeatPrice = null, Permanent? entrant = null, IReadOnlyList<object>? destroyable = null)
    {
        var you = game.Self;
        // CR 120.3f. Lifelink pays the permanent's controller, not a guest who activates its ability.
        var dealer = source is Permanent { IsPresentOnBattlefield: true, Controller: { } holder } ? holder : you;
        var info = DamageSourceInfo.Of(source) with { Controller = dealer };
        var replacements = you.Game?.Services.Replacements;
        var preview = MayChange(replacements, you) ? replacements!.PreviewProposedDamageSequence(greatest: false) : null;
        var hits = new Dictionary<object, int>();
        foreach (var (target, amount) in struck)
            Add(target, amount);

        var worth = Score(1);
        if (worth > 0 || repeatPrice is null || preview is not null || source is not Permanent origin) return worth;
        // Look for the fewest activations that gain something. Each one but the last must leave the dealer in play,
        // and all of them must be payable now.
        var most = Math.Min(MostActivations, you.ManaPool.Total
            + you.Zones.Battlefield.CardsView.Count(static card => card is Permanent { IsTapped: false }));
        var once = ManaCost.Parse(repeatPrice);
        var total = once;
        for (var times = 2; times <= most && StaysAfter(origin, times - 1); times++)
        {
            total = total.Combine(once);
            var together = Score(times);
            if (together <= 0) continue;
            var mana = new ManaAvailability(PaymentContext.For(you), BotManaPolicy.MayTapOrSpend);
            return mana.CanPayWithAnySource(total, ManaSpendContext.ForAbilityCost(origin), origin) == ManaAffordability.Payable
                ? together : worth;
        }
        return worth;

        bool StaysAfter(Permanent origin, int times) => !hits.TryGetValue(origin, out var hit)
            || !Fells(origin, hit * times, info.Deathtouch) || times == 1 && origin.HasRegenerationShield;

        void Add(object target, int amount)
        {
            // CR 120.8: 0 damage is none.
            if (amount <= 0 || DamageFunnel.IntentFor(target, amount, source, combat: false, info) is not { } hit) return;
            if (preview is null && ProtectionStops(hit, target, source, replacements)) return;
            var result = preview is null ? hit : preview(hit, null, 0);
            if (result is { Amount: > 0, Target: { } reached })
                hits[reached] = hits.GetValueOrDefault(reached) + result.Amount;
        }

        int Score(int times)
        {
            var value = -price;
            var gain = info.Lifelink && dealer == you ? you.PreviewLifeGain(hits.Values.Sum() * times) : 0;
            foreach (var (target, oneHit) in hits)
            {
                var points = times * oneHit;
                if (target is Player seat)
                {
                    var own = !ContextOpponents.AreOpposed(you, seat);
                    var lifeLost = info.PoisonToPlayers || seat.Replacements?.Prohibits(new LifeLossIntent(seat, points)) == true
                        ? 0 : points;
                    var poison = info.PoisonToPlayers ? points : 0;
                    var lethal = new OpponentThreat.Harm(lifeLost - (seat == you ? gain : 0), poison).Kills(seat);
                    if (lethal && own) return int.MinValue;
                    if (lethal) value += SacrificeGain.Win;
                }
                else if (target is Permanent permanent && Fells(permanent, points, info.Deathtouch))
                {
                    var controller = permanent == entrant ? you : permanent.Controller;
                    var opposes = controller is not null && ContextOpponents.AreOpposed(you, controller);
                    var permanentValue = Loss(permanent);
                    value += opposes ? permanentValue : -permanentValue;
                }
            }
            return destroyable is { Count: > 0 } ? value + destroyable.Max(one => Destroying(one, times)) : value;
        }

        // What destroying this one first adds: its own value, less what the damage would have taken from it anyway
        // (CR 608.2c, 702.12b).
        int Destroying(object one, int times)
        {
            if (one is not Permanent permanent || Combat.CombatAbilities.HasIndestructible(permanent)) return 0;
            var controller = permanent.Controller;
            var sign = controller is not null && ContextOpponents.AreOpposed(you, controller) ? 1 : -1;
            var worth = Loss(permanent);
            var felled = hits.TryGetValue(permanent, out var hit) && Fells(permanent, times * hit, info.Deathtouch);
            return felled ? 0 : sign * worth;
        }
    }

    // Whether the damage must be previewed: a shield counter is no registered replacement (CR 122.1c).
    internal static bool MayChange(ReplacementBus? replacements, Player seat) => replacements is not null
        && (replacements.Has<DamageIntent>() || StandingDamageForecast.HasShieldCounters(seat));

    // CR 615.12, 702.16e. Asked only without a preview, which sees both.
    private static bool ProtectionStops(DamageIntent hit, object target, ICard source, ReplacementBus? replacements) =>
        Protection.IsProtectedFrom(target, source) && replacements?.CantBePrevented(hit) != true;

    private static bool Fells(Permanent permanent, int amount, bool deathtouch) =>
        TargetedDamageActivationPolicy.Fells(permanent, amount, deathtouch)
        || permanent.IsEffectivelyCreature() && CurrentCharacteristics.HasType(permanent, CardType.Planeswalker)
            && !Combat.CombatAbilities.HasIndestructible(permanent)
            && (deathtouch || permanent.GetEffectiveToughness() - permanent.MarkedDamage <= amount);
}
