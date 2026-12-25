using Majik.Core.Cards;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>The one bot policy for "you may put up to that many cards from your hand onto the battlefield", shared by both
/// bot agents: take as many as allowed, the most valuable first. It reads only the chooser's own hand.</summary>
public static class HandEntryPolicy
{
    /// <summary>Answer a pick of several of the chooser's own hand cards to put onto the battlefield
    /// (<see cref="BotIntent.CheatIntoPlay"/>). Returns false for any other request.</summary>
    public static bool TryChoose(ChoiceRequest request, out IReadOnlyList<object> answer)
    {
        ArgumentNullException.ThrowIfNull(request);
        var candidates = request.Candidates ?? Array.Empty<object>();
        if (request.Kind != ChoiceKind.PickN || !request.Intent.HasAny(BotIntent.CheatIntoPlay)
            || request.Chooser is not { } chooser || candidates.Count == 0
            || !candidates.All(c => c is ICard { Zone: ZoneType.Hand } card && card.Owner == chooser))
        {
            answer = Array.Empty<object>();
            return false;
        }

        answer = candidates.Cast<ICard>()
            .Where(card => !HandPickPolicy.WastedPutIn(card))
            .OrderByDescending(card => SacrificeTradePolicy.Value(card))
            .Take(request.Max)
            .Cast<object>().ToList();
        return true;
    }
}
