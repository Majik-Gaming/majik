using Majik.Core.Cards;
using Majik.Core.Cards.Types;

namespace Majik.Core.Players.Agents;

/// <summary>The bots' one reading of the legend rule (CR 704.5j) before a permanent is there.</summary>
public static class LegendRulePolicy
{
    /// <summary>Whether <paramref name="card"/> is legendary and <paramref name="controller"/> already has another permanent
    /// of its name.</summary>
    public static bool WouldBeASecond(ICard card, Player controller)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(controller);
        if (!card.HasSupertype(CardSupertype.Legendary)) return false;
        foreach (var other in controller.Zones.Battlefield.CardsView)
            if (!ReferenceEquals(other, card) && other.Name == card.Name) return true;
        return false;
    }
}
