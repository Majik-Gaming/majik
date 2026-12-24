namespace Majik.Core.CardData;

/// <summary>
/// The rows the engine has rules for (<see cref="CardEntity.HasRules"/>),
/// proved or not: what a sweep or a guard over the engine's cards reads. A
/// question of whether a card can be played is
/// <see cref="ICardRepository.IsImplemented"/>.
/// </summary>
public static class CardsWithRules
{
    /// <summary><see cref="ICardRepository.Search"/> over the rows with rules.</summary>
    public static IReadOnlyList<CardEntity> SearchWithRules(this ICardRepository cards, string? q = null, int limit = int.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(cards);
        return [.. cards.Search(q, implementedOnly: false, limit: int.MaxValue).Where(row => row.HasRules).Take(limit)];
    }

    /// <summary>Whether the pool has a row of exactly this name with rules.</summary>
    public static bool HasRules(this ICardRepository cards, string name)
    {
        ArgumentNullException.ThrowIfNull(cards);
        return !string.IsNullOrWhiteSpace(name) && cards.GetByName(name) is { HasRules: true } row
            && string.Equals(row.Name, name, StringComparison.OrdinalIgnoreCase);
    }
}
