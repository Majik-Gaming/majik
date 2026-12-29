using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;

namespace Majik.Core.Players.Agents;

/// <summary>
/// Values the same candidates for announcing an activation and answering its proliferate choice (CR 701.34).
/// A permanent's counter kinds are worth what <see cref="CounterWords.HolderValue"/> says one more is worth to its controller,
/// as for doubling them. A candidate is chosen when its kinds together favor the chooser.
/// </summary>
public static class ProliferatePolicy
{
    private static readonly CounterType Rad = new("Rad");

    private static readonly OpponentThreat.Harm OnePoison = new(Life: 0, Poison: 1);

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

    /// <summary>The value of proliferating now; the tenth poison counter takes its player out of the game (CR 704.5c).</summary>
    internal static int Worth(Game.GameContext game, Func<Permanent, bool>? givesUp)
    {
        var value = 0;
        foreach (var candidate in Primitives.Proliferate.Candidates(game.AllPlayers))
            if (candidate is not Permanent permanent || givesUp?.Invoke(permanent) != true)
                value += candidate is Player player && player != game.Self && OnePoison.PoisonsOut(player)
                    ? SacrificeGain.Win
                    : Math.Max(0, GainFor(game.Self, candidate));
        return value;
    }

    private static int GainFor(Player chooser, object candidate)
    {
        var (holder, forHolder) = candidate switch
        {
            Permanent permanent => (permanent.Controller ?? permanent.Owner, ForController(permanent)),
            Player player => (player, ForPlayer(player)),
            _ => (null, 0),
        };
        if (holder is null) return 0;
        return ReferenceEquals(holder, chooser) ? forHolder : -forHolder;
    }

    private static int ForController(Permanent permanent)
    {
        var value = 0;
        foreach (var (kind, count) in permanent.Counters.All)
            if (count > 0) value += CounterWords.HolderValue(permanent, kind);
        return value;
    }

    private static int ForPlayer(Player player)
    {
        // CR 704.5c. Ten of them lose the game, which no other counter a player has makes up for.
        if (player.PoisonCounters > 0) return -1;
        var value = 0;
        foreach (var (kind, count) in player.AllCounters)
            if (count > 0) value += kind == Rad ? -1 : 1;
        return value;
    }
}
