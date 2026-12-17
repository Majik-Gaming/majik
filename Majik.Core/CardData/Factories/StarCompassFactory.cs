using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Star Compass, {2}. Artifact. "This artifact enters tapped. {T}: Add one mana of
/// any color that a basic land you control could produce." (CR 106.7,
/// <see cref="OutputSetMana"/>). The enters-tapped line is applied by
/// <see cref="Majik.Core.CardData.EntersTappedBinder"/>.
/// </summary>
[CardName("Star Compass")]
public static class StarCompassFactory
{
    public const string CardName = "Star Compass";
    public const string PrintedManaCost = "{2}";

    private static readonly CardData.Definitions.CardDefinition Definition =
        CardDefinitionLoader.FromEmbeddedResource("star-compass");

    public static Artifact Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var compass = (Artifact)CardDefinitionFactory.Build(Definition, owner);
        OutputSetMana.AddTo(compass, owner,
            new ManaOutputSet.CouldProduce(ReflectedLands.BasicYouControl, ColorsOnly: true));
        return compass;
    }

    /// <summary>Test/agent helper: return the colour slot for <paramref name="colorPip"/>
    /// (one of W/U/B/R/G) on <paramref name="compass"/>.</summary>
    public static ManaAbility AbilityForColor(Artifact compass, string colorPip)
    {
        ArgumentNullException.ThrowIfNull(compass);

        var target = ManaCost.Parse(colorPip);
        return compass.Abilities
            .OfType<ManaAbility>()
            .Single(ma => ma.ManaGenerated.Equals(target));
    }
}
