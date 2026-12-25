using Majik.Core.Cards;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>The one bot policy for "you may put a card, or up to that many cards, from your hand onto the battlefield", shared
/// by both bot agents: take as many as allowed, the highest mana value first. It reads only the chooser's own hand.</summary>
public static class HandEntryPolicy
{
    /// <summary>Whether a pick of one card of a hand is for putting it in.</summary>
    public static bool Asks(BotIntent intent) => intent.HasAny(BotIntent.CheatIntoPlay);

    /// <summary>The one card to put in: the highest mana value, the first of equals; null when none is offered.</summary>
    public static ICard? Best(IEnumerable<ICard> candidates) => BestFirst(candidates).FirstOrDefault();

    private static IOrderedEnumerable<ICard> BestFirst(IEnumerable<ICard> candidates) =>
        candidates.OrderByDescending(card => ManaCost.Parse(card.ManaCost ?? "").TotalValue);

    /// <summary>Answer a pick of several of the chooser's own hand cards to put onto the battlefield
    /// (<see cref="BotIntent.CheatIntoPlay"/>). Returns false for any other request.</summary>
    public static bool TryChoose(ChoiceRequest request, out IReadOnlyList<object> answer)
    {
        ArgumentNullException.ThrowIfNull(request);
        var candidates = request.Candidates ?? Array.Empty<object>();
        if (request.Kind != ChoiceKind.PickN || !Asks(request.Intent)
            || request.Chooser is not { } chooser || candidates.Count == 0
            || !candidates.All(c => c is ICard { Zone: ZoneType.Hand } card && card.Owner == chooser))
        {
            answer = Array.Empty<object>();
            return false;
        }

        answer = BestFirst(candidates.Cast<ICard>())
            .Take(request.Max)
            .Cast<object>().ToList();
        return true;
    }
}
