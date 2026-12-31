using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Costs;

/// <summary>CR 702.137a. Spectacle reads life lost by an opponent during this turn.</summary>
public sealed class SpectacleAlternativeCost : PrintedAlternativeCost
{
    internal IReadOnlyList<Player> Opponents { get; }

    public SpectacleAlternativeCost(ManaCost spectacleCost, IReadOnlyList<Player> opponents)
        : base(TurnCastPrice.Of(AlternativePriceKeyword.Spectacle)!.Price(
            spectacleCost ?? throw new ArgumentNullException(nameof(spectacleCost)))) =>
        Opponents = opponents ?? throw new ArgumentNullException(nameof(opponents));

    public bool ConditionsHold(ICard card, Player caster) => KeywordOpens(card, caster);

    protected override bool KeywordOpens(ICard card, Player caster) =>
        TurnCastPrice.Of(Spec.Keyword)!.Opens(card, caster, Opponents, null);
}
