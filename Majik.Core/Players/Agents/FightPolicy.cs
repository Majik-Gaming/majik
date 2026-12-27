using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Rules;

namespace Majik.Core.Players.Agents;

/// <summary>Estimates a fight from public power, damage, keywords and creature values (CR 701.14, 704.5g–h).</summary>
public static class FightPolicy
{
    internal static int Worth(Permanent first, Permanent second, Player you)
    {
        var firstDies = Dies(first, second);
        var secondDies = Dies(second, first);
        return (firstDies ? ValueLost(first, you) : 0) + (secondDies ? ValueLost(second, you) : 0);
    }

    private static int ValueLost(Permanent creature, Player you)
    {
        var controller = creature.Controller ?? creature.Owner;
        var value = PublicValue(creature);
        return controller is not null && controller != you && you.Game?.AreOpponents(you.Id, controller.Id) != false
            ? value : -value;
    }

    private static int PublicValue(Permanent creature) => creature.IsFaceDown
        ? Math.Max(0, creature.GetEffectivePower()) + Math.Max(0, creature.GetEffectiveToughness())
        : SacrificeTradePolicy.Value(creature);

    internal static bool TakesLethalDamage(Permanent creature, Permanent dealer) =>
        dealer.GetEffectivePower() > 0 && !CombatAbilities.HasIndestructible(creature)
        && (CombatAbilities.HasDeathtouch(dealer)
            || dealer.GetEffectivePower() >= creature.GetEffectiveToughness() - creature.MarkedDamage);

    private static bool Dies(Permanent creature, Permanent dealer) =>
        TakesLethalDamage(creature, dealer) && !Protection.IsProtectedFrom(creature, dealer);

    /// <summary>Choose from the announcement's public pools with the same estimate as the resolution offer.</summary>
    public static IReadOnlyList<object>? Pick(Player you, TargetRequest request)
    {
        if (request.CopyRetarget is not null || request is not FightTargetRequest { Partners: var partners }) return null;

        // Before the first target there can be two large pools. Consider representative opponents rather than a
        // Cartesian product. The second prompt uses the actual first pick and evaluates every remaining candidate.
        var candidates = partners.Count <= 4 ? partners.OfType<Permanent>()
            : new[]
            {
                partners.OfType<Permanent>().MinBy(p => p.GetEffectivePower()),
                partners.OfType<Permanent>().MinBy(p => p.GetEffectiveToughness() - p.MarkedDamage),
                partners.OfType<Permanent>().MaxBy(PublicValue),
                partners.OfType<Permanent>().MaxBy(p => p.GetEffectivePower()),
            }.OfType<Permanent>();
        var shortlist = candidates.ToArray();

        Permanent? best = null;
        var value = int.MinValue;
        foreach (var creature in request.LegalCandidates.OfType<Permanent>())
            foreach (var partner in shortlist)
            {
                if (creature == partner) continue;
                var score = Worth(creature, partner, you);
                if (score <= value) continue;
                best = creature;
                value = score;
            }

        if (request.MinTargets == 0 && value <= 0) return [];
        return best is null ? null : [best];
    }
}

/// <summary>The other slot's public candidates or earlier pick, carried only by a fight's prompt.</summary>
internal sealed record FightTargetRequest : TargetRequest
{
    internal FightTargetRequest(TargetRequest request, IReadOnlyList<object> partners) : base(request) => Partners = partners;

    internal IReadOnlyList<object> Partners { get; }
}
