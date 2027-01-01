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
        foreach (var (candidate, need, _) in candidates.Select(candidate =>
                {
                    var (need, value) = DamageShieldWorth.OfUpTo(game, candidate, total);
                    return (candidate, Need: need, Value: value);
                })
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
        var worth = targets.Select(target => DamageShieldWorth.OfUpTo(game, target, total)).ToArray();
        for (var i = 0; i < targets.Count; i++)
        {
            var need = worth[i].Least;
            if (need <= 1 || need - 1 > remaining) continue;
            shares[i] = need;
            remaining -= need - 1;
        }
        // A player's value is the damage it would take off; a creature past its need takes nothing more now.
        var spare = 0;
        for (var i = 0; i < targets.Count; i++)
        {
            if (targets[i] is not Player || worth[i].Least == 0) continue;
            // A lethal hit is worth a win, not a number of points: all of the total may be needed.
            var absorbs = worth[i].Whole >= SacrificeGain.Win ? total : worth[i].Whole;
            var more = Math.Min(remaining, absorbs - shares[i]);
            if (more <= 0) continue;
            shares[i] += more;
            remaining -= more;
            spare = i;
        }
        shares[spare] += remaining;
        return shares;
    }
}
