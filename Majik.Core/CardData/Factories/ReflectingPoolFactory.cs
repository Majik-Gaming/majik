using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Reflecting Pool. Land. "{T}: Add one mana of any type that a land you control
/// could produce." (CR 106.7, <see cref="OutputSetMana"/>).
/// </summary>
[CardName("Reflecting Pool")]
public static class ReflectingPoolFactory
{
    public const string CardName = "Reflecting Pool";
    public const string Slug = "reflecting-pool";

    private static readonly CardData.Definitions.CardDefinition Definition =
        CardDefinitionLoader.FromEmbeddedResource("reflecting-pool");

    public static Land Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var land = (Land)CardDefinitionFactory.Build(Definition, owner);
        OutputSetMana.AddTo(land, owner,
            new ManaOutputSet.CouldProduce(ReflectedLands.YouControl, ColorsOnly: false));
        return land;
    }
}
