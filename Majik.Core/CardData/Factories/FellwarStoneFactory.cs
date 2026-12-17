using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Fellwar Stone, {2}. Artifact. "{T}: Add one mana of any color that a land an
/// opponent controls could produce." (CR 106.7, <see cref="OutputSetMana"/>).
/// </summary>
[CardName("Fellwar Stone")]
public static class FellwarStoneFactory
{
    public const string CardName = "Fellwar Stone";
    public const string Slug = "fellwar-stone";

    private static readonly CardData.Definitions.CardDefinition Definition =
        CardDefinitionLoader.FromEmbeddedResource("fellwar-stone");

    public static Artifact Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var stone = (Artifact)CardDefinitionFactory.Build(Definition, owner);
        OutputSetMana.AddTo(stone, owner,
            new ManaOutputSet.CouldProduce(ReflectedLands.OpponentControls, ColorsOnly: true));
        return stone;
    }

    /// <summary>Test/agent helper: return the colour slot for <paramref name="colorPip"/>
    /// (one of W/U/B/R/G) on <paramref name="stone"/>.</summary>
    public static ManaAbility AbilityForColor(Artifact stone, string colorPip)
    {
        ArgumentNullException.ThrowIfNull(stone);

        var target = ManaCost.Parse(colorPip);
        return stone.Abilities
            .OfType<ManaAbility>()
            .Single(ma => ma.ManaGenerated.Equals(target));
    }
}
