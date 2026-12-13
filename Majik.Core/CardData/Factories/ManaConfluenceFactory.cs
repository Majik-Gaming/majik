using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Mana Confluence (Journey into Nyx). Oracle text
/// (verified against Scryfall):
///   "{T}, Pay 1 life: Add one mana of any color."
///
/// <para>
/// The Land shell (identity / owner / controller) is declared declaratively
/// in <c>Majik.Core/CardData/Cards/mana-confluence.json</c> and materialized
/// via <see cref="CardDefinitionFactory"/>. The JSON declares no mana
/// abilities: the printed line is lowered by <see cref="CostedManaLine"/>, one
/// ability per colour, its life paid by the one rule (CR 119.4, 119.8).
/// </para>
/// </summary>
[CardName("Mana Confluence")]
public static class ManaConfluenceFactory
{
    public const string CardName = "Mana Confluence";

    private static readonly CardDefinition Definition =
        CardDefinitionLoader.FromEmbeddedResource("mana-confluence");

    /// <summary>Construct Mana Confluence owned and controlled by
    /// <paramref name="owner"/>.</summary>
    public static Land Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var land = (Land)CardDefinitionFactory.Build(Definition, owner);

        // {T}, Pay 1 life: Add one mana of any color. — the same lowering a
        // deck-built Mana Confluence gets from its text (CostedManaLine).
        CostedManaLine.Read("{T}, Pay 1 life: Add one mana of any color.")!.Bind(land, owner);

        return land;
    }
}
