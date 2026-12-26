using Majik.Core.Cards;
using Majik.Core.Cards.Types;

namespace Majik.Core.Players.Agents;

/// <summary>The bots' one reading of the legend rule (CR 704.5j) before a permanent is there.</summary>
public static class LegendRulePolicy
{
    /// <summary>Whether <paramref name="card"/> is legendary and <paramref name="controller"/> already has another
    /// legendary permanent of its name.</summary>
    public static bool WouldBeASecond(ICard card, Player controller) => HasLegendNamedAs(card, controller, except: card);

    /// <summary>What an optional question that says <see cref="BotIntent.EntersAsCopy"/> leaves worth choosing: not a
    /// copy that would be a second legend, the copied permanent itself being the first. Any other question keeps all.</summary>
    public static IReadOnlyList<ICard> WorthChoosing(IReadOnlyList<ICard> options, Player controller, bool optional, BotIntent intent) =>
        optional && intent.HasAny(BotIntent.EntersAsCopy)
            ? [.. options.Where(card => !HasLegendNamedAs(card, controller, except: null))]
            : options;

    private static bool HasLegendNamedAs(ICard card, Player controller, ICard? except)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(controller);
        if (!IsLegendary(card)) return false;
        var names = CardNames.Current(card);
        foreach (var other in controller.Zones.Battlefield.CardsView)
        {
            if (!ReferenceEquals(other, except) && IsLegendary(other) && names.Shares(CardNames.Current(other))) return true;
        }
        return false;
    }

    private static bool IsLegendary(ICard card) =>
        card is Permanent { Zone: Zones.ZoneType.Battlefield } permanent
            ? permanent.HasEffectiveSupertype(CardSupertype.Legendary)
            : CurrentCharacteristics.HasSupertype(card, CardSupertype.Legendary);
}
