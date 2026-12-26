using Majik.Core.Cards;

namespace Majik.Core.Decisions;

/// <summary>CR 400.7, 608.2h — a refreshed revealed pile contains only
/// the same objects that the instruction originally named.</summary>
internal sealed class HeldChoiceCards
{
    private readonly IReadOnlyList<(ICard Card, ObjectRef? Object)> _held;

    private HeldChoiceCards(IReadOnlyList<ICard> cards) =>
        _held = cards.Select(card => (card, (card as Card)?.Ref)).ToArray();

    internal static HeldChoiceCards Capture(IReadOnlyList<ICard> cards) => new(cards);

    internal bool MatchesPrefix(IReadOnlyList<ICard> cards)
    {
        if (cards.Count < _held.Count) return false;
        for (var i = 0; i < _held.Count; i++)
        {
            var (card, held) = _held[i];
            if (!ReferenceEquals(card, cards[i]) || card is Card current && (current.HasLeftTheGame || current.Ref != held))
                return false;
        }
        return true;
    }

    internal IReadOnlyList<ICard> StillHere() => _held
        .Where(pair => pair.Card is not Card card || (!card.HasLeftTheGame && card.Ref == pair.Object))
        .Select(pair => pair.Card).ToArray();
}
