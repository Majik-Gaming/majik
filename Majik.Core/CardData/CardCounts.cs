using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;

namespace Majik.Core.CardData;

/// <summary>Counts that more than one card's factory reads.</summary>
public static class CardCounts
{
    /// <summary>
    /// Count artifacts controlled by <paramref name="controller"/> on the
    /// battlefield (CR 109.5 — "you control" reads each card's current
    /// controller). Includes token artifacts.
    /// Pure helper exposed for tests.
    /// </summary>
    public static int CountArtifactsControlled(Player controller)
    {
        ArgumentNullException.ThrowIfNull(controller);
        var count = 0;
        foreach (var c in controller.Zones.Battlefield.GetCards())
        {
            if (CurrentCharacteristics.HasType(c, CardType.Artifact)) count++;
        }
        return count;
    }

    /// <summary>
    /// Count creature cards (<see cref="CardType.Creature"/>) across the
    /// supplied graveyard cards. Pure helper exposed for tests; mirrors
    /// the closure baked into the live
    /// <see cref="CharacteristicPowerToughness"/>.
    /// </summary>
    public static int CountCreatureCards(IEnumerable<ICard> graveyardCards)
    {
        ArgumentNullException.ThrowIfNull(graveyardCards);
        var count = 0;
        foreach (var card in graveyardCards)
        {
            if (CurrentCharacteristics.HasType(card, CardType.Creature)) count++;
        }
        return count;
    }
}
