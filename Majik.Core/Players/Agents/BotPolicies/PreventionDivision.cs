using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>CR 601.2c–d, 615.7: which targets a divided shield takes and how much each gets. Each is given what saves it
/// from the damage now on its way, never more while another needs the points, and only what is the bot's own.</summary>
internal static class PreventionDivision
{
    /// <summary>The targets worth a share of <paramref name="total"/>, the most valuable first, while the points last.</summary>
    internal static IReadOnlyList<object> Targets(GameContext game, IReadOnlyList<object> candidates, int total)
    {
        var chosen = new List<object>();
        var remaining = total;
        foreach (var (candidate, need, _) in candidates.Select(candidate => (candidate,
                    Need: Need(game, candidate, total), Value: Value(game, candidate, total)))
                .Where(pick => pick.Need > 0).OrderByDescending(pick => pick.Value))
        {
            if (need > remaining) continue;
            chosen.Add(candidate);
            remaining -= need;
        }
        return chosen;
    }

    /// <summary>At least 1 for each target (CR 601.2d); then what each needs, and the rest where it absorbs most.</summary>
    internal static IReadOnlyList<int> Split(GameContext game, int total, IReadOnlyList<object> targets)
    {
        if (total < targets.Count || targets.Count == 0) return DamageDivisionDefaults.EvenSplit(total, targets.Count);
        var shares = new int[targets.Count];
        Array.Fill(shares, 1);
        var remaining = total - targets.Count;
        for (var i = 0; i < targets.Count; i++)
        {
            var need = Need(game, targets[i], total);
            if (need <= 1 || need - 1 > remaining) continue;
            shares[i] = need;
            remaining -= need - 1;
        }
        // A player's value is the damage it would take off; a creature past its need takes nothing more now.
        var spare = 0;
        for (var i = 0; i < targets.Count; i++)
        {
            if (targets[i] is not Player || Need(game, targets[i], total) == 0) continue;
            var more = Math.Min(remaining, Incoming(game, targets[i], total) - shares[i]);
            if (more <= 0) continue;
            shares[i] += more;
            remaining -= more;
            spare = i;
        }
        shares[spare] += remaining;
        return shares;
    }

    // The smallest shield worth anything to the recipient now, up to the total; 0 when none is.
    private static int Need(GameContext game, object recipient, int total)
    {
        for (var points = 1; points <= total; points++)
            if (Value(game, recipient, points) > 0) return points;
        return 0;
    }

    private static int Value(GameContext game, object recipient, int points) =>
        DamageShieldWorth.For(game, new EffectDef.PreventDamage(new Affected.Target(0), new QuantityDef.Fixed(points)), recipient);

    // How many of the total's points the damage on its way would use up on a player.
    private static int Incoming(GameContext game, object player, int total)
    {
        var value = Value(game, player, total);
        return value >= SacrificeGain.Win ? total : value;
    }
}
