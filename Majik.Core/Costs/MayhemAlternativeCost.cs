using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Costs;

/// <summary>CR 702.187b: an alternative cost available to this discarded graveyard object during the same turn.</summary>
internal sealed class MayhemAlternativeCost(ManaCost price) : IAlternativeCost
{
    public string Description => $"Mayhem {price.ToBraceString()}";
    public ManaCost AlternativeManaCost => price;

    public bool CanCastFor(ICard card, Player caster) =>
        caster.Game is { } game && card is Card { Zone: ZoneType.Graveyard } discarded
        && ReferenceEquals(card.Owner, caster) && discarded.WasDiscardedForMayhemOn(game.TurnNumber);

    public void OnResolved(ICard card, Player caster) { }
}
