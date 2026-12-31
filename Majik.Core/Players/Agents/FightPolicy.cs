using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>Estimates a fight from public power, damage, keywords and creature values (CR 701.14, 704.5g–h).</summary>
public static class FightPolicy
{
    internal static int Worth(Permanent first, Permanent second, Player you, int cardsPerDeath = 0)
    {
        var firstDies = Dies(first, second);
        var secondDies = Dies(second, first);
        var score = (firstDies ? ValueLost(first, you) : 0) + (secondDies ? ValueLost(second, you) : 0);
        var draws = cardsPerDeath * ((firstDies ? 1 : 0) + (secondDies && second != first ? 1 : 0));
        if (draws == 0) return score;
        if (draws > you.Zones.Library.Count && you.Replacements?.SavesFromEmptyLibrary(you) != true)
            return -SacrificeGain.Win;
        return score + draws * CreatureSacrificeActivationPolicy.PointsPerCard;
    }

    /// <summary>Whether some pair the two slots can name is worth <paramref name="fight"/> to the chooser's controller.
    /// Announcing it stays legal; the bots only do not propose a fight that would cost them more than it takes.</summary>
    internal static bool HasGoodPair(EffectDef.Fight fight, Func<int, TargetSpec> spec, TargetChooser chooser, GameContext game)
    {
        var you = chooser.Controller;
        var firsts = TargetEvaluator.Candidates(spec(fight.First), game, chooser);
        foreach (var candidate in TargetEvaluator.Candidates(spec(fight.Second), game, chooser))
        {
            if (candidate is not Permanent second || !Opposes(second, you)) continue;
            foreach (var other in firsts)
                if (other is Permanent first && first != second && Worth(first, second, you, fight.CardsPerDeath) > 0) return true;
        }

        return false;
    }

    private static int ValueLost(Permanent creature, Player you)
    {
        var value = PublicValue(creature);
        return Opposes(creature, you) ? value : -value;
    }

    private static bool Opposes(Permanent creature, Player you) =>
        (creature.Controller ?? creature.Owner) is { } controller && controller != you
        && you.Game?.AreOpponents(you.Id, controller.Id) != false;

    private static int PublicValue(Permanent creature) => creature.IsFaceDown
        ? Math.Max(0, creature.GetEffectivePower()) + Math.Max(0, creature.GetEffectiveToughness())
        : SacrificeTradePolicy.Value(creature);

    internal static bool TakesLethalDamage(Permanent creature, Permanent dealer)
    {
        var damage = dealer.GetEffectivePower();
        if (damage > 0 && StandingDamageForecast.Active(dealer.Controller))
            damage = StandingDamageForecast.Arriving(dealer.Controller!.Replacements, creature, damage, dealer);
        return damage > 0 && !CombatAbilities.HasIndestructible(creature)
            && (CombatAbilities.HasDeathtouch(dealer) || damage >= creature.GetEffectiveToughness() - creature.MarkedDamage);
    }

    private static bool Dies(Permanent creature, Permanent dealer) =>
        TakesLethalDamage(creature, dealer) && !Protection.IsProtectedFrom(creature, dealer);

    /// <summary>Choose from the announcement's public pools with the same estimate as the resolution offer.</summary>
    public static IReadOnlyList<object>? Pick(Player you, TargetRequest request)
    {
        if (request.CopyRetarget is not null || request is not FightTargetRequest { Partners: var partners } fight) return null;

        // "Another target creature" lets the bot name its own on both sides: plan against an opponent's while there is one.
        var creatures = partners.OfType<Permanent>().ToArray();
        if (Array.Exists(creatures, creature => Opposes(creature, you)))
            creatures = Array.FindAll(creatures, creature => Opposes(creature, you));

        // Before the first target there can be two large pools. Consider representative opponents rather than a
        // Cartesian product. The second prompt uses the actual first pick and evaluates every remaining candidate.
        var shortlist = creatures.Length <= 4 ? creatures
            : new[]
            {
                creatures.MinBy(p => p.GetEffectivePower()),
                creatures.MinBy(p => p.GetEffectiveToughness() - p.MarkedDamage),
                creatures.MaxBy(PublicValue),
                creatures.MaxBy(p => p.GetEffectivePower()),
            }.OfType<Permanent>().ToArray();

        Permanent? best = null;
        var value = int.MinValue;
        var opposed = false;
        foreach (var creature in request.LegalCandidates.OfType<Permanent>())
            foreach (var partner in shortlist)
            {
                if (creature == partner) continue;
                var score = Worth(creature, partner, you, fight.CardsPerDeath);
                // Damage that kills nothing is still better dealt to an opponent's creature than to one's own.
                var opposes = Opposes(creature, you);
                if (score < value || score == value && (opposed || !opposes)) continue;
                best = creature;
                value = score;
                opposed = opposes;
            }

        if (request.MinTargets == 0 && value <= 0) return [];
        return best is null ? null : [best];
    }
}

/// <summary>The other slot's public candidates or earlier pick, carried only by a fight's prompt.</summary>
internal sealed record FightTargetRequest : TargetRequest
{
    internal FightTargetRequest(TargetRequest request, IReadOnlyList<object> partners, int cardsPerDeath) : base(request)
    {
        Partners = partners;
        CardsPerDeath = cardsPerDeath;
    }

    internal IReadOnlyList<object> Partners { get; }
    internal int CardsPerDeath { get; }
}
