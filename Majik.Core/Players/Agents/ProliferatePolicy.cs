using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;

namespace Majik.Core.Players.Agents;

/// <summary>
/// Values the same candidates for announcing an activation and answering its proliferate choice (CR 701.34).
/// Every kind on a selected recipient must be favorable or redundant. Unclassified markers can have card-specific effects.
/// </summary>
public static class ProliferatePolicy
{
    /// <summary>Counter kinds whose holder is worse off with one more.</summary>
    public static readonly IReadOnlySet<CounterType> HarmfulToHolder = new HashSet<CounterType>
    {
        CounterType.MinusOneMinusOne,
        CounterType.MinusZeroMinusOne,
        CounterType.Stun,
        CounterType.Poison,
        new("Age"),
        new("Rad"),
    };

    /// <summary>
    /// Answer a proliferate prompt (<see cref="BotIntent.Proliferate"/> with a
    /// <see cref="ChoiceRequest.Chooser"/>). Returns false for any other request.
    /// </summary>
    public static bool TryChoose(ChoiceRequest request, out IReadOnlyList<object> answer)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.Intent.HasAny(BotIntent.Proliferate) || request.Chooser is not { } chooser)
        {
            answer = Array.Empty<object>();
            return false;
        }
        answer = Choose(chooser, request.Candidates ?? Array.Empty<object>());
        return true;
    }

    /// <summary>The candidates that one more counter of each kind helps
    /// <paramref name="chooser"/> to add to.</summary>
    public static IReadOnlyList<object> Choose(Player chooser, IReadOnlyList<object> candidates)
    {
        ArgumentNullException.ThrowIfNull(chooser);
        ArgumentNullException.ThrowIfNull(candidates);
        return candidates.Where(c => GainFor(chooser, c) > 0).ToList();
    }

    internal static int Worth(Game.GameContext game, Func<Permanent, bool>? givesUp)
    {
        var value = 0;
        foreach (var candidate in Primitives.Proliferate.Candidates(game.AllPlayers))
            if (candidate is not Permanent permanent || givesUp?.Invoke(permanent) != true)
                value += GainFor(game.Self, candidate);
        return value;
    }

    private static int GainFor(Player chooser, object candidate)
    {
        var (holder, counters) = candidate switch
        {
            Permanent permanent => (permanent.Controller ?? permanent.Owner, permanent.Counters.All),
            Player player => (player, player.AllCounters),
            _ => (null, null),
        };
        if (holder is null || counters is null) return 0;

        var own = ReferenceEquals(holder, chooser);
        var value = 0;
        foreach (var (kind, count) in counters)
        {
            if (count <= 0) continue;
            var change = ValueToHolder(kind);
            if (change is null || (own ? change < 0 : change > 0)) return 0;
            value += Math.Abs(change.Value);
        }
        return value;
    }

    private static int? ValueToHolder(CounterType kind)
    {
        if (HarmfulToHolder.Contains(kind)) return -1;
        return kind.Name switch
        {
            "+1/+1" or "Loyalty" or "Energy" or "Experience" or "Level"
                or "Shield" or "Mining" or "Quest" or "Storage" or "Oil" or "Nest" or "Fellowship" or "Ki" => 1,
            // An extra copy of a keyword or finality does not add another ability or replacement (CR 122.1b, 122.1h).
            "Flying" or "First strike" or "Double strike" or "Deathtouch" or "Haste" or "Hexproof"
                or "Indestructible" or "Lifelink" or "Menace" or "Reach" or "Shadow" or "Trample"
                or "Vigilance" or "Finality" => 0,
            // Lore, defense, burden, charge, slumber, bounty and other markers depend on the object or the board.
            _ => null,
        };
    }
}
