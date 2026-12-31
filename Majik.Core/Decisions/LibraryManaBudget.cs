using Majik.Core.Cards;
using Majik.Core.Rules;

namespace Majik.Core.Decisions;

/// <summary>A printed total mana value ceiling on the chosen cards (CR 202.3, 608.2d).</summary>
internal sealed record LibraryManaBudget(int Total)
{
    internal DecisionCheck Check(IEnumerable<ICard> chosen) =>
        chosen.Sum(card => (long)SpellManaValue.Of(card)) <= Total
            ? DecisionCheck.Legal : DecisionCheck.Illegal($"The chosen cards may total at most {Total} mana value.");
}
