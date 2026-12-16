using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.ValueObjects;

namespace Majik.Core.Abilities;

/// <summary>Characteristics of a prospective cast, independent of trigger execution.</summary>
public readonly record struct CastCardFilter(ManaColor? Color = null, bool InstantOrSorcery = false)
{
    public bool Matches(ICard card) =>
        (Color is null || CardColors.GetColors(card).Contains(Color.Value))
        && (!InstantOrSorcery || CurrentTypes.HasType(card, CardType.Instant) || CurrentTypes.HasType(card, CardType.Sorcery));
}
