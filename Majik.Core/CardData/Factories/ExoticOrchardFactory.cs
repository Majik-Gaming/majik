using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Exotic Orchard. Land. "{T}: Add one mana of any color that a land an opponent
/// controls could produce." (CR 106.7, <see cref="OutputSetMana"/>).
/// </summary>
[CardName("Exotic Orchard")]
public static class ExoticOrchardFactory
{
    public const string CardName = "Exotic Orchard";
    public const string Slug = "exotic-orchard";

    private static readonly CardData.Definitions.CardDefinition Definition =
        CardDefinitionLoader.FromEmbeddedResource("exotic-orchard");

    public static Land Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var land = (Land)CardDefinitionFactory.Build(Definition, owner);
        OutputSetMana.AddTo(land, owner,
            new ManaOutputSet.CouldProduce(ReflectedLands.OpponentControls, ColorsOnly: true));
        return land;
    }

    /// <summary>Test/agent helper: return the colour slot for <paramref name="colorPip"/>
    /// (one of W/U/B/R/G) on <paramref name="land"/>.</summary>
    public static ManaAbility AbilityForColor(Land land, string colorPip)
    {
        ArgumentNullException.ThrowIfNull(land);

        var target = ManaCost.Parse(colorPip);
        return land.Abilities
            .OfType<ManaAbility>()
            .Single(ma => ma.ManaGenerated.Equals(target));
    }
}
