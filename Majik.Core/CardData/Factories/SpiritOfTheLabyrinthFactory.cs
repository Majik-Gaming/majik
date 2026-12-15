using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Spirit of the Labyrinth ({1}{W}), enchantment creature — Spirit, 3/1.
/// The shared draw limit applies to every player (CR 121.2b).
/// </summary>
[CardName("Spirit of the Labyrinth")]
public static class SpiritOfTheLabyrinthFactory
{
    public const string CardName = "Spirit of the Labyrinth";
    public const string Slug = "spirit-of-the-labyrinth";
    public const int Power = 3;
    public const int Toughness = 1;

    public static Creature Create(CardBuildContext ctx) => ctx.ReplacementsWhileOnBattlefield(bus =>
    {
        var card = Create(ctx.Owner);
        bus.Register(new DrawLimitReplacement(card, maximum: 1, opponentsOnly: false));
        return card;
    });

    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        return (Creature)CardDefinitionFactory.Build(definition, owner);
    }
}
